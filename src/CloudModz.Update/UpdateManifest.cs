namespace CloudModz.Update;

/// <summary>Manifiesto publicado junto a la versión nueva del ejecutable.</summary>
public sealed record UpdateManifest
{
    public required string Version { get; init; }
    public required string DownloadUrl { get; init; }
    public required string Sha256 { get; init; }
    public long SizeBytes { get; init; }
    public DateTimeOffset? PublishedUtc { get; init; }
    public string Changelog { get; init; } = string.Empty;
    public string Notes { get; init; } = string.Empty;
    public bool SignatureRequired { get; init; }
}

public enum SignatureStatus
{
    NotSigned,
    Trusted,
    Untrusted,
    Error
}

public sealed record UpdateCheckResult(
    bool Ok,
    string Message,
    UpdateManifest? Manifest,
    Version? Current,
    Version? Available,
    bool IsNewer);

public sealed record UpdateDownloadResult(
    bool Ok,
    string Message,
    string? Path,
    SignatureStatus Signature,
    string? SignatureSubject);

public sealed record UpdateStageResult(
    bool Ok,
    string Message,
    string? BackupPath);
