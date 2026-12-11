namespace CloudModz.Core.Abstractions;

public enum OperationKind
{
    Apply,
    Revert,
    RestoreAll
}

public sealed record JournalChange(string ChangeId, string Title, string PriorStateJson, bool Applied);

public sealed record JournalEntry
{
    public required string OperationId { get; init; }
    public required string TweakId { get; init; }
    public required string TweakName { get; init; }
    public required DateTimeOffset Timestamp { get; init; }
    public required OperationKind Kind { get; init; }
    public required string Result { get; init; }
    public string? Error { get; init; }
    public required IReadOnlyList<JournalChange> Changes { get; init; }
    public bool Reverted { get; init; }

    public static string NewOperationId() => $"{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}"[..23];
}

/// <summary>
/// Registro durable de cada mutación. Es la fuente de verdad para "Deshacer todo".
/// </summary>
public interface IJournal
{
    Task<JournalEntry> RecordAsync(JournalEntry entry, CancellationToken ct);
    Task MarkRevertedAsync(string operationId, CancellationToken ct);
    Task<IReadOnlyList<JournalEntry>> GetAppliedEntriesAsync(CancellationToken ct);
    Task<IReadOnlyList<JournalEntry>> GetAllEntriesAsync(int limit, CancellationToken ct);
    Task<IReadOnlyList<JournalEntry>> GetTweakEntriesAsync(string tweakId, CancellationToken ct);
}
