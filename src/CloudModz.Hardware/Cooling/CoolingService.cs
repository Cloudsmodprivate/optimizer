using System.IO;
using System.Management;
using System.Text.Json;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace CloudModz.Hardware.Cooling;

/// <summary>
/// Detección y control real de refrigeración. Canales usados:
/// NVML (NVIDIA) para leer temperatura/ventiladores y, si el controlador lo permite,
/// fijar el porcentaje; WMI ACPI y Win32_Fan para lecturas de solo lectura.
/// No se escribe en el EC, no se usan registros indocumentados y nunca se desactiva
/// la protección térmica: ante cualquier duda se restaura el control automático.
/// </summary>
public sealed class CoolingService : IDisposable
{
    private readonly ILogger<CoolingService> _logger;
    private readonly NvmlSession _nvml;
    private readonly object _gate = new();

    private readonly List<(int Device, uint Fan)> _controlled = [];
    private readonly CancellationTokenSource _monitorCts = new();

    private CoolingProfile _activeProfile = CoolingProfile.Normal;
    private FanCurve? _activeCurve;
    private CoolingSnapshot? _lastWmiSnapshot;
    private DateTimeOffset _lastWmiRead = DateTimeOffset.MinValue;
    private Task? _monitorTask;
    private bool _disposed;
    private int _failedWrites;

    public CoolingService(ILogger<CoolingService> logger)
    {
        _logger = logger;
        _nvml = new NvmlSession(logger);
        LoadSaved();
    }

    public string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudModz", "Optimizer");

    public string ConfigPath => Path.Combine(DataDirectory, "cooling.json");

    public CoolingProfile SavedProfile { get; private set; } = CoolingProfile.Normal;
    public FanCurve SavedCurve { get; private set; } = FanCurve.Default(CoolingProfile.Normal);
    public bool WatchdogEnabled { get; private set; } = true;
    public bool IsControlling => _controlled.Count > 0;

    public async Task<CoolingSnapshot> RefreshAsync(CancellationToken ct = default)
    {
        var temperatures = new List<TemperatureReading>();
        var fans = new List<FanReading>();
        var devices = new List<CoolingDevice>();

        if (_nvml.IsAvailable)
        {
            for (var deviceIndex = 0; deviceIndex < _nvml.Devices.Count; deviceIndex++)
            {
                var device = _nvml.Devices[deviceIndex];
                var hasTemperature = _nvml.TryReadTemperature(deviceIndex, out var celsius);
                var temperature = hasTemperature
                    ? DetectedValue<double>.Detected(celsius)
                    : DetectedValue<double>.Unavailable("El controlador no reporta temperatura");

                var deviceLimitation = device.FanCount == 0
                    ? "Este modelo no expone ventiladores por NVML."
                    : !Elevation.IsElevated
                        ? "Sin permisos de administrador solo se puede leer."
                        : "El controlador puede rechazar el control manual en GeForce.";

                devices.Add(new CoolingDevice(
                    $"gpu-{deviceIndex}",
                    device.Name,
                    "NVIDIA",
                    device.FanCount > 0 ? FanControlKind.Pwm : FanControlKind.ReadOnly,
                    device.FanCount > 0
                        ? DetectedValue<int>.Detected((int)device.FanCount)
                        : DetectedValue<int>.Unavailable("No reportado"),
                    temperature,
                    deviceLimitation));

                if (hasTemperature)
                {
                    temperatures.Add(new TemperatureReading(
                        $"GPU {device.Name}", temperature, "NVML", true));
                }

                for (uint fanIndex = 0; fanIndex < device.FanCount; fanIndex++)
                {
                    var hasPercent = _nvml.TryReadFanSpeed(deviceIndex, fanIndex, out var percent);
                    var hasRpm = _nvml.TryReadFanRpm(deviceIndex, fanIndex, out var rpm);

                    fans.Add(new FanReading(
                        $"gpu-{deviceIndex}-fan-{fanIndex}",
                        $"{device.Name} · ventilador {fanIndex + 1}",
                        FanControlKind.Pwm,
                        hasRpm
                            ? DetectedValue<int>.Detected((int)rpm)
                            : DetectedValue<int>.Unavailable("NVML no expone RPM en este modelo"),
                        hasPercent
                            ? DetectedValue<int>.Detected((int)percent)
                            : DetectedValue<int>.Unavailable("No reportado"),
                        hasPercent
                            ? "Control NVML disponible si el driver lo permite."
                            : "Solo lectura."));
                }
            }
        }

        // WMI es lento: se cachea unos segundos, pero siempre se informa la hora real.
        var now = DateTimeOffset.Now;
        if (_lastWmiSnapshot is null || now - _lastWmiRead > TimeSpan.FromSeconds(4))
        {
            var wmi = await Task.Run(() => ReadWmiSnapshot(ct), ct).ConfigureAwait(false);
            _lastWmiSnapshot = wmi;
            _lastWmiRead = now;
        }

        temperatures.AddRange(_lastWmiSnapshot.Temperatures);
        fans.AddRange(_lastWmiSnapshot.Fans);

        var canControl = _nvml.IsAvailable && devices.Any(d => d.FanCount.HasValue && d.FanCount.Value > 0);
        var limitation = canControl
            ? (Elevation.IsElevated ? null : "Sin permisos de administrador: solo lectura. Reinicia como administrador para aplicar curvas.")
            : _nvml.IsAvailable
                ? "NVML no expone ventiladores en este equipo. Usa BIOS/UEFI o el software del fabricante."
                : "No se detectó NVML (NVIDIA). En otros equipos, el control se delega en BIOS/UEFI.";

        var summary = canControl
            ? "NVML expone control de ventiladores de GPU. La escritura se verifica al aplicar; si el driver la rechaza se mantiene el automático."
            : "Supervisión de temperaturas. Control de ventiladores no expuesto por el hardware.";

        var snapshot = new CoolingSnapshot(
            temperatures,
            fans,
            devices,
            canControl,
            summary,
            limitation,
            now);

        _lastSnapshot = snapshot;
        return snapshot;
    }

