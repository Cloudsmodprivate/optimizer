namespace CloudModz.Update.GitHub;

/// <summary>
/// Acceso a releases de GitHub. La implementación real habla primero con la API pública y, si el
/// repositorio es privado o no se puede leer, con el proxy del servidor. El token de GitHub nunca
/// viaja en el cliente: solo lo conoce el servidor.
/// </summary>
public interface IGitHubReleaseClient
{
    /// <summary>Comprueba si el repositorio existe y es legible. Nunca lanza por un error de red.</summary>
    Task<RepositoryProbe> GetRepositoryAsync(GitHubRepositoryUrl repository, CancellationToken cancellationToken);

    /// <summary>Devuelve las releases publicadas (sin borradores). Si la lista viene vacía, el repositorio existe.</summary>
    Task<IReadOnlyList<GitHubRelease>> GetReleasesAsync(GitHubRepositoryUrl repository, CancellationToken cancellationToken);
}

/// <summary>Deserialización común del JSON de GitHub y del proxy del servidor.</summary>
public static class GitHubReleaseMapper
{
    public static IReadOnlyList<GitHubRelease> FromDtos(IEnumerable<GitHubReleaseDto>? dtos)
    {
        var result = new List<GitHubRelease>();
        if (dtos is null) return result;

        foreach (var dto in dtos)
        {
            if (dto is null || dto.Draft == true) continue;

            var rawVersion = dto.Version is { Length: > 0 } version ? version : dto.TagName ?? dto.Name;
            if (!Versioning.SemVer.TryParse(rawVersion, out var semver)) continue;

            var assets = new List<GitHubReleaseAsset>();
            foreach (var asset in dto.Assets ?? [])
            {
                if (string.IsNullOrWhiteSpace(asset?.Name)) continue;

                var url = asset.BrowserDownloadUrl ?? asset.Url;
                if (string.IsNullOrWhiteSpace(url)) continue;

                var digest = NormalizeSha256(asset.Sha256) ?? NormalizeSha256(StripDigestPrefix(asset.Digest));
                assets.Add(new GitHubReleaseAsset(asset.Name, url, asset.Size, digest));
            }

            if (!string.IsNullOrWhiteSpace(dto.DownloadUrl) && assets.Count == 0)
            {
                var name = Uri.TryCreate(dto.DownloadUrl, UriKind.Absolute, out var uri)
                    ? Path.GetFileName(uri.LocalPath)
                    : string.Empty;
                if (name.Length == 0) name = "CloudModzOptimizer.exe";
                assets.Add(new GitHubReleaseAsset(name, dto.DownloadUrl, dto.SizeBytes, NormalizeSha256(dto.Sha256)));
            }

            var notes = dto.Body ?? dto.Notes ?? string.Empty;
            var prerelease = dto.Prerelease == true || dto.IsPrerelease == true || semver.IsPreRelease;

            result.Add(new GitHubRelease(
                dto.TagName ?? semver.ToString(),
                semver,
                string.IsNullOrWhiteSpace(dto.Name) ? dto.TagName ?? semver.ToString() : dto.Name,
                notes,
                dto.PublishedAt ?? dto.PublishedUtc,
                dto.Draft == true,
                prerelease,
                assets));
        }

        return result;
    }

    /// <summary>Acepta "abcdef…" (64 hex) o "sha256:abcdef…". Devuelve el hash en mayúsculas o null.</summary>
    public static string? NormalizeSha256(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var hex = value.Trim();
        if (hex.Length != 64) return null;
        foreach (var c in hex)
        {
            if (!Uri.IsHexDigit(c)) return null;
        }

        return hex.ToUpperInvariant();
    }

    private static string? StripDigestPrefix(string? digest)
    {
        if (string.IsNullOrWhiteSpace(digest)) return null;
        const string prefix = "sha256:";
        return digest.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? digest[prefix.Length..] : null;
    }
}
