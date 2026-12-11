using System.Text.Json;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Power;

namespace CloudModz.Infrastructure.Changes;

/// <summary>
/// Ajuste de un valor del esquema de energía activo mediante powrprof.
/// Reversible: restaura los índices AC/DC capturados.
/// </summary>
public sealed class PowerSettingChange : SystemChange
{
    private sealed record State(Guid Scheme, Guid SubGroup, Guid Setting, bool AcValid, uint Ac, bool DcValid, uint Dc);

    private readonly Guid _subGroup;
    private readonly Guid _setting;
    private readonly uint _targetAc;
    private readonly uint? _targetDc;
    private readonly string _label;

    public PowerSettingChange(Guid subGroup, Guid setting, uint targetAc, uint? targetDc, string label)
    {
        _subGroup = subGroup;
        _setting = setting;
        _targetAc = targetAc;
        _targetDc = targetDc;
        _label = label;
    }

    public override string Id => $"power:{_setting:D}";
    public override string Title => $"Energía: {_label} = {_targetAc}";

    public override Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var scheme = PowerInterop.GetActiveScheme() ?? PowerIds.Balanced;
        var acOk = PowerInterop.TryReadAc(scheme, _subGroup, _setting, out var ac);
        var dcOk = PowerInterop.TryReadDc(scheme, _subGroup, _setting, out var dc);
        var state = new State(scheme, _subGroup, _setting, acOk, ac, dcOk, dc);
        return Task.FromResult(new ChangeSnapshot(Id, JsonSerializer.Serialize(state)));
    }

    public override Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        try
        {
            var active = PowerInterop.GetActiveScheme();
            if (active is null)
            {
                return Task.FromResult(ChangeOutcome.Failed("No se pudo leer el esquema de energía activo."));
            }

            var scheme = active.Value;
            var subGroup = _subGroup;
            var setting = _setting;

            if (!PowerInterop.TryReadAc(scheme, subGroup, setting, out _))
            {
                return Task.FromResult(ChangeOutcome.Failed(
                    "El ajuste de energía no existe en este esquema. El equipo no expone ese parámetro."));
            }

            var rc = PowerInterop.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, _targetAc);
            if (rc != PowerInterop.ErrorSuccess)
            {
                return Task.FromResult(ChangeOutcome.Failed(
                    "Windows no aceptó el ajuste de energía. Puede requerir administrador o estar bloqueado por el fabricante.",
                    $"código {rc}"));
            }

            if (_targetDc is { } dcValue)
            {
                PowerInterop.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, dcValue);
            }

            PowerInterop.PowerSetActiveScheme(IntPtr.Zero, ref scheme);

            if (!PowerInterop.TryReadAc(scheme, subGroup, setting, out var verify) || verify != _targetAc)
            {
                return Task.FromResult(ChangeOutcome.Failed("El valor de energía no quedó aplicado.", $"actual={verify} esperado={_targetAc}"));
            }

            return Task.FromResult(ChangeOutcome.Ok($"Ajuste '{_label}' aplicado al esquema activo."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se pudo escribir el ajuste de energía.", ex.Message));
        }
    }

    public override Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        try
        {
            var state = JsonSerializer.Deserialize<State>(prior.StateJson);
            if (state is null) return Task.FromResult(ChangeOutcome.Failed("Respaldo ilegible."));

            var scheme = state.Scheme;
            var subGroup = state.SubGroup;
            var setting = state.Setting;

            if (state.AcValid)
            {
                PowerInterop.PowerWriteACValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, state.Ac);
            }
            if (state.DcValid)
            {
                PowerInterop.PowerWriteDCValueIndex(IntPtr.Zero, ref scheme, ref subGroup, ref setting, state.Dc);
            }

            PowerInterop.PowerSetActiveScheme(IntPtr.Zero, ref scheme);
            return Task.FromResult(ChangeOutcome.Ok("Valor de energía anterior restaurado."));
        }
        catch (Exception ex)
        {
            return Task.FromResult(ChangeOutcome.Failed("No se pudo restaurar el ajuste de energía.", ex.Message));
        }
    }

    public override Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var scheme = PowerInterop.GetActiveScheme();
        if (scheme is null) return Task.FromResult<bool?>(null);
        if (!PowerInterop.TryReadAc(scheme.Value, _subGroup, _setting, out var value)) return Task.FromResult<bool?>(null);
        return Task.FromResult<bool?>(value == _targetAc);
    }
}