    private CoolingSnapshot? _lastSnapshot;

    public CoolingSnapshot? LastSnapshot => _lastSnapshot;

    private CoolingSnapshot ReadWmiSnapshot(CancellationToken ct)
    {
        var temperatures = new List<TemperatureReading>();
        var fans = new List<FanReading>();

        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ObjectQuery("SELECT CurrentTemperature, InstanceName FROM MSAcpi_ThermalZoneTemperature"));
            searcher.Options.Timeout = TimeSpan.FromSeconds(3);
            foreach (var item in searcher.Get().Cast<ManagementObject>())
            {
                ct.ThrowIfCancellationRequested();
                using (item)
                {
                    var raw = item["CurrentTemperature"];
                    if (raw is null) continue;

                    var celsius = Convert.ToDouble(raw) / 10.0 - 273.15;
                    if (celsius is < -10 or > 150) continue;

                    var zone = item["InstanceName"]?.ToString() ?? "Zona ACPI";
                    temperatures.Add(new TemperatureReading(
                        zone, DetectedValue<double>.Detected(Math.Round(celsius, 1)), "WMI ACPI", true));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "La zona térmica ACPI no está disponible.");
            temperatures.Add(new TemperatureReading(
                "Zona ACPI",
                DetectedValue<double>.Unavailable("La placa no expone MSAcpi_ThermalZoneTemperature"),
                "WMI ACPI"));
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ObjectQuery("SELECT DeviceID, Name, DesiredSpeed, ActiveCooling FROM Win32_Fan"));
            searcher.Options.Timeout = TimeSpan.FromSeconds(3);
            foreach (var item in searcher.Get().Cast<ManagementObject>())
            {
                ct.ThrowIfCancellationRequested();
                using (item)
                {
                    var id = item["DeviceID"]?.ToString() ?? Guid.NewGuid().ToString("N");
                    var name = item["Name"]?.ToString() ?? "Ventilador del sistema";
                    var speed = item["DesiredSpeed"] is null ? 0 : Convert.ToInt32(item["DesiredSpeed"]);
                    var active = item["ActiveCooling"] is bool value && value;

                    fans.Add(new FanReading(
                        $"wmi-{id}",
                        name,
                        FanControlKind.ReadOnly,
                        speed is > 0 and < 20000
                            ? DetectedValue<int>.Detected(speed)
                            : DetectedValue<int>.Unavailable("WMI no reporta RPM"),
                        DetectedValue<int>.Unavailable("WMI no reporta porcentaje"),
                        active
                            ? "Windows solo puede leerlo; el control pertenece a la BIOS."
                            : "Sin control expuesto: se mantiene el automático de la BIOS."));
                }
            }
        }
        catch (Exception ex)
        {
            _logger.LogDebug(ex, "Win32_Fan no está disponible.");
        }

        return new CoolingSnapshot(temperatures, fans, [], false, string.Empty, null, DateTimeOffset.Now);
    }

    /// <summary>
    /// Aplica una curva solo sobre canales NVML verificados. Si no hay temperatura,
    /// si el driver rechaza la escritura o si se supera el límite térmico, no se aplica nada.
    /// </summary>
    public async Task<CoolingApplyResult> ApplyAsync(
        CoolingProfile profile,
        FanCurve? customCurve,
        CancellationToken ct = default)
    {
        var curve = profile == CoolingProfile.Custom
            ? customCurve ?? FanCurve.Default(CoolingProfile.Normal)
            : FanCurve.Default(profile);

        var snapshot = await RefreshAsync(ct).ConfigureAwait(false);

        if (!_nvml.IsAvailable)
        {
            return new CoolingApplyResult(false,
                "No hay NVML disponible. El control de ventiladores queda en manos de la BIOS/UEFI.", snapshot);
        }

        var controllable = Enumerable.Range(0, _nvml.Devices.Count)
            .Where(i => _nvml.Devices[i].FanCount > 0)
            .ToArray();

        if (controllable.Length == 0)
        {
            return new CoolingApplyResult(false,
                "Este equipo no expone ventiladores controlables por software. Se mantiene el control automático.", snapshot);
        }

        if (!Elevation.IsElevated)
        {
            return new CoolingApplyResult(false,
                "Se necesitan permisos de administrador para cambiar la curva. No se ha modificado nada.", snapshot);
        }

        var applied = new List<(int Device, uint Fan, int Target)>();
        var rejected = 0;

        foreach (var deviceIndex in controllable)
        {
            ct.ThrowIfCancellationRequested();

            if (!_nvml.TryReadTemperature(deviceIndex, out var celsius))
            {
                return new CoolingApplyResult(false,
                    "No se pudo leer la temperatura de la GPU. No se aplica una curva a ciegas.", snapshot);
            }

            if (celsius >= FanCurve.WatchdogTemperatureC)
            {
                return new CoolingApplyResult(false,
                    $"La GPU está a {celsius:0} °C, en el límite de seguridad. Se mantiene el control automático.", snapshot);
            }

            var percent = curve.Evaluate((int)Math.Round(celsius));
            for (uint fanIndex = 0; fanIndex < _nvml.Devices[deviceIndex].FanCount; fanIndex++)
            {
                if (_nvml.TrySetFanPercent(deviceIndex, fanIndex, percent))
                {
                    applied.Add((deviceIndex, fanIndex, percent));
                }
                else
                {
                    rejected++;
                }
            }
        }

        if (applied.Count == 0)
        {
            _logger.LogWarning("NVML rechazó el control manual de ventiladores ({Rejected} ventiladores).", rejected);
            return new CoolingApplyResult(false,
                "El controlador rechazó el control manual (habitual en GeForce). Se mantiene el control automático de la BIOS.", snapshot);
        }

        // Verificación real: el driver puede aceptar la llamada y no mover el ventilador.
        // Se espera el tiempo de reacción del firmware y se lee el porcentaje de vuelta.
        CoolingApplyResult? verificationFailure = null;
        try
        {
            await Task.Delay(TimeSpan.FromMilliseconds(1200), ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            verificationFailure = new CoolingApplyResult(false,
                "Aplicación cancelada durante la verificación. Se restaura el control automático.", snapshot);
        }

        var confirmed = new List<(int Device, uint Fan)>();
        if (verificationFailure is null)
        {
            foreach (var (deviceIndex, fanIndex, target) in applied)
            {
                if (_nvml.TryReadFanSpeed(deviceIndex, fanIndex, out var actual) &&
                    Math.Abs(actual - target) <= 12)
                {
                    confirmed.Add((deviceIndex, fanIndex));
                }
            }

            if (confirmed.Count == 0)
            {
                verificationFailure = new CoolingApplyResult(false,
                    "La escritura fue aceptada, pero la lectura no confirma el cambio. Se mantiene el control automático de la BIOS.", snapshot);
            }
        }

        if (verificationFailure is not null)
        {
            foreach (var (deviceIndex, fanIndex, _) in applied)
            {
                _nvml.TryRestoreAutomatic(deviceIndex, fanIndex);
            }

            return verificationFailure;
        }

        lock (_gate)
        {
            _controlled.Clear();
            _controlled.AddRange(confirmed);
            _activeProfile = profile;
            _activeCurve = curve;
            SavedProfile = profile;
            SavedCurve = curve;
            WatchdogEnabled = true;
            _failedWrites = 0;
        }

        StartWatchdog();
        Save();

        var rejectedTotal = rejected + (applied.Count - confirmed.Count);
        var message = rejectedTotal > 0
            ? $"Curva verificada en {confirmed.Count} ventilador(es); {rejectedTotal} no confirmado(s) y devuelto(s) al automático. Watchdog activo."
            : $"Curva {FanCurve.Label(profile)} aplicada y verificada en {confirmed.Count} ventilador(es). Watchdog activo cada 5 s.";

        _logger.LogInformation("Curva de refrigeración aplicada: {Message}", message);
        return new CoolingApplyResult(true, message, snapshot);
    }

    /// <summary>Devuelve todos los ventiladores controlados al automático del controlador.</summary>
    public async Task<string> RestoreAutomaticAsync()
    {
        List<(int Device, uint Fan)> controlled;
        lock (_gate)
        {
            controlled = _controlled.ToList();
            _controlled.Clear();
            _activeCurve = null;
        }

        var restored = 0;
        foreach (var (device, fan) in controlled)
        {
            if (_nvml.TryRestoreAutomatic(device, fan)) restored++;
        }

        Save();
        await Task.CompletedTask;
        return controlled.Count == 0
            ? "No había ninguna curva aplicada por Cloud Modz; el control ya era automático."
            : $"Control automático restaurado en {restored}/{controlled.Count} ventilador(es).";
    }

    private void StartWatchdog()
    {
        if (_monitorTask is { IsCompleted: false }) return;

        _monitorTask = Task.Run(async () =>
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(5));
            try
            {
                while (await timer.WaitForNextTickAsync(_monitorCts.Token).ConfigureAwait(false))
                {
                    await WatchdogTickAsync().ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Cierre normal.
            }
        });
    }

    private async Task WatchdogTickAsync()
    {
        FanCurve? curve;
        List<(int Device, uint Fan)> controlled;
        lock (_gate)
        {
            curve = _activeCurve;
            controlled = _controlled.ToList();
        }

        if (curve is null || controlled.Count == 0) return;

        foreach (var deviceIndex in controlled.Select(c => c.Device).Distinct())
        {
            if (!_nvml.TryReadTemperature(deviceIndex, out var celsius))
            {
                await EmergencyRestoreAsync("No se pudo leer la temperatura durante el watchdog.").ConfigureAwait(false);
                return;
            }

            if (celsius >= FanCurve.WatchdogTemperatureC)
            {
                await EmergencyRestoreAsync($"Temperatura crítica ({celsius:0} °C). Control automático restaurado.").ConfigureAwait(false);
                return;
            }

            var percent = curve.Evaluate((int)Math.Round(celsius));
            var any = false;
            foreach (var (device, fan) in controlled.Where(c => c.Device == deviceIndex))
            {
                if (_nvml.TrySetFanPercent(device, fan, percent)) any = true;
            }

            if (!any)
            {
                _failedWrites++;
                if (_failedWrites >= 3)
                {
                    await EmergencyRestoreAsync("El controlador dejó de aceptar la curva. Control automático restaurado.").ConfigureAwait(false);
                    return;
                }
            }
            else
            {
                _failedWrites = 0;
            }
        }
    }

    private async Task EmergencyRestoreAsync(string reason)
    {
        _logger.LogWarning("Watchdog térmico: {Reason}", reason);
        await RestoreAutomaticAsync().ConfigureAwait(false);
        WatchdogEnabled = false;
        Save();
    }

    public void StopWatchdog()
    {
        lock (_gate)
        {
            _activeCurve = null;
        }

        _ = RestoreAutomaticAsync();
        _monitorCts.Cancel();
    }

    private void LoadSaved()
    {
        try
        {
            if (!File.Exists(ConfigPath)) return;
            var saved = JsonSerializer.Deserialize<SavedCooling>(File.ReadAllText(ConfigPath));
            if (saved is null) return;

            SavedProfile = Enum.IsDefined(saved.Profile) ? saved.Profile : CoolingProfile.Normal;
            SavedCurve = saved.Points is { Length: >= 2 }
                ? new FanCurve(saved.Points.Select(p => new FanCurvePoint(p.TemperatureC, p.Percent)))
                : FanCurve.Default(SavedProfile);
            WatchdogEnabled = saved.WatchdogEnabled;
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo leer la configuración de refrigeración; se usan valores seguros.");
            SavedCurve = FanCurve.Default(CoolingProfile.Normal);
        }
    }

    private void Save()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var saved = new SavedCooling(
                SavedProfile,
                SavedCurve.Points.Select(p => new SavedPoint(p.TemperatureC, p.Percent)).ToArray(),
                WatchdogEnabled,
                DateTimeOffset.Now);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(saved, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo guardar la configuración de refrigeración.");
        }
    }

    private sealed record SavedPoint(int TemperatureC, int Percent);
    private sealed record SavedCooling(CoolingProfile Profile, SavedPoint[] Points, bool WatchdogEnabled, DateTimeOffset SavedAt);

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        try
        {
            if (_controlled.Count > 0) RestoreAutomaticAsync().GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "No se pudo restaurar el control automático al cerrar.");
        }

        _monitorCts.Cancel();
        _monitorCts.Dispose();
        _nvml.Dispose();
    }
}