using System.Text.Json;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Registry;
using Microsoft.Win32;

namespace CloudModz.Infrastructure.Changes;

/// <summary>
/// Tipo de arranque de un servicio. Escribe <c>Start</c> en la clave del servicio,
/// que es exactamente lo que el SCM lee al iniciar sesión.
/// </summary>
public sealed class ServiceStartupChange : SystemChange
{
    public const int Boot = 0;
    public const int System = 1;
    public const int Automatic = 2;
    public const int Manual = 3;
    public const int Disabled = 4;

    private sealed record State(bool Exists, int? Start, string? DisplayName);

    private readonly string _serviceName;
    private readonly int _targetStart;

    public ServiceStartupChange(string serviceName, int targetStart)
    {
        _serviceName = serviceName;
        _targetStart = targetStart;
    }

    public override string Id => $"svc:{_serviceName}";
    public override string Title => $"Servicio {_serviceName} -> {DescribeStart(_targetStart)}";

    private string KeyPath => $@"SYSTEM\CurrentControlSet\Services\{_serviceName}";

    public static string DescribeStart(int start) => start switch
    {
        Automatic => "Automático",
        Manual => "Manual",
        Disabled => "Deshabilitado",
        Boot => "Arranque",
        System => "Sistema",
        _ => start.ToString()
    };

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var start = RegistryReader.GetInt(RegistryHive.LocalMachine, KeyPath, "Start");
        var exists = start is not null;
        var display = RegistryReader.GetString(RegistryHive.LocalMachine, KeyPath, "DisplayName");
        var state = new State(exists, start, display);
        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(state)));
    }

    public override Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var current = RegistryReader.GetInt(RegistryHive.LocalMachine, KeyPath, "Start");
        if (current is null)
        {
            return Task.FromResult(ChangeOutcome.Failed($"El servicio '{_serviceName}' no existe en este equipo."));
        }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(KeyPath, writable: true);
            if (key is null)
            {
                return Task.FromResult(ChangeOutcome.Failed("No se pudo abrir la clave del servicio. Se requiere administrador."));
            }

            key.SetValue("Start", _targetStart, RegistryValueKind.DWord);

            var verify = RegistryReader.GetInt(RegistryHive.LocalMachine, KeyPath, "Start");
            if (verify != _targetStart)
            {
                return Task.FromResult(ChangeOutcome.Failed("El tipo de arranque no quedó con el valor esperado.",
                    $"actual={verify} esperado={_targetStart}"));
            }

            return Task.FromResult(ChangeOutcome.Ok(
                $"Tipo de arranque establecido en {DescribeStart(_targetStart)}. Se aplica al reiniciar el servicio o Windows."));
        }
        catch (UnauthorizedAccessException)
        {
            return Task.FromResult(ChangeOutcome.Failed("Permisos insuficientes. Se requiere administrador."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se pudo cambiar el tipo de arranque.", ex.Message));
        }
    }

    public override Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state?.Start is null)
        {
            return Task.FromResult(ChangeOutcome.Failed("No hay valor previo registrado para este servicio."));
        }

        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = baseKey.OpenSubKey(KeyPath, writable: true);
            if (key is null) return Task.FromResult(ChangeOutcome.Failed("No se pudo abrir la clave del servicio."));

            key.SetValue("Start", state.Start.Value, RegistryValueKind.DWord);
            return Task.FromResult(ChangeOutcome.Ok($"Restaurado a {DescribeStart(state.Start.Value)}."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se pudo restaurar el tipo de arranque.", ex.Message));
        }
    }

    public override Task<string> DescribeCurrentAsync(CancellationToken ct)
    {
        var start = RegistryReader.GetInt(RegistryHive.LocalMachine, KeyPath, "Start");
        return Task.FromResult(start is null ? "(servicio ausente)" : DescribeStart(start.Value));
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var current = RegistryReader.GetInt(RegistryHive.LocalMachine, KeyPath, "Start");
        if (current is null) return Task.FromResult<bool?>(null);
        return Task.FromResult<bool?>(current.Value == _targetStart);
    }
}
