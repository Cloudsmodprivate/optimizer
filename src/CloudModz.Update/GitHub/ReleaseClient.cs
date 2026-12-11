using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CloudModz.Update.Versioning;

namespace CloudModz.Update.GitHub;

/// <summary>
/// Cliente real contra la API pública de GitHub y contra el proxy del servidor. GitHub exige
/// User-Agent y el Accept de su API; cuando el repositorio es privado o la API no responde, se
/// pregunta a <c>{baseUrl}/api/v1/github/releases?url=…&amp;currentVersion=…</c>, que sí tiene token.
/// El cliente nunca envía ni guarda credenciales de GitHub.
/// </summary>
public sealed class GitHubReleaseClient : IGitHubReleaseClient
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true
    };

    private readonly HttpClient _http;
    private readonly Uri? _serverBase;
    private readonly Uri _apiBase;
    private readonly Func<SemVer> _currentVersion;
    private readonly ReleaseSource _source;

    public GitHubReleaseClient(
        HttpClient http,
        string? serverBaseUrl = null,
        Func<SemVer>? currentVersion = null,
        ReleaseSource source = ReleaseSource.GitHub,
        string? apiBaseUrl = null)
    {
        ArgumentNullException.ThrowIfNull(http);
        _http = http;
        _serverBase = Uri.TryCreate((serverBaseUrl ?? string.Empty).Trim(), UriKind.Absolute, out var server) ? server : null;
        _currentVersion = currentVersion ?? (() => new SemVer(1, 0, 0));
        _source = source;
        _apiBase = Uri.TryCreate(apiBaseUrl ?? "https://api.github.com", UriKind.Absolute, out var api)
            ? api
            : new Uri("https://api.github.com");
    }

    /// <summary>Último origen que respondió: GitHub directo, proxy del servidor o ninguno.</summary>
    public ReleaseSource LastSource { get; private set; }

    public string? LastSourceDetail { get; private set; }

    public async Task<RepositoryProbe> GetRepositoryAsync(GitHubRepositoryUrl repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);

        if (_source == ReleaseSource.Server)
        {
            var proxied = await TryServerAsync(repository, cancellationToken).ConfigureAwait(false);
            if (proxied is not null)
                return new RepositoryProbe(RepositoryStatus.Ok, repository.Normalized, null, false, "Repositorio servido por el servidor de Cloud Modz.");

            return new RepositoryProbe(RepositoryStatus.Unreachable, null, null, false, "El servidor de Cloud Modz no respondió.");
        }

        using var request = BuildRequest(new Uri(_apiBase, $"repos/{repository.Owner}/{repository.Repo}"));
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            switch (response.StatusCode)
            {
                case HttpStatusCode.OK:
                {
                    var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                    using var document = JsonDocument.Parse(json);
                    var root = document.RootElement;

                    // Si la respuesta no es un objeto de repositorio (un array, por ejemplo), GitHub está
                    // devolviendo otra cosa: se sigue adelante con los datos que ya se conocen de la URL.
                    if (root.ValueKind != JsonValueKind.Object)
                        return new RepositoryProbe(RepositoryStatus.Ok, repository.Normalized, null, false, "Conectado a GitHub.");

                    var fullName = root.TryGetProperty("full_name", out var full) ? full.GetString() : repository.Normalized;
                    var description = root.TryGetProperty("description", out var desc) && desc.ValueKind == JsonValueKind.String
                        ? desc.GetString()
                        : null;
                    var isPrivate = root.TryGetProperty("private", out var priv) && priv.ValueKind == JsonValueKind.True;
                    LastSource = ReleaseSource.GitHub;
                    LastSourceDetail = "Conectado a GitHub.";
                    return new RepositoryProbe(RepositoryStatus.Ok, fullName, description, isPrivate, "Conectado a GitHub.");
                }
                case HttpStatusCode.NotFound:
                    LastSource = ReleaseSource.None;
                    return new RepositoryProbe(RepositoryStatus.NotFound, repository.Normalized, null, false,
                        "El repositorio no existe o es privado.");
                case HttpStatusCode.Forbidden:
                    LastSource = ReleaseSource.None;
                    return new RepositoryProbe(RepositoryStatus.Forbidden, repository.Normalized, null, true,
                        "GitHub ha rechazado el acceso. Si el repositorio es privado, el servidor de Cloud Modz debe atenderlo.");
                case HttpStatusCode.TooManyRequests:
                    LastSource = ReleaseSource.None;
                    return new RepositoryProbe(RepositoryStatus.RateLimited, repository.Normalized, null, false,
                        "GitHub ha limitado temporalmente las peticiones. Espera unos minutos.");
                default:
                    LastSource = ReleaseSource.None;
                    return new RepositoryProbe(RepositoryStatus.Unreachable, null, null, false,
                        $"GitHub respondió con el código {(int)response.StatusCode}.");
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            LastSource = ReleaseSource.None;
            return new RepositoryProbe(RepositoryStatus.Unreachable, null, null, false,
                "No se pudo contactar con GitHub: " + ex.Message);
        }
    }

    public async Task<IReadOnlyList<GitHubRelease>> GetReleasesAsync(GitHubRepositoryUrl repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);

        if (_source == ReleaseSource.Server)
        {
            return await TryServerAsync(repository, cancellationToken).ConfigureAwait(false) ?? [];
        }

        using var request = BuildRequest(new Uri(_apiBase, $"repos/{repository.Owner}/{repository.Repo}/releases?per_page=30"));
        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.OK)
            {
                var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
                var releases = GitHubReleaseMapper.FromDtos(ReadReleases(json));
                LastSource = ReleaseSource.GitHub;
                LastSourceDetail = "Releases leídas directamente de GitHub.";
                return releases;
            }

            LastSourceDetail = response.StatusCode == HttpStatusCode.TooManyRequests
                ? "GitHub ha limitado temporalmente las peticiones."
                : $"GitHub respondió con el código {(int)response.StatusCode}.";
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            LastSourceDetail = "No se pudo leer GitHub: " + ex.Message;
        }

        // Camino de respaldo para repositorios privados: el token vive en el servidor, nunca aquí.
        var proxied = await TryServerAsync(repository, cancellationToken).ConfigureAwait(false);
        if (proxied is not null) return proxied;

        LastSource = ReleaseSource.None;
        LastSourceDetail ??= "No se pudo obtener la lista de releases.";
        return [];
    }

    private async Task<IReadOnlyList<GitHubRelease>?> TryServerAsync(GitHubRepositoryUrl repository, CancellationToken cancellationToken)
    {
        if (_serverBase is null) return null;

        var current = _currentVersion().ToString();
        var relative = $"api/v1/github/releases?url={Uri.EscapeDataString(repository.Normalized)}&currentVersion={Uri.EscapeDataString(current)}";
        var relativeBase = _serverBase.AbsolutePath.EndsWith("/", StringComparison.Ordinal) ? _serverBase : new Uri(_serverBase.AbsoluteUri + "/");
        var url = new Uri(relativeBase, relative);

        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CloudModzOptimizer", ApplicationInfo.SemanticVersion.ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));

        try
        {
            using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                LastSourceDetail = $"El servidor de Cloud Modz respondió con el código {(int)response.StatusCode}.";
                return null;
            }

            var json = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            var dtos = ReadReleases(json);

            LastSource = ReleaseSource.Server;
            LastSourceDetail = "Releases servidas por el servidor de Cloud Modz.";
            return GitHubReleaseMapper.FromDtos(dtos);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException)
        {
            LastSourceDetail = "El servidor de Cloud Modz no respondió: " + ex.Message;
            return null;
        }
    }

    /// <summary>
    /// Lee la lista de releases tolerando las dos formas publicadas: un array como el de GitHub o un
    /// sobre <c>{ "releases": [...] }</c> / <c>{ "items": [...] }</c> del proxy del servidor.
    /// </summary>
    private static List<GitHubReleaseDto>? ReadReleases(string json)
    {
        using var document = JsonDocument.Parse(json);
        var root = document.RootElement;

        if (root.ValueKind == JsonValueKind.Array)
        {
            // La raíz ya es el array de releases: cada elemento se convierte por separado para que
            // un objeto inesperado en un elemento no invalide toda la lista.
            var list = new List<GitHubReleaseDto>(root.GetArrayLength());
            foreach (var element in root.EnumerateArray())
            {
                if (element.ValueKind != JsonValueKind.Object) continue;
                var dto = element.Deserialize<GitHubReleaseDto>(JsonOptions);
                if (dto is not null) list.Add(dto);
            }

            return list;
        }

        if (root.ValueKind != JsonValueKind.Object) return null;

        var envelope = root.Deserialize<ServerReleaseEnvelopeDto>(JsonOptions);
        if (envelope?.Releases is { Count: > 0 } releases) return releases;
        if (envelope?.Items is { Count: > 0 } items) return items;

        return root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Array
            ? data.Deserialize<List<GitHubReleaseDto>>(JsonOptions)
            : null;
    }

    private static HttpRequestMessage BuildRequest(Uri url)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, url);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("CloudModzOptimizer", ApplicationInfo.SemanticVersion.ToString()));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.Add("X-GitHub-Api-Version", "2022-11-28");
        return request;
    }
}
