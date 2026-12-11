using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Hardware;
using CloudModz.Infrastructure.Security;
using CloudModz.Optimization.Compatibility;
using Microsoft.Extensions.Logging;

namespace CloudModz.Optimization.Engine;

/// <summary>
/// Ejecuta el pipeline obligatorio: comprobar -> respaldar -> aplicar -> verificar -> registrar.
/// Si un cambio falla, revierte los que sí se aplicaron y deja constancia del error.
/// </summary>
public sealed class TweakEngine : ITweakEngine
{
    private static readonly TimeSpan HardwareCacheLifetime = TimeSpan.FromSeconds(45);

    private readonly IJournal _journal;
    private readonly IHardwareDetector _detector;
    private readonly CompatibilityEvaluator _evaluator;
    private readonly ILogger<TweakEngine> _logger;

    private HardwareSnapshot? _cachedHardware;
    private DateTimeOffset _cachedAt;

    public TweakEngine(
        IReadOnlyList<TweakDefinition> catalog,
        IJournal journal,
        IHardwareDetector detector,
        CompatibilityEvaluator evaluator,
        ILogger<TweakEngine> logger)
    {
        Catalog = catalog;
        _journal = journal;
        _detector = detector;
        _evaluator = evaluator;
        _logger = logger;
    }

    public IReadOnlyList<TweakDefinition> Catalog { get; }

    public void InvalidateHardwareCache()
    {
        _cachedHardware = null;
    }

    public async Task<HardwareSnapshot> GetHardwareAsync(CancellationToken ct)
    {
        if (_cachedHardware is not null && DateTimeOffset.UtcNow - _cachedAt < HardwareCacheLifetime)
        {
            return _cachedHardware;
        }

        _cachedHardware = await _detector.DetectAsync(ct).ConfigureAwait(false);
        _cachedAt = DateTimeOffset.UtcNow;
        return _cachedHardware;
    }

    public async Task<TweakStatus> GetStatusAsync(string tweakId, CancellationToken ct)
    {
        var tweak = Find(tweakId);
        var hardware = await GetHardwareAsync(ct).ConfigureAwait(false);
        var verdicts = _evaluator.Evaluate(tweak, hardware);

        var states = new List<bool?>();
        foreach (var change in tweak.Changes)
        {
            states.Add(await change.IsAppliedAsync(ct).ConfigureAwait(false));
        }

        var known = states.Where(s => s.HasValue).Select(s => s!.Value).ToList();
        var state = known.Count == 0
            ? ApplyState.Unknown
            : known.All(v => v) ? ApplyState.Applied
            : known.All(v => !v) ? ApplyState.NotApplied
            : ApplyState.Partial;

        return new TweakStatus(tweak, state, verdicts);
    }

    public async Task<IReadOnlyList<TweakStatus>> GetAllStatusesAsync(CancellationToken ct)
    {
        var hardware = await GetHardwareAsync(ct).ConfigureAwait(false);
        var results = new List<TweakStatus>(Catalog.Count);

        foreach (var tweak in Catalog)
        {
            ct.ThrowIfCancellationRequested();
            var verdicts = _evaluator.Evaluate(tweak, hardware);

            var states = new List<bool?>();
            foreach (var change in tweak.Changes)
            {
                states.Add(await change.IsAppliedAsync(ct).ConfigureAwait(false));
            }

            var known = states.Where(s => s.HasValue).Select(s => s!.Value).ToList();
            var state = known.Count == 0
                ? ApplyState.Unknown
                : known.All(v => v) ? ApplyState.Applied
                : known.All(v => !v) ? ApplyState.NotApplied
                : ApplyState.Partial;

            results.Add(new TweakStatus(tweak, state, verdicts));
        }

        return results;
    }

    public async Task<PreflightReport> PreflightAsync(string tweakId, CancellationToken ct)
    {
        var tweak = Find(tweakId);
        var hardware = await GetHardwareAsync(ct).ConfigureAwait(false);
        var verdicts = _evaluator.Evaluate(tweak, hardware);

        var planned = new List<PlannedChange>(tweak.Changes.Count);
        foreach (var change in tweak.Changes)
        {
            string current;
            try { current = await change.DescribeCurrentAsync(ct).ConfigureAwait(false); }
            catch { current = "(sin acceso)"; }

            planned.Add(new PlannedChange(change.Id, change.Title, current, change.Title, change.IsReversible));
        }

        var compatible = verdicts.All(v => v.Satisfied);
        var blockReason = compatible
            ? null
            : string.Join(" ", verdicts.Where(v => !v.Satisfied).Select(v => v.Detail));

        return new PreflightReport(
            tweak,
            compatible,
            planned,
            verdicts,
            blockReason,
            tweak.Changes.Any(c => c.RequiresElevation));
    }

