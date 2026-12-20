using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

public sealed record GitHubRepoInfo(
    string Owner,
    string Repo,
    string FullName,
    bool Private,
    string? DefaultBranch,
    string? Description,
    bool Verified,
    bool RepositoryWhitelisted);

public sealed record GitHubAsset(string Name, long Size, string? DownloadUrl, string? ContentType, string? ApiUrl = null);

public sealed record GitHubReleaseInfo(
    string? Version,
    string? Name,
    string? PublishedUtc,
    string? Body,
    string? Url,
    IReadOnlyList<GitHubAsset> Assets,
    bool IsPrerelease);

public sealed record GitHubReleasesResult(
    string FullName,
    GitHubReleaseInfo? Latest,
    bool IsNewer,
    bool RepositoryVerified,
    bool RepositoryWhitelisted);

/// <summary>
/// Integración con la API de GitHub. Solo se consultan repositorios <c>github.com/owner/repo</c>; el token
/// del servidor (<c>CLOUDMODZ_GITHUB_TOKEN</c>) nunca sale al cliente y solo se usa como Bearer hacia la API.
/// </summary>
public sealed class GitHubService
{
    private const string OfficialOwner = "Cloudsmodprivate";
    private const string OfficialRepo = "optimizer";

    private readonly UpdateRepository _updates;
    private readonly AuditRepository _audit;
    private readonly ServerOptions _options;
    private readonly HttpClient _client;

    public GitHubService(UpdateRepository updates, AuditRepository audit, ServerOptions options)
    {
        _updates = updates;
        _audit = audit;
        _options = options;
        _client = options.GitHubClient ?? new HttpClient();
    }

    /// <summary>
    /// Normaliza una URL de GitHub a <c>{owner}/{repo}</c>. Solo acepta <c>https://github.com/owner/repo</c>
    /// (también sin esquema, con <c>www.</c>, <c>git@github.com:</c> o sufijo <c>.git</c>); rechaza rutas
    /// adicionales salvo <c>/tree, /releases, /blob…</c> que se recortan a la raíz del repositorio.
    /// </summary>
    public static bool TryNormalize(string? url, out string owner, out string repo, out string error)
    {
        owner = string.Empty;
        repo = string.Empty;
        error = string.Empty;

        if (string.IsNullOrWhiteSpace(url))
        {
            error = "Indica la URL del repositorio de GitHub.";
            return false;
        }

        var value = url.Trim();
        if (!value.Contains("://", StringComparison.Ordinal) && !value.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
            value = "https://" + value;

        if (value.StartsWith("git@", StringComparison.OrdinalIgnoreCase))
        {
            if (!value.StartsWith("git@github.com:", StringComparison.OrdinalIgnoreCase))
            {
                error = "Solo se admiten repositorios de github.com.";
                return false;
            }

            value = "https://github.com/" + value["git@github.com:".Length..];
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http"))
        {
            error = "La URL no es válida.";
            return false;
        }

        var host = uri.Host.ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal)) host = host[4..];
        if (host != "github.com")
        {
            error = "Solo se admiten repositorios de github.com.";
            return false;
        }

        if (uri.Scheme != "https")
        {
            error = "La URL debe usar https.";
            return false;
        }

        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length < 2)
        {
            error = "La URL debe tener el formato https://github.com/propietario/repositorio.";
            return false;
        }

        var rawOwner = segments[0];
        var rawRepo = segments[1];
        if (rawRepo.EndsWith(".git", StringComparison.OrdinalIgnoreCase)) rawRepo = rawRepo[..^4];

        if (!IsValidSegment(rawOwner) || !IsValidSegment(rawRepo))
        {
            error = "El propietario o el repositorio no son nombres válidos de GitHub.";
            return false;
        }

        owner = rawOwner;
        repo = rawRepo;
        return true;

