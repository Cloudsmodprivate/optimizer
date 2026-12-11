using CloudModz.Core.Models;

namespace CloudModz.Core.Abstractions;

public sealed record TweakStatus(
    TweakDefinition Definition,
    ApplyState State,
    IReadOnlyList<RequirementVerdict> Compatibility)
{
    public bool IsCompatible => Compatibility.All(v => v.Satisfied);
    public string? BlockReason => IsCompatible
        ? null
        : string.Join("; ", Compatibility.Where(v => !v.Satisfied).Select(v => v.Detail));
}

public sealed record PlannedChange(string ChangeId, string Title, string CurrentState, string TargetState, bool Reversible);

public sealed record PreflightReport(
    TweakDefinition Definition,
    bool CanApply,
    IReadOnlyList<PlannedChange> Changes,
    IReadOnlyList<RequirementVerdict> Verdicts,
    string? BlockReason,
    bool RequiresElevation);

public sealed record ApplyReport(
    string TweakId,
    bool Success,
    string OperationId,
    IReadOnlyList<ChangeOutcome> Outcomes,
    string Summary,
    bool RestartRequired);

public sealed record TweakProgress(int Index, int Total, string TweakName, string Phase);

public interface ITweakEngine
{
    IReadOnlyList<TweakDefinition> Catalog { get; }

    Task<TweakStatus> GetStatusAsync(string tweakId, CancellationToken ct);
    Task<IReadOnlyList<TweakStatus>> GetAllStatusesAsync(CancellationToken ct);
    Task<PreflightReport> PreflightAsync(string tweakId, CancellationToken ct);
    Task<ApplyReport> ApplyAsync(string tweakId, CancellationToken ct);
    Task<ApplyReport> RevertAsync(string tweakId, CancellationToken ct);

    /// <summary>Aplica en orden de riesgo creciente. Nunca lanza por un fallo individual.</summary>
    Task<ProfileReport> ApplyProfileAsync(TweakProfile profile, IProgress<TweakProgress>? progress, CancellationToken ct);
}

public sealed record ProfileReport(
    TweakProfile Profile,
    IReadOnlyList<ApplyReport> Results,
    int Applied,
    int Failed,
    int Skipped,
    bool RestartRequired);
