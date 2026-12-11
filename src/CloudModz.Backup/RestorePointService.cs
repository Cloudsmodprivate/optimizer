using System.Globalization;
using System.Management;
using System.Runtime.InteropServices;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Registry;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace CloudModz.Backup;

/// <summary>Punto de restauración real expuesto por Windows.</summary>
public sealed record RestorePointInfo(int SequenceNumber, string Description, DateTime CreatedAt);

/// <summary>
/// Crea puntos de restauración reales a través de WMI. Si la protección del sistema
/// está desactivada, se informa al usuario: no se simula un respaldo inexistente.
/// </summary>
public sealed class RestorePointService
{
    private const int ApplicationInstall = 0;
    private const int ModifySettings = 12;

    private readonly ILogger<RestorePointService> _logger;

    public RestorePointService(ILogger<RestorePointService> logger) => _logger = logger;

    public bool IsSystemProtectionEnabled()
    {
        // DisableSR=1 significa desactivada por directiva.
        var disabled = RegistryReader.GetInt(RegistryHive.LocalMachine,
            @"SOFTWARE\Policies\Microsoft\Windows NT\SystemRestore", "DisableSR");
        if (disabled is 1) return false;

        var disableConfig = RegistryReader.GetInt(RegistryHive.LocalMachine,
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\SystemRestore", "DisableSR");
        if (disableConfig is 1) return false;

        // Si el servicio VSS no existe o no arranca, la creación fallará igualmente
        // y el error real se reporta al usuario desde CreateAsync.
        return true;
    }

    /// <summary>Lee la lista real de puntos creados por Windows. Vacía si el equipo no expone ninguno.</summary>
    public Task<IReadOnlyList<RestorePointInfo>> GetRestorePointsAsync(CancellationToken ct) => Task.Run<IReadOnlyList<RestorePointInfo>>(() =>
    {
        var points = new List<RestorePointInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ManagementScope(@"\\.\root\default"),
                new ObjectQuery("SELECT Description, CreationTime, SequenceNumber FROM SystemRestore"));

            foreach (ManagementObject item in searcher.Get())
            {
                ct.ThrowIfCancellationRequested();
                using (item)
                {
                    var sequence = Convert.ToInt32(item["SequenceNumber"] ?? 0, CultureInfo.InvariantCulture);
                    var description = item["Description"]?.ToString() ?? "Punto de restauración";
                    var created = ParseRestoreTime(item["CreationTime"]);
                    points.Add(new RestorePointInfo(sequence, description, created));
                }
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException or FormatException)
        {
            _logger.LogWarning(ex, "No se pudo leer la lista de puntos de restauración.");
        }

        return points.OrderByDescending(p => p.CreatedAt).Take(20).ToList();
    }, ct);

    private static DateTime ParseRestoreTime(object? raw)
    {
        if (raw is DateTime value) return value;

        var text = raw?.ToString();
        if (text is { Length: >= 14 }
            && DateTime.TryParseExact(text[..14], "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var parsed))
        {
            return DateTime.SpecifyKind(parsed, DateTimeKind.Local);
        }

        return DateTime.MinValue;
    }

    public Task<RestorePointResult> CreateAsync(string description, CancellationToken ct) => Task.Run(() =>
    {
        if (!IsSystemProtectionEnabled())
        {
            return new RestorePointResult(false,
                "La protección del sistema está desactivada. Actívala en Propiedades del sistema > Protección del sistema para poder crear puntos de restauración.",
                false);
        }

        try
        {
            using var cls = new ManagementClass(@"\\.\root\default", "SystemRestore", null);
            using var args = cls.GetMethodParameters("CreateRestorePoint");
            args["Description"] = description.Length > 250 ? description[..250] : description;
            args["RestorePointType"] = ModifySettings;
            args["EventType"] = ApplicationInstall;

            using var result = cls.InvokeMethod("CreateRestorePoint", args, null);
            var code = result?["ReturnValue"];

            if (code is not null && Convert.ToInt32(code) == 0)
            {
                _logger.LogInformation("Punto de restauración creado: {Description}", description);
                return new RestorePointResult(true, $"Punto de restauración creado: {description}", true);
            }

            var detail = code is null ? "sin código de retorno" : $"código {code}";
            _logger.LogWarning("Windows rechazó el punto de restauración ({Detail}).", detail);
            return new RestorePointResult(false,
                $"Windows no pudo crear el punto de restauración ({detail}). Puede que la protección del sistema esté limitada o se haya creado otro punto en las últimas 24 horas.",
                true);
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or COMException)
        {
            _logger.LogError(ex, "Error creando punto de restauración.");
            return new RestorePointResult(false,
                $"No se pudo crear el punto de restauración: {ex.Message}. Se requiere ejecutar como administrador y tener la protección del sistema activa.",
                true);
        }
    }, ct);
}