        static bool IsValidSegment(string segment) =>
            segment.Length is > 0 and <= 100 && segment.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.');
    }

    /// <summary>El repositorio oficial está siempre en whitelist y no se puede quitar.</summary>
    public static bool IsOfficial(string owner, string repo) =>
        owner.Equals(OfficialOwner, StringComparison.OrdinalIgnoreCase) && repo.Equals(OfficialRepo, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Repositorio oficial como URL canónica: el valor por defecto del gateway cuando el cliente no indica uno.
    /// </summary>
    public static string OfficialRepositoryUrl => "https://github.com/" + ServerOptions.OfficialRepository;

    public async Task<bool> IsWhitelistedAsync(string owner, string repo, bool isPublic, CancellationToken ct)
    {
        if (IsOfficial(owner, repo)) return true;

        var full = $"{owner}/{repo}".ToLowerInvariant();
        if (_options.GitHubRepositoryWhitelist.Contains(full, StringComparer.OrdinalIgnoreCase)) return true;

        var entries = await _updates.ListWhitelistAsync(ct).ConfigureAwait(false);
        if (entries.Any(entry => entry.Repository.Equals(full, StringComparison.OrdinalIgnoreCase))) return true;

        // Un repositorio público también se admite (es información pública); el que no es público requiere
        // whitelist explícita para que el owner controle qué proyectos privados consulta el servidor.
        return isPublic;
    }

    /// <summary>
    /// Comprobación previa de la whitelist para el gateway del cliente: solo el oficial y los repositorios
    /// listados en la configuración, sin consultar GitHub. Evita gastar peticiones con terceros.
    /// </summary>
    public bool IsConfiguredRepository(string owner, string repo)
    {
        if (IsOfficial(owner, repo)) return true;
        var full = $"{owner}/{repo}".ToLowerInvariant();
        return _options.GitHubRepositoryWhitelist.Contains(full, StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Consulta <c>GET /repos/{owner}/{repo}</c> con el token del servidor si está configurado.</summary>
    public async Task<ServiceResult<GitHubRepoInfo>> GetRepositoryAsync(string? url, CancellationToken ct)
    {
        if (!TryNormalize(url, out var owner, out var repo, out var error))
            return ServiceResult<GitHubRepoInfo>.BadRequest("INVALID_GITHUB_URL", error);

        var response = await SendAsync($"repos/{owner}/{repo}", ct).ConfigureAwait(false);
        if (!response.Ok)
            return ServiceResult<GitHubRepoInfo>.Fail(response.Status, response.Code, response.Detail);

        using var document = JsonDocument.Parse(response.Body);
        var root = document.RootElement;
        var privateRepo = root.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True;
        var fullName = root.TryGetProperty("full_name", out var f) && f.ValueKind == JsonValueKind.String ? f.GetString()! : $"{owner}/{repo}";
        var whitelisted = await IsWhitelistedAsync(owner, repo, !privateRepo, ct).ConfigureAwait(false);

        return ServiceResult<GitHubRepoInfo>.Success(new GitHubRepoInfo(
            root.TryGetProperty("owner", out var o) && o.TryGetProperty("login", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString()! : owner,
            root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString()! : repo,
            fullName,
            privateRepo,
            root.TryGetProperty("default_branch", out var b) && b.ValueKind == JsonValueKind.String ? b.GetString() : _options.GitHubDefaultBranch,
            root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null,
            !privateRepo,
            whitelisted));
    }

    /// <summary>
    /// Consulta <c>GET /repos/{owner}/{repo}/releases?per_page=30</c>, descarta borradores y pre-releases y
    /// elige la última por SemVer real (no por fecha ni por commit).
    /// </summary>
    public async Task<ServiceResult<GitHubReleasesResult>> GetReleasesAsync(string? url, string? currentVersion, CancellationToken ct)
    {
        if (!TryNormalize(url, out var owner, out var repo, out var error))
            return ServiceResult<GitHubReleasesResult>.BadRequest("INVALID_GITHUB_URL", error);

        var repoResponse = await SendAsync($"repos/{owner}/{repo}", ct).ConfigureAwait(false);
        if (!repoResponse.Ok)
            return ServiceResult<GitHubReleasesResult>.Fail(repoResponse.Status, repoResponse.Code, repoResponse.Detail);

        bool privateRepo;
        string fullName;
        using (var repoDocument = JsonDocument.Parse(repoResponse.Body))
        {
            privateRepo = repoDocument.RootElement.TryGetProperty("private", out var p) && p.ValueKind == JsonValueKind.True;
            fullName = repoDocument.RootElement.TryGetProperty("full_name", out var f) && f.ValueKind == JsonValueKind.String
                ? f.GetString()!
                : $"{owner}/{repo}";
        }

        var whitelisted = await IsWhitelistedAsync(owner, repo, !privateRepo, ct).ConfigureAwait(false);

        var releasesResponse = await SendAsync($"repos/{owner}/{repo}/releases?per_page=30", ct).ConfigureAwait(false);
        if (!releasesResponse.Ok)
            return ServiceResult<GitHubReleasesResult>.Fail(releasesResponse.Status, releasesResponse.Code, releasesResponse.Detail);

        var latest = SelectLatest(JsonDocument.Parse(releasesResponse.Body).RootElement);
        var isNewer = latest is not null && (string.IsNullOrWhiteSpace(currentVersion) ||
            SemVer.CompareStrings(latest.Version, currentVersion) > 0);

        return ServiceResult<GitHubReleasesResult>.Success(new GitHubReleasesResult(
            fullName, latest, isNewer, !privateRepo, whitelisted));
    }

    /// <summary>Firma pública con la que se queda el owner: la release más alta por SemVer entre las publicadas.</summary>
    public static GitHubReleaseInfo? SelectLatest(JsonElement releases)
    {
        if (releases.ValueKind != JsonValueKind.Array) return null;

        GitHubReleaseInfo? best = null;
        SemVer bestVersion = default;
        var hasBest = false;

        foreach (var release in releases.EnumerateArray())
        {
            if (release.ValueKind != JsonValueKind.Object) continue;
            if (release.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True) continue;
            if (release.TryGetProperty("prerelease", out var prerelease) && prerelease.ValueKind == JsonValueKind.True) continue;
            if (!TryGetVersion(release, out var version)) continue;

            if (!hasBest || version > bestVersion)
            {
                bestVersion = version;
                hasBest = true;
                best = Map(release, version);
            }
        }

        return best;
    }

    private static bool TryGetVersion(JsonElement release, out SemVer version)
    {
        version = default;
        if (release.TryGetProperty("tag_name", out var tag) && tag.ValueKind == JsonValueKind.String &&
            SemVer.TryParse(tag.GetString(), out version))
        {
            return true;
        }

        if (release.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String &&
            SemVer.TryParse(name.GetString(), out version))
        {
            return true;
        }

        return false;
    }

    private static GitHubReleaseInfo Map(JsonElement release, SemVer version)
    {
        static string? Text(JsonElement element, string property) =>
            element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

        var assets = new List<GitHubAsset>();
        if (release.TryGetProperty("assets", out var assetsElement) && assetsElement.ValueKind == JsonValueKind.Array)
        {
            foreach (var asset in assetsElement.EnumerateArray())
            {
                assets.Add(new GitHubAsset(
                    Text(asset, "name") ?? "sin-nombre",
                    asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var bytes) ? bytes : 0,
                    Text(asset, "browser_download_url"),
                    Text(asset, "content_type"),
                    Text(asset, "url")));
            }
        }

        return new GitHubReleaseInfo(
            version.ToString(),
            Text(release, "name"),
            Text(release, "published_at"),
            Text(release, "body"),
            Text(release, "html_url"),
            assets,
            release.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True);
    }

    /// <summary>Añade un repositorio a la whitelist del owner (auditado).</summary>
    public async Task<ServiceResult<GitHubRepoInfo>> AddToWhitelistAsync(string? url, string actor, string? note, string? ip, CancellationToken ct)
    {
        if (!TryNormalize(url, out var owner, out var repo, out var error))
            return ServiceResult<GitHubRepoInfo>.BadRequest("INVALID_GITHUB_URL", error);

        if (IsOfficial(owner, repo))
            return ServiceResult<GitHubRepoInfo>.BadRequest("OFFICIAL_REPOSITORY_FIXED", "El repositorio oficial ya está en la whitelist y no se puede modificar.");

        var repoResponse = await SendAsync($"repos/{owner}/{repo}", ct).ConfigureAwait(false);
        if (!repoResponse.Ok)
            return ServiceResult<GitHubRepoInfo>.Fail(repoResponse.Status, repoResponse.Code, repoResponse.Detail);

        var already = await _updates.AddWhitelistAsync($"{owner}/{repo}", actor, note, ct).ConfigureAwait(false);
        if (!already)
            await _audit.WriteAsync(AuditActions.WhitelistAdded, actor, $"{owner}/{repo}", note, ip, ct).ConfigureAwait(false);

        return await GetRepositoryAsync(url, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Descarga un asset de la release con el token del servidor. El cliente pide <c>/api/v1/downloads/{token}</c>
    /// y este servicio recupera el contenido binario sin exponer credenciales.
    /// </summary>
    public async Task<(bool Ok, string Code, string Detail, HttpResponseMessage? Content)> DownloadAssetAsync(
        string repository, string assetName, CancellationToken ct)
    {
        if (!TryNormalize("https://github.com/" + repository, out var owner, out var repo, out var error))
            return (false, "INVALID_GITHUB_URL", error, null);
        if (string.IsNullOrWhiteSpace(assetName) || assetName.Contains('/') || assetName.Contains('\\') || assetName.Contains("..", StringComparison.Ordinal))
            return (false, "DOWNLOAD_TOKEN_INVALID", "El nombre del asset del enlace no es válido.", null);

        var releases = await SendAsync($"repos/{owner}/{repo}/releases?per_page=30", ct).ConfigureAwait(false);
        if (!releases.Ok) return (false, releases.Code, releases.Detail, null);

        using var document = JsonDocument.Parse(releases.Body);
        var latest = SelectLatest(document.RootElement);
        if (latest is null) return (false, "GITHUB_NO_RELEASES", "El repositorio no tiene releases estables publicadas.", null);

        var asset = latest.Assets.FirstOrDefault(item => item.Name == assetName);
        if (asset is null)
            return (false, "ASSET_NOT_FOUND", $"La release {latest.Version} no contiene el asset solicitado.", null);

        // En un repositorio privado, la URL web del asset devuelve 404 sin una sesión de navegador.
        // La URL de la API con Accept: application/octet-stream sí descarga el binario con el token
        // del servidor. La web queda como respaldo para repositorios públicos.
        var apiUrl = !string.IsNullOrWhiteSpace(asset.ApiUrl);
        var downloadUrl = apiUrl ? asset.ApiUrl! : asset.DownloadUrl;
        if (string.IsNullOrWhiteSpace(downloadUrl))
            return (false, "ASSET_NOT_FOUND", $"La release {latest.Version} no expone una URL de descarga.", null);

        using var request = new HttpRequestMessage(HttpMethod.Get, downloadUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", "CloudModz-Server/" + ServerOptions.ServerVersion);
        if (apiUrl) request.Headers.TryAddWithoutValidation("Accept", "application/octet-stream");
        if (!string.IsNullOrWhiteSpace(_options.GitHubToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.GitHubToken);

        try
        {
            // Redirect manual: GitHub redirige a su CDN y el reenvío del token solo va al host firmado por él.
            var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode) return (true, string.Empty, string.Empty, response);
            response.Dispose();
            return response.StatusCode == HttpStatusCode.NotFound
                ? (false, "ASSET_NOT_FOUND", "El asset ya no está disponible en GitHub.", null)
                : (false, "GITHUB_UNAVAILABLE", $"GitHub respondió con el estado {(int)response.StatusCode} al descargar el asset.", null);
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return (false, "GITHUB_TIMEOUT", "GitHub no respondió a tiempo al descargar el asset.", null);
        }
        catch (HttpRequestException)
        {
            return (false, "GITHUB_UNAVAILABLE", "No se pudo descargar el asset desde GitHub.", null);
        }
    }

    /// <summary>
    /// Lee el manifiesto <c>SHA256SUMS.txt</c> de la release, si existe. Si no está, el SHA-256 se puede sacar
    /// del cuerpo de la release (línea <c>SHA256: &lt;hash&gt;</c>).
    /// </summary>
    public async Task<IReadOnlyDictionary<string, string>> GetChecksumManifestAsync(string repository, string? version, CancellationToken ct)
    {
        var manifest = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (!TryNormalize("https://github.com/" + repository, out var owner, out var repo, out _)) return manifest;

        var releases = await SendAsync($"repos/{owner}/{repo}/releases?per_page=30", ct).ConfigureAwait(false);
        if (!releases.Ok) return manifest;

        using var document = JsonDocument.Parse(releases.Body);
        var latest = SelectLatest(document.RootElement);
        var sums = latest?.Assets.FirstOrDefault(item =>
            item.Name.Equals("SHA256SUMS.txt", StringComparison.OrdinalIgnoreCase) ||
            item.Name.Equals("SHA256SUMS", StringComparison.OrdinalIgnoreCase));
        if (sums?.DownloadUrl is null) return manifest;

        using var request = new HttpRequestMessage(HttpMethod.Get, sums.DownloadUrl);
        request.Headers.TryAddWithoutValidation("User-Agent", "CloudModz-Server/" + ServerOptions.ServerVersion);
        if (!string.IsNullOrWhiteSpace(_options.GitHubToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.GitHubToken);

        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode) return manifest;

            var text = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                // Formato "hash  nombre" o "hash *nombre".
                var parts = line.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length < 2 || parts[0].Length != 64 || !parts[0].All(char.IsAsciiHexDigit)) continue;
                manifest[parts[^1].TrimStart('*')] = parts[0].ToUpperInvariant();
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            // Sin manifiesto no bloquea la descarga: el cliente puede comparar el SHA del cuerpo de la release.
        }

        return manifest;
    }

    /// <summary>SHA-256 conocido de un asset: primero el manifiesto, después una línea <c>SHA256: …</c> del cuerpo.</summary>
    public static string? FindSha256(string? releaseBody, IReadOnlyDictionary<string, string> manifest, string assetName)
    {
        if (manifest.TryGetValue(assetName, out var fromManifest)) return fromManifest;
        if (string.IsNullOrWhiteSpace(releaseBody)) return null;

        foreach (var line in releaseBody.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var trimmed = line.Trim();
            var marker = trimmed.IndexOf("SHA256:", StringComparison.OrdinalIgnoreCase);
            if (marker < 0) continue;
            var value = trimmed[(marker + "SHA256:".Length)..].Trim().Trim('`', '*', ' ');
            if (value.Length >= 64 && value[..64].All(char.IsAsciiHexDigit)) return value[..64].ToUpperInvariant();
        }

        return null;
    }

    public bool HasToken => !string.IsNullOrWhiteSpace(_options.GitHubToken);

    /// <summary>
    /// Publica una release real en GitHub (POST /repos/{owner}/{repo}/releases) usando el token del servidor.
    /// Solo se permite sobre el repositorio oficial o uno presente en la whitelist configurada.
    /// </summary>
    public async Task<ServiceResult<object>> CreateReleaseAsync(string? url, string? tag, string? name, string? body,
        bool prerelease, string actor, string? ip, string? requestId, CancellationToken ct)
    {
        var repository = string.IsNullOrWhiteSpace(url) ? OfficialRepositoryUrl : url.Trim();
        if (!TryNormalize(repository, out var owner, out var repo, out var error))
            return ServiceResult<object>.BadRequest("INVALID_GITHUB_URL", error);
        if (!IsConfiguredRepository(owner, repo))
            return ServiceResult<object>.Fail(StatusCodes.Status403Forbidden, "REPOSITORY_NOT_WHITELISTED",
                "Solo se puede publicar en el repositorio oficial o en uno de la whitelist configurada.");
        if (!HasToken)
            return ServiceResult<object>.Fail(StatusCodes.Status503ServiceUnavailable, "GITHUB_NOT_CONFIGURED",
                "El servidor no tiene CLOUDMODZ_GITHUB_TOKEN; no se pueden publicar releases desde el panel.");

        var cleanedTag = (tag ?? string.Empty).Trim();
        if (cleanedTag.Length == 0 || cleanedTag.Length > 60 || !System.Text.RegularExpressions.Regex.IsMatch(cleanedTag,
                @"^v?\d+\.\d+\.\d+([\-+][0-9A-Za-z.\-]+)?$"))
            return ServiceResult<object>.BadRequest("INVALID_TAG", "El tag debe ser SemVer, por ejemplo v1.3.0.");
        if (!cleanedTag.StartsWith('v')) cleanedTag = "v" + cleanedTag;
        var cleanedName = (name ?? cleanedTag).Trim();
        if (cleanedName.Length > 150) cleanedName = cleanedName[..150];
        if (body is { Length: > 12000 })
            return ServiceResult<object>.BadRequest("BODY_TOO_LONG", "El changelog no puede superar 12000 caracteres.");

        var payload = System.Text.Json.JsonSerializer.Serialize(new
        {
            tag_name = cleanedTag,
            name = cleanedName,
            body = body ?? string.Empty,
            draft = false,
            prerelease
        });

        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post,
                new Uri(new Uri(_options.GitHubApiBaseUrl), $"repos/{owner}/{repo}/releases"));
            request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
            request.Headers.TryAddWithoutValidation("User-Agent", "CloudModz-Server/" + ServerOptions.ServerVersion);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.GitHubToken);
            request.Content = new StringContent(payload, System.Text.Encoding.UTF8, "application/json");

            using var response = await _client.SendAsync(request, ct).ConfigureAwait(false);
            var responseBody = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                var gitHubMessage = ExtractMessage(responseBody);
                if (response.StatusCode == HttpStatusCode.UnprocessableEntity)
                    return ServiceResult<object>.Conflict("RELEASE_INVALID",
                        gitHubMessage ?? "GitHub rechazó la release: el tag ya existe o no es válido.");
                if (response.StatusCode == HttpStatusCode.Unauthorized)
                    return ServiceResult<object>.Fail(StatusCodes.Status502BadGateway, "GITHUB_UNAUTHORIZED",
                        "GitHub rechazó el token del servidor. Revisa CLOUDMODZ_GITHUB_TOKEN.");
                if (response.StatusCode == HttpStatusCode.Forbidden)
                    return ServiceResult<object>.Fail(StatusCodes.Status403Forbidden, "GITHUB_FORBIDDEN",
                        gitHubMessage ?? "El token no tiene permisos de escritura sobre Releases.");
                return ServiceResult<object>.Fail(StatusCodes.Status502BadGateway, "GITHUB_UNAVAILABLE",
                    $"GitHub respondió con el estado {(int)response.StatusCode}.");
            }

            using var document = JsonDocument.Parse(responseBody);
            var root = document.RootElement;
            var htmlUrl = root.TryGetProperty("html_url", out var h) ? h.GetString() : null;
            var releaseId = root.TryGetProperty("id", out var i) && i.TryGetInt64(out var idValue) ? idValue : 0;
            var published = root.TryGetProperty("published_at", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;

            await _audit.WriteRichAsync(new AuditWrite("GITHUB_RELEASE_PUBLISHED", actor, $"{owner}/{repo}",
                $"Release {cleanedTag} publicada en GitHub", ip, Category: AuditCategories.Updates, Role: "owner",
                NewValue: cleanedTag, RequestId: requestId), ct).ConfigureAwait(false);
            return ServiceResult<object>.Success(new { ok = true, tag = cleanedTag, name = cleanedName, prerelease, id = releaseId, htmlUrl, publishedUtc = published });
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return ServiceResult<object>.Fail(StatusCodes.Status504GatewayTimeout, "GITHUB_TIMEOUT", "GitHub no respondió a tiempo.");
        }
        catch (HttpRequestException)
        {
            return ServiceResult<object>.Fail(StatusCodes.Status503ServiceUnavailable, "GITHUB_UNAVAILABLE", "No se pudo conectar con GitHub.");
        }
    }

    private static string? ExtractMessage(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            if (document.RootElement.TryGetProperty("message", out var message) && message.ValueKind == JsonValueKind.String)
                return message.GetString();
        }
        catch (JsonException)
        {
        }

        return null;
    }

    private async Task<(bool Ok, int Status, string Code, string Detail, string Body)> SendAsync(string relativePath, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, new Uri(new Uri(_options.GitHubApiBaseUrl), relativePath));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        request.Headers.TryAddWithoutValidation("User-Agent", "CloudModz-Server/" + ServerOptions.ServerVersion);
        if (!string.IsNullOrWhiteSpace(_options.GitHubToken))
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", _options.GitHubToken);

        try
        {
            using var response = await _client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            if (response.IsSuccessStatusCode)
                return (true, 200, string.Empty, string.Empty, await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));

            return response.StatusCode switch
            {
                HttpStatusCode.NotFound => Fail(404, "REPOSITORY_NOT_FOUND",
                    "El repositorio no existe en GitHub o es privado y no hay token configurado en el servidor."),
                HttpStatusCode.Unauthorized => Fail(502, "GITHUB_UNAUTHORIZED",
                    "GitHub rechazó el token del servidor. Revisa CLOUDMODZ_GITHUB_TOKEN."),
                HttpStatusCode.Forbidden => IsRateLimited(response)
                    ? Fail(503, "GITHUB_RATE_LIMITED", "GitHub ha limitado las peticiones. Configura CLOUDMODZ_GITHUB_TOKEN para ampliar el límite.")
                    : Fail(403, "GITHUB_FORBIDDEN", "GitHub ha denegado el acceso. Comprueba los permisos del token del servidor."),
                _ => Fail(502, "GITHUB_UNAVAILABLE", $"GitHub respondió con el estado {(int)response.StatusCode}.")
            };
        }
        catch (TaskCanceledException) when (!ct.IsCancellationRequested)
        {
            return Fail(504, "GITHUB_TIMEOUT", "GitHub no respondió a tiempo.");
        }
        catch (HttpRequestException)
        {
            return Fail(503, "GITHUB_UNAVAILABLE", "No se pudo conectar con GitHub. Revisa la conexión del servidor.");
        }

        static (bool Ok, int Status, string Code, string Detail, string Body) Fail(int status, string code, string detail) =>
            (false, status, code, detail, string.Empty);
    }

    private static bool IsRateLimited(HttpResponseMessage response) =>
        response.Headers.TryGetValues("X-RateLimit-Remaining", out var values) && values.FirstOrDefault() == "0";
}
