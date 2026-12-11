using System.Text.Json;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Process;

namespace CloudModz.Infrastructure.Changes;

/// <summary>
/// Ajuste del almacén de arranque mediante bcdedit. Solo para el perfil Extremo:
/// un valor erróneo puede impedir el arranque. El estado previo se conserva para revertir.
/// </summary>
public sealed class BcdSettingChange : SystemChange
{
    private sealed record State(string Setting, string? PreviousValue);

    private readonly string _setting;
    private readonly string _value;

    public BcdSettingChange(string setting, string value)
    {
        _setting = setting;
        _value = value;
    }

    public override string Id => $"bcd:{_setting}";
    public override string Title => $"BCD: {_setting} = {_value}";

    public override async Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var output = await EnumerateAsync(ct).ConfigureAwait(false);
        return new ChangeSnapshot(Id, JsonSerializer.Serialize(new State(_setting, FindValue(output, _setting))));
    }

    public override async Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync("bcdedit.exe",
            ["/set", "{current}", _setting, _value], TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return ChangeOutcome.Failed("bcdedit rechazó el cambio.",
                string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError);
        }

        var output = await EnumerateAsync(ct).ConfigureAwait(false);
        var applied = FindValue(output, _setting);
        return applied is null
            ? ChangeOutcome.Failed("El valor BCD no aparece tras el cambio.")
            : ChangeOutcome.Ok($"Valor BCD '{_setting}' establecido.");
    }

    public override async Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null) return ChangeOutcome.Failed("Respaldo ilegible.");

        var arguments = state.PreviousValue is null
            ? new[] { "/deletevalue", "{current}", state.Setting }
            : new[] { "/set", "{current}", state.Setting, state.PreviousValue };

        var result = await ProcessRunner.RunAsync("bcdedit.exe", arguments, TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        return result.Succeeded
            ? ChangeOutcome.Ok("Configuración de arranque anterior restaurada.")
            : ChangeOutcome.Failed("No se pudo restaurar el valor BCD.", result.StandardError);
    }

    public override async Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var output = await EnumerateAsync(ct).ConfigureAwait(false);
        var current = FindValue(output, _setting);
        if (current is null && output is null) return null;
        return string.Equals(current, _value, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task<string?> EnumerateAsync(CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync("bcdedit.exe", ["/enum", "{current}"], TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);
        return result.Succeeded ? result.StandardOutput : null;
    }

    private static string? FindValue(string? output, string setting)
    {
        if (output is null) return null;
        foreach (var rawLine in output.Split('\n'))
        {
            var line = rawLine.Trim();
            var space = line.IndexOf(' ');
            if (space <= 0) continue;
            var key = line[..space];
            if (!key.Equals(setting, StringComparison.OrdinalIgnoreCase)) continue;
            return line[(space + 1)..].Trim();
        }
        return null;
    }
}
