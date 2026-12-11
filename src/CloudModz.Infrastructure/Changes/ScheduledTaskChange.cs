using System.Text.Json;
using System.Xml.Linq;
using CloudModz.Core.Abstractions;
using CloudModz.Infrastructure.Process;

namespace CloudModz.Infrastructure.Changes;

/// <summary>
/// Habilita o deshabilita una tarea programada de Windows mediante schtasks.
/// El estado previo se lee del XML exportado, cuyas etiquetas no están traducidas.
/// </summary>
public sealed class ScheduledTaskChange : SystemChange
{
    private sealed record State(string TaskPath, bool Enabled, bool Existed);

    private readonly string _taskPath;
    private readonly bool _enable;

    public ScheduledTaskChange(string taskPath, bool enable)
    {
        _taskPath = taskPath;
        _enable = enable;
    }

    public override string Id => $"task:{_taskPath}";
    public override string Title => $"{(_enable ? "Habilitar" : "Deshabilitar")} tarea programada {_taskPath}";

    public override async Task<ChangeSnapshot> CaptureAsync(CancellationToken ct)
    {
        var (existed, enabled) = await QueryAsync(ct).ConfigureAwait(false);
        var state = new State(_taskPath, enabled, existed);
        return new ChangeSnapshot(Id, JsonSerializer.Serialize(state));
    }

    public override async Task<ChangeOutcome> ApplyAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var (existed, enabled) = await QueryAsync(ct).ConfigureAwait(false);
        if (!existed)
        {
            return ChangeOutcome.Failed($"La tarea '{_taskPath}' no existe en este equipo.");
        }

        if (enabled == _enable)
        {
            return ChangeOutcome.Ok("La tarea ya estaba en el estado solicitado.");
        }

        var result = await ProcessRunner.RunAsync("schtasks.exe",
            ["/Change", "/TN", _taskPath, _enable ? "/ENABLE" : "/DISABLE"],
            TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

        if (!result.Succeeded)
        {
            return ChangeOutcome.Failed("schtasks rechazó el cambio.",
                string.IsNullOrWhiteSpace(result.StandardError) ? result.StandardOutput : result.StandardError);
        }

        var (_, after) = await QueryAsync(ct).ConfigureAwait(false);
        if (after != _enable)
        {
            return ChangeOutcome.Failed("La tarea no quedó en el estado esperado tras el cambio.");
        }

        return ChangeOutcome.Ok(_enable ? "Tarea habilitada." : "Tarea deshabilitada.");
    }

    public override async Task<ChangeOutcome> RevertAsync(ChangeSnapshot prior, CancellationToken ct)
    {
        var state = JsonSerializer.Deserialize<State>(prior.StateJson);
        if (state is null) return ChangeOutcome.Failed("Respaldo ilegible.");
        if (!state.Existed) return ChangeOutcome.Ok("La tarea no existía; no hay nada que restaurar.");

        var result = await ProcessRunner.RunAsync("schtasks.exe",
            ["/Change", "/TN", state.TaskPath, state.Enabled ? "/ENABLE" : "/DISABLE"],
            TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

        return result.Succeeded
            ? ChangeOutcome.Ok("Estado anterior de la tarea restaurado.")
            : ChangeOutcome.Failed("No se pudo restaurar la tarea.", result.StandardError);
    }

    public override async Task<bool?> IsAppliedAsync(CancellationToken ct)
    {
        var (existed, enabled) = await QueryAsync(ct).ConfigureAwait(false);
        if (!existed) return null;
        return enabled == _enable;
    }

    private async Task<(bool Existed, bool Enabled)> QueryAsync(CancellationToken ct)
    {
        var result = await ProcessRunner.RunAsync("schtasks.exe",
            ["/Query", "/TN", _taskPath, "/XML"], TimeSpan.FromSeconds(30), ct).ConfigureAwait(false);

        if (!result.Succeeded || string.IsNullOrWhiteSpace(result.StandardOutput))
        {
            return (false, true);
        }

        try
        {
            var doc = XDocument.Parse(result.StandardOutput);
            var enabledElement = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "Enabled");
            if (enabledElement is null) return (true, true);
            return (true, !string.Equals(enabledElement.Value.Trim(), "false", StringComparison.OrdinalIgnoreCase));
        }
        catch
        {
            return (true, true);
        }
    }
}
