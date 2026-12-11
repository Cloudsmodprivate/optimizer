using System.Text.Json;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Registry;
using Microsoft.Win32;

namespace CloudModz.Infrastructure.Changes;

/// <summary>
/// Aplica TcpAckFrequency y TCPNoDelay a cada interfaz de red existente.
/// Se enumeran las interfaces en tiempo de captura para poder revertir exactamente
/// en las mismas claves, aunque el adaptador se haya reconectado después.
/// </summary>
public sealed class TcpInterfaceTweakChange : SystemChange
{
    private const string InterfacesRoot = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters\Interfaces";

    private sealed record InterfaceState(string Id, bool AckExists, int? Ack, bool NoDelayExists, int? NoDelay);
    private sealed record State(List<InterfaceState> Interfaces);

    private readonly int _ackFrequency;
    private readonly int _noDelay;

    public TcpInterfaceTweakChange(int ackFrequency = 1, int noDelay = 1)
    {
        _ackFrequency = ackFrequency;
        _noDelay = noDelay;
    }

    public override string Id => "net:tcp-nagle";
    public override string Title => $"Desactivar Nagle en {InterfacesRoot}";

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var states = new List<InterfaceState>();
        foreach (var iface in RegistryReader.GetSubKeyNames(RegistryHive.LocalMachine, InterfacesRoot))
        {
            var path = $@"{InterfacesRoot}\{iface}";
            var ack = RegistryReader.GetInt(RegistryHive.LocalMachine, path, "TcpAckFrequency");
            var nd = RegistryReader.GetInt(RegistryHive.LocalMachine, path, "TCPNoDelay");
            states.Add(new InterfaceState(iface, ack is not null, ack, nd is not null, nd));
        }

        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(new State(states))));
    }

    public override Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null || state.Interfaces.Count == 0)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se encontraron interfaces de red para ajustar."));
        }

        var written = 0;
        foreach (var iface in state.Interfaces)
        {
            var path = $@"{InterfacesRoot}\{iface.Id}";
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path, writable: true);
                if (key is null) continue;

                key.SetValue("TcpAckFrequency", _ackFrequency, RegistryValueKind.DWord);
                key.SetValue("TCPNoDelay", _noDelay, RegistryValueKind.DWord);
                written++;
            }
            catch (UnauthorizedAccessException)
            {
                return Task.FromResult(ChangeOutcome.Failed("Permisos insuficientes. Se requiere administrador."));
            }
            catch
            {
                // Una interfaz bloqueada no invalida el resto.
            }
        }

        return written == 0
            ? Task.FromResult(ChangeOutcome.Failed("No se pudo escribir en ninguna interfaz."))
            : Task.FromResult(ChangeOutcome.Ok($"Ajuste aplicado en {written} interfaz(es). Requiere reiniciar para surtir efecto."));
    }

    public override Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null) return Task.FromResult(ChangeOutcome.Failed("Respaldo ilegible."));

        foreach (var iface in state.Interfaces)
        {
            var path = $@"{InterfacesRoot}\{iface.Id}";
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
                using var key = baseKey.OpenSubKey(path, writable: true);
                if (key is null) continue;

                if (iface.AckExists && iface.Ack is not null) key.SetValue("TcpAckFrequency", iface.Ack.Value, RegistryValueKind.DWord);
                else key.DeleteValue("TcpAckFrequency", throwOnMissingValue: false);

                if (iface.NoDelayExists && iface.NoDelay is not null) key.SetValue("TCPNoDelay", iface.NoDelay.Value, RegistryValueKind.DWord);
                else key.DeleteValue("TCPNoDelay", throwOnMissingValue: false);
            }
            catch { /* interfaz eliminada o sin permisos */ }
        }

        return Task.FromResult(ChangeOutcome.Ok("Valores de red anteriores restaurados."));
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var interfaces = RegistryReader.GetSubKeyNames(RegistryHive.LocalMachine, InterfacesRoot);
        if (interfaces.Count == 0) return Task.FromResult<bool?>(null);

        var allApplied = true;
        foreach (var iface in interfaces)
        {
            var path = $@"{InterfacesRoot}\{iface}";
            var ack = RegistryReader.GetInt(RegistryHive.LocalMachine, path, "TcpAckFrequency");
            if (ack != _ackFrequency) { allApplied = false; break; }
        }

        return Task.FromResult<bool?>(allApplied);
    }
}
