using CloudModz.Update.GitHub;

namespace CloudModz.Update.Versioning;

public enum VersionRelation
{
    Newer,
    Same,
    Older
}

public sealed record ReleaseSelection(GitHubRelease? Release, VersionRelation Relation)
{
    public bool HasUpdate => Release is not null && Relation == VersionRelation.Newer;

    public string Describe()
    {
        if (Release is null) return "El repositorio no publica ninguna versión compatible.";

        return Relation switch
        {
            VersionRelation.Newer => $"Hay una versión nueva: {Release.DisplayVersion}.",
            VersionRelation.Same => $"Ya tienes la última versión publicada ({Release.DisplayVersion}).",
            _ => $"La versión instalada está por delante de la última publicada ({Release.DisplayVersion})."
        };
    }
}

/// <summary>
/// Selección por SemVer, nunca por fecha ni por posición en la lista. Los borradores se descartan
/// siempre y las pre-release solo cuando el usuario pide el canal beta.
/// </summary>
public static class ReleaseSelector
{
    public static IEnumerable<GitHubRelease> Candidates(IEnumerable<GitHubRelease> releases, UpdateChannel channel)
        => releases.Where(r => !r.IsDraft && (channel == UpdateChannel.Beta || !r.IsPreRelease));

    public static GitHubRelease? SelectLatest(IEnumerable<GitHubRelease> releases, UpdateChannel channel)
    {
        GitHubRelease? best = null;
        foreach (var release in Candidates(releases, channel))
        {
            if (best is null || release.Version.CompareTo(best.Version) > 0) best = release;
        }

        return best;
    }

    public static ReleaseSelection Evaluate(
        IEnumerable<GitHubRelease> releases,
        SemVer current,
        UpdateChannel channel,
        bool updateRequired = false)
    {
        var latest = SelectLatest(releases, channel);
        if (latest is null) return new ReleaseSelection(null, VersionRelation.Older);

        var core = latest.Version.CompareCore(current);
        if (core > 0) return new ReleaseSelection(latest, VersionRelation.Newer);
        if (core < 0) return new ReleaseSelection(latest, VersionRelation.Older);

        // Mismo mayor.menor.parche: las notas de una pre-release no se ofrecen sobre la versión estable
        // salvo que el servidor obligue a actualizar; entonces la candidata más alta es la referencia.
        if (latest.IsPreRelease && !current.IsPreRelease && !updateRequired)
            return new ReleaseSelection(latest, VersionRelation.Same);

        return new ReleaseSelection(latest, latest.Version.CompareTo(current) > 0 ? VersionRelation.Newer : VersionRelation.Same);
    }
}
