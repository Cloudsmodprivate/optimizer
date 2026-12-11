namespace CloudModz.Core.Abstractions;

public sealed record RestoreReport(
    int Total,
    int Restored,
    int Failed,
    IReadOnlyList<string> Errors,
    bool Success);

public sealed record RestorePointResult(
    bool Created,
    string Message,
    bool SystemProtectionEnabled);

public interface ISystemRestorer
{
    Task<RestoreReport> UndoAllAsync(IProgress<TweakProgress>? progress, CancellationToken ct);
    Task<RestoreReport> UndoTweakAsync(string tweakId, CancellationToken ct);
}
