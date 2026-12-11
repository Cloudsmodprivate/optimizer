using System.Text.Json;
using CloudModz.Core.Abstractions;

namespace CloudModz.Infrastructure.Journal;

/// <summary>
/// Diario durable en disco: un archivo JSON por operación más un índice append-only.
/// Es la única fuente de verdad para "Deshacer todo"; no depende de puntos de restauración.
/// </summary>
public sealed class FileJournal : IJournal
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    private readonly string _root;
    private readonly string _indexPath;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public FileJournal(string? root = null)
    {
        _root = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudModz", "Optimizer", "Journal");
        _indexPath = Path.Combine(_root, "history.jsonl");
        Directory.CreateDirectory(_root);
    }

    public string Root => _root;

    public async Task<JournalEntry> RecordAsync(JournalEntry entry, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var file = Path.Combine(_root, $"{entry.OperationId}.json");
            var json = JsonSerializer.Serialize(entry, Options);
            await File.WriteAllTextAsync(file, json, ct).ConfigureAwait(false);
            await File.AppendAllTextAsync(_indexPath, JsonSerializer.Serialize(entry) + Environment.NewLine, ct).ConfigureAwait(false);
            return entry;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task MarkRevertedAsync(string operationId, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var file = Path.Combine(_root, $"{operationId}.json");
            if (!File.Exists(file)) return;

            var entry = JsonSerializer.Deserialize<JournalEntry>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
            if (entry is null) return;

            await File.WriteAllTextAsync(file, JsonSerializer.Serialize(entry with { Reverted = true }, Options), ct).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<IReadOnlyList<JournalEntry>> GetAppliedEntriesAsync(CancellationToken ct)
    {
        var all = await GetAllEntriesAsync(int.MaxValue, ct).ConfigureAwait(false);
        return all
            .Where(e => e.Kind == OperationKind.Apply && !e.Reverted && string.Equals(e.Result, "Aplicado", StringComparison.Ordinal))
            .OrderByDescending(e => e.Timestamp)
            .ToList();
    }

    public async Task<IReadOnlyList<JournalEntry>> GetTweakEntriesAsync(string tweakId, CancellationToken ct)
    {
        var all = await GetAllEntriesAsync(int.MaxValue, ct).ConfigureAwait(false);
        return all.Where(e => e.TweakId == tweakId).OrderByDescending(e => e.Timestamp).ToList();
    }

    public async Task<IReadOnlyList<JournalEntry>> GetAllEntriesAsync(int limit, CancellationToken ct)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!File.Exists(_indexPath)) return [];

            var entries = new List<JournalEntry>();
            var operationIds = new HashSet<string>(StringComparer.Ordinal);

            // El índice puede contener varias líneas por operación; se conserva el estado más reciente.
            foreach (var line in await File.ReadAllLinesAsync(_indexPath, ct).ConfigureAwait(false))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                JournalEntry? parsed = null;
                try { parsed = JsonSerializer.Deserialize<JournalEntry>(line); }
                catch { continue; }
                if (parsed is null) continue;
                if (!operationIds.Add(parsed.OperationId))
                {
                    entries.RemoveAll(e => e.OperationId == parsed.OperationId);
                }
                entries.Add(parsed);
            }

            // Refresca el estado de reversión desde los archivos individuales.
            var refreshed = new List<JournalEntry>(entries.Count);
            foreach (var entry in entries)
            {
                var file = Path.Combine(_root, $"{entry.OperationId}.json");
                if (File.Exists(file))
                {
                    try
                    {
                        var fromDisk = JsonSerializer.Deserialize<JournalEntry>(await File.ReadAllTextAsync(file, ct).ConfigureAwait(false));
                        if (fromDisk is not null) { refreshed.Add(fromDisk); continue; }
                    }
                    catch { /* archivo corrupto: se usa el índice */ }
                }
                refreshed.Add(entry);
            }

            return refreshed
                .OrderByDescending(e => e.Timestamp)
                .Take(limit)
                .ToList();
        }
        finally
        {
            _gate.Release();
        }
    }
}
