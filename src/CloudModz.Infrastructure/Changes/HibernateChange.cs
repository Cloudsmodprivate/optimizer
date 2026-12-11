using System.Text.Json;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Process;
using CloudModz.Infrastructure.Registry;
using Microsoft.Win32;

namespace CloudModz.Infrastructure.Changes;

/// <summary>Activa o desactiva la hibernación con powercfg, lo que libera o restaura hiberfil.sys.</summary>
public sealed class HibernateChange : SystemChange
{
    private sealed record State(bool Enabled);

    private readonly bool _enable;

    public HibernateChange(bool enable) => _enable = enable;

    public override string Id => "power:hibernate";
    public override string Title => _enable ? "Activar hibernación" : "Desactivar hibernación (libera hiberfil.sys)";

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var enabled = IsHibernateEnabled();
        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(new State(enabled))));
    }

    public override async Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync("powercfg.exe", ["/hibernate", _enable ? "on" : "off"],
            TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return ChangeOutcome.Failed("powercfg rechazó el cambio.",
                string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError);
        }

        return IsHibernateEnabled() == _enable
            ? ChangeOutcome.Ok(_enable ? "Hibernación activada." : "Hibernación desactivada y archivo liberado.")
            : ChangeOutcome.Failed("El estado de hibernación no cambió.");
    }

    public override async Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null) return ChangeOutcome.Failed("Respaldo ilegible.");

        var result = await ProcessRunner.RunAsync("powercfg.exe", ["/hibernate", state.Enabled ? "on" : "off"],
            TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

        return result.Succeeded
            ? ChangeOutcome.Ok("Estado de hibernación anterior restaurado.")
            : ChangeOutcome.Failed("No se pudo restaurar el estado de hibernación.", result.StandardError);
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
        => Task.FromResult<bool?>(IsHibernateEnabled() == _enable);

    public override Task<string> DescribeCurrentAsync(CancellationToken ct)
        => Task.FromResult(IsHibernateEnabled() ? "Activada" : "Desactivada");

    private static bool IsHibernateEnabled()
    {
        var value = RegistryReader.GetInt(RegistryHive.LocalMachine,
            @"SYSTEM\CurrentControlSet\Control\Power", "HibernateEnabled");
        return value is 1;
    }
}
