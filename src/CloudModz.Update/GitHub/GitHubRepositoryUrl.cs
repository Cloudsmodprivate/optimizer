namespace CloudModz.Update.GitHub;

/// <summary>
/// URL canónica de un repositorio de GitHub. Solo se acepta https, el host exacto github.com y la forma
/// https://github.com/{owner}/{repo}. Dos barras más (árbol, releases, tags…) se rechazan para que la
/// entrada del usuario no pueda apuntar a otra cosa que la raíz del repositorio.
/// </summary>
public sealed record GitHubRepositoryUrl(string Owner, string Repo)
{
    public const string Host = "github.com";
    public const int MaxSegmentLength = 100;

    public string Normalized => $"https://{Host}/{Owner}/{Repo}";

    public string ApiReleasesUrl => $"https://api.github.com/repos/{Owner}/{Repo}/releases";

    public string ApiRepositoryUrl => $"https://api.github.com/repos/{Owner}/{Repo}";

    public override string ToString() => Normalized;

    /// <summary>Quita espacios, "/" final, esquema ausente y la extensión .git antes de validar.</summary>
    public static string Normalize(string? text)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0) return string.Empty;
        if (!value.Contains("://", StringComparison.Ordinal)) value = "https://" + value;
        return value.TrimEnd('/');
    }

    public static bool TryParse(string? text, out GitHubRepositoryUrl repository)
    {
        repository = null!;
        var normalized = Normalize(text);
        if (normalized.Length == 0) return false;

        if (!Uri.TryCreate(normalized, UriKind.Absolute, out var uri)) return false;
        if (!string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)) return false;
        if (!string.Equals(uri.Host, Host, StringComparison.OrdinalIgnoreCase)) return false;
        if (uri.Port != 443) return false;
        if (!string.IsNullOrEmpty(uri.UserInfo)) return false;
        if (!string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.Fragment)) return false;

        var segments = uri.AbsolutePath.Trim('/').Split('/');
        if (segments.Length != 2) return false;

        var owner = segments[0];
        var repo = segments[1];
        if (repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) repo = repo[..^4];

        if (!IsValidSegment(owner) || !IsValidSegment(repo)) return false;

        repository = new GitHubRepositoryUrl(owner, repo);
        return true;
    }

    private static bool IsValidSegment(string value)
    {
        if (value.Length is 0 or > MaxSegmentLength) return false;
        if (value is "." or "..") return false;
        foreach (var c in value)
        {
            if (!char.IsAsciiLetterOrDigit(c) && c is not '.' and not '_' and not '-') return false;
        }

        return true;
    }
}
