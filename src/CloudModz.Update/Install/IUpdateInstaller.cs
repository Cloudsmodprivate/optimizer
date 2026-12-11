namespace CloudModz.Update.Install;

/// <summary>Progreso real de una descarga: bytes recibidos, total conocido (0 si no lo es) y bytes reutilizados tras un corte.</summary>
public sealed record DownloadProgress(long BytesReceived, long? TotalBytes, long ResumedBytes, int Attempt)
{
    public double Percent => TotalBytes is > 0
        ? Math.Clamp(BytesReceived * 100d / TotalBytes.Value, 0, 100)
        : 0;

    public bool HasTotal => TotalBytes is > 0;

    public string Describe() => HasTotal
        ? $"{ReleaseIntegrity.FormatBytes(BytesReceived)} de {ReleaseIntegrity.FormatBytes(TotalBytes!.Value)} · {Percent:0} %"
        : $"{ReleaseIntegrity.FormatBytes(BytesReceived)} descargados";
}

/// <summary>Verificación de integridad de un archivo descargado.</summary>
public enum VerificationStatus
{
    Verified,
    HashMismatch,
    SignatureUntrusted,
    VersionMismatch,
    NoHashPublished,
    Missing
}

public sealed record VerificationResult(
    VerificationStatus Status,
    string Message,
    string? ActualSha256 = null,
    bool SignatureTrusted = false,
    string? SignatureSubject = null,
    string? FileVersion = null)
{
    public bool Ok => Status == VerificationStatus.Verified;

    /// <summary>Un hash distinto es un ataque o una descarga corrompida: el archivo no se deja en disco.</summary>
    public bool ShouldDeleteFile => Status is VerificationStatus.HashMismatch or VerificationStatus.VersionMismatch;
}

public sealed record DownloadResult(
    bool Ok,
    bool Cancelled,
    string Message,
    string? Path,
    string? Sha256,
    VerificationResult? Verification);

/// <summary>
/// Descarga de la release: escritura en <c>.part</c>, reanudación con <c>Range</c> si se corta,
/// SHA-256 calculado al vuelo y verificación final antes de dejarla lista para instalar.
/// </summary>
public interface IUpdateDownloader
{
    string UpdatesRoot { get; }

    Task CopyFromStreamAsync(string sourceUrl, long? sizeBytes, string destination, IProgress<DownloadProgress>? progress, CancellationToken cancellationToken);

    Task<DownloadResult> DownloadAsync(
        string sourceUrl,
        string version,
        long? sizeBytes,
        string expectedSha256,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken);
}

/// <summary>Un archivo de release verificado y listo para que el updater lo aplique.</summary>
public sealed record PreparedUpdate(string Version, string NewExecutablePath, string Sha256, VerificationResult Verification);

public enum InstallStatus
{
    Applied,
    Unavailable,
    Failed,
    RolledBack
}

public sealed record InstallResult(InstallStatus Status, string Message, string? BackupPath, string? Detail)
{
    public bool Ok => Status == InstallStatus.Applied;
}

/// <summary>Reemplazo del ejecutable a través de CloudModzUpdater.exe, con copia de seguridad previa.</summary>
public interface IUpdateInstaller
{
    string ExecutablePath { get; }

    /// <summary>Ruta de CloudModzUpdater.exe junto al ejecutable, si existe.</summary>
    string? UpdaterPath { get; }

    /// <summary>Vuelve a leer la ruta del ejecutable propio tras haberse movido a la copia de seguridad.</summary>
    void RefreshExecutablePath();

    Task<PreparedUpdate> PrepareAsync(
        string sourceUrl,
        string version,
        long? sizeBytes,
        string expectedSha256,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken);

    /// <summary>Reinstala una copia de seguridad ya existente, verificando su hash antes de tocar nada.</summary>
    Task<PreparedUpdate> PrepareFromBackupAsync(string backupVersion, CancellationToken cancellationToken);

    Task<InstallResult> InstallAsync(PreparedUpdate prepared, CancellationToken cancellationToken);

    Task<InstallResult> ApplyBackupAsync(string backupVersion, CancellationToken cancellationToken);

    string? FindLatestBackupVersion();
}