    public async Task<ApplyReport> ApplyAsync(string tweakId, CancellationToken ct)
    {
        var tweak = Find(tweakId);
        var hardware = await GetHardwareAsync(ct).ConfigureAwait(false);
        var verdicts = _evaluator.Evaluate(tweak, hardware);

        if (!verdicts.All(v => v.Satisfied))
        {
            var reason = string.Join(" ", verdicts.Where(v => !v.Satisfied).Select(v => v.Detail));
            _logger.LogWarning("Tweak {Tweak} bloqueado por compatibilidad: {Reason}", tweak.Id, reason);
            return new ApplyReport(tweak.Id, false, string.Empty, [], reason, false);
        }

        if (tweak.Changes.Any(c => c.RequiresElevation) && !Elevation.IsElevated)
        {
            return new ApplyReport(tweak.Id, false, string.Empty, [],
                "Este ajuste requiere permisos de administrador. Reinicia Cloud Modz Optimizer como administrador.", false);
        }

        var operationId = JournalEntry.NewOperationId();
        var captured = new List<(SystemChange Change, ChangeSnapshot Snapshot)>(tweak.Changes.Count);

        // 1) Respaldo obligatorio antes de tocar nada.
        foreach (var change in tweak.Changes)
        {
            try
            {
                captured.Add((change, await change.CaptureAsync(ct).ConfigureAwait(false)));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "No se pudo respaldar {Change} de {Tweak}", change.Id, tweak.Id);
                return new ApplyReport(tweak.Id, false, operationId, [],
                    $"No se pudo crear el respaldo de '{change.Title}'. No se aplicó nada.", false);
            }
        }

        // 2) Aplicación secuencial con reversión en caso de fallo.
        var outcomes = new List<ChangeOutcome>(captured.Count);
        var applied = new List<(SystemChange Change, ChangeSnapshot Snapshot)>();

        foreach (var (change, snapshot) in captured)
        {
            ct.ThrowIfCancellationRequested();
            ChangeOutcome outcome;
            try
            {
                outcome = await change.ApplyAsync(snapshot, ct).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                outcome = ChangeOutcome.Failed("Excepción al aplicar el cambio.", ex.Message);
            }

            outcomes.Add(outcome);
            if (outcome.Success)
            {
                applied.Add((change, snapshot));
                continue;
            }

            // 3) Fallo: revertir lo aplicado, sin afirmar que el tweak quedó.
            foreach (var (rollbackChange, rollbackSnapshot) in Enumerable.Reverse(applied))
            {
                try { await rollbackChange.RevertAsync(rollbackSnapshot, ct).ConfigureAwait(false); }
                catch (Exception ex) { _logger.LogError(ex, "Reversión de emergencia fallida para {Change}", rollbackChange.Id); }
            }

            var journalEntry = BuildEntry(operationId, tweak, captured, "Falló", outcome.Detail ?? outcome.Message);
            await _journal.RecordAsync(journalEntry, ct).ConfigureAwait(false);

            _logger.LogWarning("Tweak {Tweak} falló en {Change}: {Message}", tweak.Id, change.Id, outcome.Message);
            return new ApplyReport(tweak.Id, false, operationId, outcomes,
                $"Error en '{change.Title}': {outcome.Message} Se revirtieron los cambios ya aplicados.", false);
        }

        // 4) Registro de la operación completada.
        var successEntry = BuildEntry(operationId, tweak, captured, "Aplicado", null);
        await _journal.RecordAsync(successEntry, ct).ConfigureAwait(false);

