using System.IO.Compression;
using CloudModz.Update.GitHub;
using CloudModz.Update.Install;
using CloudModz.Update.Policy;
using CloudModz.Update.Versioning;

namespace CloudModz.Update.Services;

/// <summary>Estado global de la comprobación, listo para pintar en la interfaz.</summary>
public sealed record UpdateState(GitHubRelease? Latest, VersionRelation Relation, bool Required, string Headline, string Detail)
{
    public bool HasUpdate => Latest is not null && Relation == VersionRelation.Newer;

    public bool UpToDate => Latest is not null && !HasUpdate;
}

public enum CheckOutcome
{
    UpdateAvailable,
    UpToDate,
    RepositoryNotFound,
    RepositoryPrivate,
    RateLimited,
    Unreachable,
    BlockedByPolicy,
    NoAssets
}

public sealed record UpdateCheckResult(
    CheckOutcome Outcome,
    string Message,
    GitHubRelease? Release,
    VersionRelation Relation,
    bool UpdateRequired,
    bool Blocked,
    ReleaseSource Source)
{
    public bool HasUpdate => Release is not null && Relation == VersionRelation.Newer;
}

public sealed record PackageResult(bool Ok, string Message, string? ExecutablePath, string Directory);

/// <summary>Resumen de una descarga descartada que se puede reanudar.</summary>
public sealed record PendingDownload(string Version, string Path, long BytesReceived, long? TotalBytes);

/// <summary>
/// Orquesta una comprobación completa: valida la URL, consulta el repositorio (o usa el proxy del
/// servidor), descarga las notes de la release elegida, aplica política y compara por SemVer.
/// No depende de ningún contenedor: se puede probar con dobles de las interfaces.
/// </summary>
public sealed class UpdaterService
{
    private readonly IGitHubReleaseClient _releases;
    private readonly IUpdatePolicyProvider? _policy;
    private readonly Func<string> _currentVersion;
    private readonly HttpClient? _http;

    public UpdaterService(
        IGitHubReleaseClient releases,
        IUpdatePolicyProvider? policy = null,
        Func<string>? currentVersion = null,
        HttpClient? http = null)
    {
        ArgumentNullException.ThrowIfNull(releases);
        _releases = releases;
        _policy = policy;
        _currentVersion = currentVersion ?? (() => ApplicationInfo.Version);
        _http = http;
    }

    public SemVer CurrentVersion => SemVer.TryParse(_currentVersion(), out var version) ? version : new SemVer(1, 0, 0);

    public async Task<(RepositoryProbe Probe, IReadOnlyList<GitHubRelease> Releases)> ProbeAsync(
        GitHubRepositoryUrl repository,
        CancellationToken cancellationToken)
    {
        var probe = await _releases.GetRepositoryAsync(repository, cancellationToken).ConfigureAwait(false);
        if (!probe.IsAccessible) return (probe, []);

        var releases = await _releases.GetReleasesAsync(repository, cancellationToken).ConfigureAwait(false);
        return (probe, releases);
    }

    public async Task<UpdateCheckResult> CheckAsync(
        string repositoryUrl,
        UpdateChannel channel,
        IProgress<string>? status,
        CancellationToken cancellationToken)
    {
        var policy = _policy?.Current ?? UpdatePolicy.None;
        if (policy.IsBlocking)
        {
            // Con la versión bloqueada el servidor manda: no se consulta GitHub ni se ofrece nada.
            return new UpdateCheckResult(CheckOutcome.BlockedByPolicy,
                policy.Message ?? "El servidor bloquea esta versión. Actualiza para seguir usando la aplicación.", null,
                VersionRelation.Older, true, true, ReleaseSource.Server);
        }

        if (!GitHubRepositoryUrl.TryParse(repositoryUrl, out var repository))
        {
            return new UpdateCheckResult(CheckOutcome.RepositoryNotFound,
                "La URL no es válida. Debe ser https://github.com/usuario/repositorio.", null,
                VersionRelation.Older, false, false, ReleaseSource.None);
        }

        status?.Report("Consultando GitHub…");
        var (probe, releases) = await ProbeAsync(repository, cancellationToken).ConfigureAwait(false);

        switch (probe.Status)
        {
            case RepositoryStatus.NotFound:
                return new UpdateCheckResult(CheckOutcome.RepositoryNotFound,
                    "El repositorio no existe, es privado o su nombre cambió. Revisa la URL.", null,
                    VersionRelation.Older, false, false, ReleaseSource.None);
            case RepositoryStatus.Forbidden:
                return new UpdateCheckResult(CheckOutcome.RepositoryPrivate,
                    "El repositorio es privado y no se ha autorizado el acceso desde este cliente. " +
                    "El servidor de Cloud Modz debe atenderlo con su propia credencial.", null,
                    VersionRelation.Older, false, false, ReleaseSource.None);
            case RepositoryStatus.RateLimited:
                return new UpdateCheckResult(CheckOutcome.RateLimited,
                    "GitHub ha limitado temporalmente las peticiones. Vuelve a intentarlo en unos minutos.", null,
                    VersionRelation.Older, false, false, ReleaseSource.None);
            case RepositoryStatus.Unreachable:
                return new UpdateCheckResult(CheckOutcome.Unreachable,
                    "No se pudo contactar con GitHub ni con el servidor de Cloud Modz. " + probe.Message, null,
                    VersionRelation.Older, false, false, ReleaseSource.None);
        }

        status?.Report("Comparando versiones…");
        var selection = ReleaseSelector.Evaluate(releases, CurrentVersion, EffectiveChannel(channel, policy), policy.IsBlocking);
        var required = false;

        if (selection.Release is null)
        {
            return new UpdateCheckResult(CheckOutcome.UpToDate,
                releases.Count == 0
                    ? "El repositorio existe pero no publica ninguna release."
                    : "No hay ninguna versión compatible publicada en el canal seleccionado.",
                null, VersionRelation.Older, required, false, ReleaseSource.GitHub);
        }

        var release = selection.Release;
        var source = _releases is GitHubReleaseClient client ? client.LastSource : ReleaseSource.GitHub;
        if (source == ReleaseSource.None) source = ReleaseSource.GitHub;

        if (selection.HasUpdate)
        {
            return new UpdateCheckResult(CheckOutcome.UpdateAvailable,
                $"Versión {release.DisplayVersion} disponible (instalada {CurrentVersion}).", release,
                selection.Relation, required, false, source);
        }

        return new UpdateCheckResult(CheckOutcome.UpToDate,
            $"Ya tienes la última versión ({CurrentVersion}).", release, selection.Relation, required, false, source);
    }

