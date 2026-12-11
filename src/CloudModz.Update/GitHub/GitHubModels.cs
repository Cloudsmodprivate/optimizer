using System.Text.Json.Serialization;
using CloudModz.Update.Versioning;

namespace CloudModz.Update.GitHub;

/// <summary>Resultado de consultar el repositorio. Distingue "no existe", "privado" y "sin conexión".</summary>
public enum RepositoryStatus
{
    Ok,
    NotFound,
    Forbidden,
    RateLimited,
    Unreachable
}

public sealed record RepositoryProbe(RepositoryStatus Status, string? FullName, string? Description, bool IsPrivate, string Message)
{
    public bool IsAccessible => Status == RepositoryStatus.Ok;
}

/// <summary>Asset de una release. El tamaño y el digest son opcionales porque GitHub no siempre los envía.</summary>
public sealed record GitHubReleaseAsset(string Name, string DownloadUrl, long? SizeBytes, string? DigestSha256)
{
    public bool IsExecutable => Name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    public bool IsChecksumFile => Name.EndsWith(".sha256", StringComparison.OrdinalIgnoreCase);
}

/// <summary>Release ya normalizada: versión SemVer, notas y assets listos para usar.</summary>
public sealed record GitHubRelease(
    string TagName,
    SemVer Version,
    string Name,
    string Notes,
    DateTimeOffset? PublishedUtc,
    bool IsDraft,
    bool IsPreRelease,
    IReadOnlyList<GitHubReleaseAsset> Assets)
{
    public string DisplayVersion => Version.ToString();

    public GitHubReleaseAsset? FindExecutable() =>
        Assets.FirstOrDefault(a => a.IsExecutable)
        ?? Assets.FirstOrDefault(a => a.Name.Contains("CloudModz", StringComparison.OrdinalIgnoreCase)
                                      && !a.IsChecksumFile
                                      && a.Name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase));

    public GitHubReleaseAsset? FindChecksum() => Assets.FirstOrDefault(a => a.IsChecksumFile);
}

/// <summary>Canal de versiones que el usuario acepta ver.</summary>
public enum UpdateChannel
{
    Stable,
    Beta
}

/// <summary>Origen del catálogo de releases. Se muestra en la interfaz para saber si se usó el proxy.</summary>
public enum ReleaseSource
{
    None,
    GitHub,
    Server
}

/// <summary>
/// DTO tolerante del JSON de la API de GitHub y del proxy
/// (<c>GET {baseUrl}/api/v1/github/releases</c>). Los nombres desconocidos se conservan en
/// <see cref="Extra"/> y los campos que falten quedan nulos en lugar de romper la deserialización.
/// </summary>
public sealed class GitHubReleaseDto
{
    [JsonPropertyName("tag_name")]
    public string? TagName { get; set; }

    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("draft")]
    public bool? Draft { get; set; }

    [JsonPropertyName("prerelease")]
    public bool? Prerelease { get; set; }

    [JsonPropertyName("published_at")]
    public DateTimeOffset? PublishedAt { get; set; }

    [JsonPropertyName("assets")]
    public List<GitHubAssetDto>? Assets { get; set; }

    [JsonPropertyName("version")]
    public string? Version { get; set; }

    [JsonPropertyName("notes")]
    public string? Notes { get; set; }

    [JsonPropertyName("isPrerelease")]
    public bool? IsPrerelease { get; set; }

    [JsonPropertyName("publishedUtc")]
    public DateTimeOffset? PublishedUtc { get; set; }

    [JsonPropertyName("downloadUrl")]
    public string? DownloadUrl { get; set; }

    [JsonPropertyName("sizeBytes")]
    public long? SizeBytes { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

public sealed class GitHubAssetDto
{
    [JsonPropertyName("name")]
    public string? Name { get; set; }

    [JsonPropertyName("browser_download_url")]
    public string? BrowserDownloadUrl { get; set; }

    [JsonPropertyName("size")]
    public long? Size { get; set; }

    [JsonPropertyName("digest")]
    public string? Digest { get; set; }

    [JsonPropertyName("url")]
    public string? Url { get; set; }

    [JsonPropertyName("sha256")]
    public string? Sha256 { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Cuerpo del proxy del servidor. Acepta tanto una lista como un objeto con la lista dentro.</summary>
public sealed class ServerReleaseEnvelopeDto
{
    [JsonPropertyName("releases")]
    public List<GitHubReleaseDto>? Releases { get; set; }

    [JsonPropertyName("items")]
    public List<GitHubReleaseDto>? Items { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}