        _logger.LogInformation("Tweak {Tweak} aplicado ({Count} cambios).", tweak.Id, applied.Count);
        return new ApplyReport(tweak.Id, true, operationId, outcomes,
            $"Aplicado y verificado: {applied.Count} cambio(s).", tweak.RequiresRestart);
    }

    public async Task<ApplyReport> RevertAsync(string tweakId, CancellationToken ct)
    {
        var tweak = Find(tweakId);
        var entries = await _journal.GetAppliedEntriesAsync(ct).ConfigureAwait(false);
        var entry = entries.FirstOrDefault(e => e.TweakId == tweak.Id);

        if (entry is null)
        {
            return new ApplyReport(tweak.Id, false, string.Empty, [],
                "No hay ningún cambio aplicado por Cloud Modz para este ajuste.", false);
        }

        if (tweak.Changes.Any(c => c.RequiresElevation) && !Elevation.IsElevated)
        {
            return new ApplyReport(tweak.Id, false, string.Empty, [],
                "La reversión requiere permisos de administrador. Reinicia la aplicación como administrador.", false);
        }

        var outcomes = new List<ChangeOutcome>();

        foreach (var journalChange in Enumerable.Reverse(entry.Changes))
        {
            ct.ThrowIfCancellationRequested();
            var change = tweak.Changes.FirstOrDefault(c => string.Equals(c.Id, journalChange.ChangeId, StringComparison.Ordinal));
            if (change is null)
            {
                outcomes.Add(ChangeOutcome.Failed($"El cambio '{journalChange.ChangeId}' ya no existe en el catálogo."));
                continue;
            }

            try
            {
                var snapshot = new ChangeSnapshot(journalChange.ChangeId, journalChange.PriorStateJson);
                outcomes.Add(await change.RevertAsync(snapshot, ct).ConfigureAwait(false));
            }
            catch (Exception ex)
            {
                outcomes.Add(ChangeOutcome.Failed("Excepción al revertir.", ex.Message));
            }
        }

        var success = outcomes.All(o => o.Success);
        if (success)
        {
            await _journal.MarkRevertedAsync(entry.OperationId, ct).ConfigureAwait(false);
        }

        _logger.LogInformation("Reversión de {Tweak}: {Result}", tweak.Id, success ? "OK" : "con errores");
        return new ApplyReport(tweak.Id, success, entry.OperationId, outcomes,
            success ? "Cambios revertidos al estado original." : "Algunos cambios no pudieron revertirse. Revisa el detalle.",
            false);
    }

    public async Task<ProfileReport> ApplyProfileAsync(TweakProfile profile, IProgress<TweakProgress>? progress, CancellationToken ct)
    {
        var targets = Catalog
            .Where(t => t.Profiles.Contains(profile))
            .OrderBy(t => t.Risk)
            .ThenBy(t => t.Category)
            .ToList();

        var results = new List<ApplyReport>(targets.Count);
        var skipped = 0;

        var hardware = await GetHardwareAsync(ct).ConfigureAwait(false);

        for (var i = 0; i < targets.Count; i++)
        {
            var tweak = targets[i];
            ct.ThrowIfCancellationRequested();
            progress?.Report(new TweakProgress(i + 1, targets.Count, tweak.Name, "Aplicando"));

            // Un ajuste de riesgo alto nunca entra en una ejecución automática de perfil.
            if (tweak.RequiresExplicitConfirmation && profile != TweakProfile.Performance)
            {
                skipped++;
                continue;
            }

            var verdicts = _evaluator.Evaluate(tweak, hardware);
            if (!verdicts.All(v => v.Satisfied))
            {
                skipped++;
                continue;
            }

            var status = await GetStatusAsync(tweak.Id, ct).ConfigureAwait(false);
            if (status.State == ApplyState.Applied)
            {
                skipped++;
                continue;
            }

            results.Add(await ApplyAsync(tweak.Id, ct).ConfigureAwait(false));
        }

        progress?.Report(new TweakProgress(targets.Count, targets.Count, "Completado", "Verificando"));

        return new ProfileReport(
            profile,
            results,
            results.Count(r => r.Success),
            results.Count(r => !r.Success),
            skipped,
            results.Any(r => r.Success && r.RestartRequired));
    }

    private static JournalEntry BuildEntry(
        string operationId,
        TweakDefinition tweak,
        IReadOnlyList<(SystemChange Change, ChangeSnapshot Snapshot)> captured,
        string result,
        string? error) => new()
        {
            OperationId = operationId,
            TweakId = tweak.Id,
            TweakName = tweak.Name,
            Timestamp = DateTimeOffset.Now,
            Kind = OperationKind.Apply,
            Result = result,
            Error = error,
            Reverted = false,
            Changes = captured
                .Select(c => new JournalChange(c.Change.Id, c.Change.Title, c.Snapshot.StateJson, c.Change.IsReversible))
                .ToList()
        };

    private TweakDefinition Find(string tweakId) =>
        Catalog.FirstOrDefault(t => string.Equals(t.Id, tweakId, StringComparison.Ordinal))
        ?? throw new KeyNotFoundException($"No existe el tweak '{tweakId}'.");
}
