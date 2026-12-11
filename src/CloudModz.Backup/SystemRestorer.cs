using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using Microsoft.Extensions.Logging;

namespace CloudModz.Backup;

/// <summary>
/// Deshace todo lo aplicado por Cloud Modz usando el diario de operaciones.
/// No depende del punto de restauración de Windows: es la red de seguridad principal.
/// </summary>
public sealed class SystemRestorer : ISystemRestorer
{
    private readonly IJournal _journal;
    private readonly IReadOnlyList<TweakDefinition> _catalog;
    private readonly ILogger<SystemRestorer> _logger;

    public SystemRestorer(IJournal journal, IReadOnlyList<TweakDefinition> catalog, ILogger<SystemRestorer> logger)
    {
        _journal = journal;
        _catalog = catalog;
        _logger = logger;
    }

    public async Task<RestoreReport> UndoAllAsync(IProgress<TweakProgress>? progress, CancellationToken ct)
    {
        var entries = await _journal.GetAppliedEntriesAsync(ct).ConfigureAwait(false);
        var errors = new List<string>();
        var restored = 0;

        for (var i = 0; i < entries.Count; i++)
        {
            ct.ThrowIfCancellationRequested();
            var entry = entries[i];
            progress?.Report(new TweakProgress(i + 1, entries.Count, entry.TweakName, "Restaurando"));

            var tweak = _catalog.FirstOrDefault(t => string.Equals(t.Id, entry.TweakId, StringComparison.Ordinal));
            if (tweak is null)
            {
                errors.Add($"{entry.TweakName}: el ajuste ya no existe en esta versión del catálogo.");
                continue;
            }

            var ok = await RevertEntryAsync(tweak, entry, ct).ConfigureAwait(false);
            if (ok) restored++;
            else errors.Add($"{entry.TweakName}: no se pudo revertir por completo.");
        }

        progress?.Report(new TweakProgress(entries.Count, entries.Count, "Restauración finalizada", "Listo"));
        _logger.LogInformation("Deshacer todo: {Restored}/{Total} operaciones revertidas.", restored, entries.Count);

        return new RestoreReport(entries.Count, restored, entries.Count - restored, errors,
            errors.Count == 0 && (entries.Count == 0 || restored == entries.Count));
    }

    public async Task<RestoreReport> UndoTweakAsync(string tweakId, CancellationToken ct)
    {
        var entries = await _journal.GetAppliedEntriesAsync(ct).ConfigureAwait(false);
        var entry = entries.FirstOrDefault(e => string.Equals(e.TweakId, tweakId, StringComparison.Ordinal));
        if (entry is null)
        {
            return new RestoreReport(0, 0, 0, [], true);
        }

        var tweak = _catalog.FirstOrDefault(t => string.Equals(t.Id, tweakId, StringComparison.Ordinal));
        if (tweak is null)
        {
            return new RestoreReport(1, 0, 1, [$"{tweakId}: el ajuste ya no existe en el catálogo."], false);
        }

        var ok = await RevertEntryAsync(tweak, entry, ct).ConfigureAwait(false);
        return ok
            ? new RestoreReport(1, 1, 0, [], true)
            : new RestoreReport(1, 0, 1, [$"{entry.TweakName}: no se pudo revertir por completo."], false);
    }

    private async Task<bool> RevertEntryAsync(TweakDefinition tweak, JournalEntry entry, CancellationToken ct)
    {
        var allOk = true;

        foreach (var journalChange in Enumerable.Reverse(entry.Changes))
        {
            ct.ThrowIfCancellationRequested();
            var change = tweak.Changes.FirstOrDefault(c => string.Equals(c.Id, journalChange.ChangeId, StringComparison.Ordinal));
            if (change is null)
            {
                _logger.LogWarning("Cambio {Change} no encontrado en {Tweak} al revertir.", journalChange.ChangeId, tweak.Id);
                allOk = false;
                continue;
            }

            try
            {
                var snapshot = new ChangeSnapshot(journalChange.ChangeId, journalChange.PriorStateJson);
                var outcome = await change.RevertAsync(snapshot, ct).ConfigureAwait(false);
                if (!outcome.Success)
                {
                    _logger.LogWarning("Reversión fallida de {Change}: {Message}", journalChange.ChangeId, outcome.Message);
                    allOk = false;
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Excepción al revertir {Change}.", journalChange.ChangeId);
                allOk = false;
            }
        }

        if (allOk)
        {
            await _journal.MarkRevertedAsync(entry.OperationId, ct).ConfigureAwait(false);
        }

        return allOk;
    }
}