    public static UpdateChannel EffectiveChannel(UpdateChannel requested, UpdatePolicy policy)
        => requested == UpdateChannel.Beta && !policy.BetaAllowed ? UpdateChannel.Stable : requested;

    /// <summary>
    /// Descarga el asset <c>*.sha256</c> de la release para compararlo con el .exe (o con el .zip).
    /// GitHub publica el digest del asset cuando está disponible.
    /// </summary>
    public async Task<string?> ResolveExpectedHashAsync(GitHubRelease release, GitHubReleaseAsset asset, CancellationToken cancellationToken)
    {
        if (ReleaseIntegrity.IsSha256(asset.DigestSha256)) return asset.DigestSha256!.ToUpperInvariant();

        if (asset.IsExecutable)
        {
            var fromNotes = ReleaseIntegrity.ExtractSha256(release.Notes);
            if (fromNotes is not null) return fromNotes;
        }

        var checksumAsset = release.FindChecksum();
        if (checksumAsset is null || _http is null) return null;

        try
        {
            var content = await _http.GetStringAsync(checksumAsset.DownloadUrl, cancellationToken).ConfigureAwait(false);
            return ReleaseIntegrity.ExtractSha256FromChecksumFile(content);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        {
            return null;
        }
    }

    /// <summary>
    /// Descomprime un asset .zip y devuelve la ruta del ejecutable principal que contiene.
    /// </summary>
    public static PackageResult ExtractPackage(string archivePath, string version)
    {
        var directory = Path.Combine(Path.GetDirectoryName(archivePath) ?? Path.GetTempPath(), "paquete-" + UpdateDownloader.SanitizeVersion(version) + "-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            ZipFile.ExtractToDirectory(archivePath, directory, overwriteFiles: true);
            var executable = Path.Combine(directory, "CloudModzOptimizer.exe");
            if (!File.Exists(executable))
            {
                executable = Directory.EnumerateFiles(directory, "*.exe", SearchOption.AllDirectories)
                    .FirstOrDefault(f => Path.GetFileName(f).Equals("CloudModzOptimizer.exe", StringComparison.OrdinalIgnoreCase)) ?? string.Empty;
            }

            return string.IsNullOrEmpty(executable)
                ? new PackageResult(false, "El paquete descargado no contiene CloudModzOptimizer.exe.", null, directory)
                : new PackageResult(true, "Paquete descomprimido.", executable, directory);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return new PackageResult(false, "No se pudo descomprimir el paquete: " + ex.Message, null, directory);
        }
    }

    /// <summary>Descargas parciales que se pueden reanudar (los <c>.part</c> que dejó un corte).</summary>
    public static PendingDownload? FindPendingDownload(string updatesRoot)
    {
        if (!Directory.Exists(updatesRoot)) return null;

        var newest = Directory.EnumerateFiles(updatesRoot, "*.part", SearchOption.AllDirectories)
            .Select(path => new FileInfo(path))
            .OrderByDescending(file => file.LastWriteTimeUtc)
            .FirstOrDefault();

        if (newest is null) return null;

        var version = newest.Directory?.Name ?? string.Empty;
        return new PendingDownload(version, newest.FullName[..^5], newest.Length, null);
    }
}
