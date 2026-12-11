using System.Text.Json;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Power;

namespace CloudModz.Infrastructure.Changes;

/// <summary>Activa un esquema de energía por GUID y recuerda el anterior.</summary>
public sealed class PowerPlanChange : SystemChange
{
    private sealed record State(Guid Previous);

    private readonly Guid _plan;
    private readonly string _label;

    public PowerPlanChange(Guid plan, string label)
    {
        _plan = plan;
        _label = label;
    }

    public override string Id => $"powerplan:{_plan:D}";
    public override string Title => $"Plan de energía: {_label}";

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var previous = PowerInterop.GetActiveScheme() ?? PowerIds.Balanced;
        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(new State(previous))));
    }

    public override Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var plan = _plan;
        var rc = PowerInterop.PowerSetActiveScheme(IntPtr.Zero, ref plan);
        if (rc != PowerInterop.ErrorSuccess)
        {
            return Task.FromResult(ChangeOutcome.Failed(
                $"El plan '{_label}' no está disponible en este equipo. En equipos modernos Windows puede ocultar los planes de alto rendimiento.",
                $"código {rc}"));
        }

        var active = PowerInterop.GetActiveScheme();
        if (active is null || active.Value != _plan)
        {
            return Task.FromResult(ChangeOutcome.Failed("Windows no confirmó el cambio de plan de energía."));
        }

        return Task.FromResult(ChangeOutcome.Ok($"Plan de energía activo: {_label}."));
    }

    public override Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null) return Task.FromResult(ChangeOutcome.Failed("Respaldo ilegible."));

        var plan = state.Previous;
        PowerInterop.PowerSetActiveScheme(IntPtr.Zero, ref plan);
        return Task.FromResult(ChangeOutcome.Ok("Plan de energía anterior restaurado."));
    }

    public override Task<string> DescribeCurrentAsync(CancellationToken ct)
    {
        var active = PowerInterop.GetActiveScheme();
        if (active is null) return Task.FromResult("(no disponible)");
        if (active.Value == PowerIds.HighPerformance) return Task.FromResult("Alto rendimiento");
        if (active.Value == PowerIds.UltimatePerformance) return Task.FromResult("Rendimiento máximo");
        if (active.Value == PowerIds.PowerSaver) return Task.FromResult("Ahorro de energía");
        if (active.Value == PowerIds.Balanced) return Task.FromResult("Equilibrado");
        return Task.FromResult(active.Value.ToString());
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var active = PowerInterop.GetActiveScheme();
        if (active is null) return Task.FromResult<bool?>(null);
        return Task.FromResult<bool?>(active.Value == _plan);
    }
}
