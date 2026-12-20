using System.Security.Cryptography;
using System.Text;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

/// <summary>
/// Endpoints que usa el cliente ya instalado y el updater: validación idempotente, heartbeat, liberación de
/// equipo, política de versiones pública, informe de actualización y descarga de assets de GitHub sin exponer
/// el token del servidor.
/// </summary>
public static class LicenseEndpoints
{
    public static void MapLicenseEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/v1").WithTags("Cliente");

        group.MapPost("/license/validate", ValidateAsync).RequireRateLimiting(RateLimitPolicies.Api);
        group.MapPost("/license/heartbeat", HeartbeatAsync).RequireRateLimiting(RateLimitPolicies.Api);
        group.MapPost("/license/release-device", ReleaseDeviceAsync).RequireRateLimiting(RateLimitPolicies.Api);
        group.MapGet("/version-policy", GetVersionPolicyAsync).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Api);
        group.MapPost("/version-policy/report", ReportAsync).RequireRateLimiting(RateLimitPolicies.Api);

        app.MapGet("/api/v1/gateway/github", GatewayAsync).WithTags("Cliente").RequireRateLimiting(RateLimitPolicies.Api);
        app.MapGet("/api/v1/github/releases", ReleasesAsync).WithTags("Cliente").RequireRateLimiting(RateLimitPolicies.Api);
        app.MapGet("/api/v1/downloads/{token}", DownloadAsync).WithTags("Cliente").RequireRateLimiting(RateLimitPolicies.Api);
    }

    /// <summary>
    /// Validación periódica del cliente. Mismo sobre que <c>/auth/validate</c> y sin efectos de escritura más
    /// allá del registro de la sesión (no emite sesión nueva ni reescribe la licencia).
    /// </summary>
    private static async Task<IResult> ValidateAsync(HttpContext context, ValidateRequest? request, SessionService sessions,
        UserService users, LicenseService licenses, LicenseRepository licenseRepository, UpdatePolicyService policy,
        SystemStateService state, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON de validación.");
        var deviceId = request.DeviceId ?? request.MachineId;
        if (string.IsNullOrWhiteSpace(deviceId))
            return ApiErrors.BadRequest(context, "INVALID_DEVICE", "deviceId es obligatorio.");

        var stateValue = await state.GetAsync(ct).ConfigureAwait(false);
        var gate = SystemStateService.Evaluate(stateValue, ClientOperation.Validate);
        if (!gate.Ok) return gate.ToHttpResult(context);

        var token = request.Token ?? BearerToken(context);
        var session = string.IsNullOrWhiteSpace(token) ? null : await sessions.FindAsync(token, renew: false, ct).ConfigureAwait(false);
        var user = session is null ? null : await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var appVersion = request.AppVersion ?? request.ClientVersion;
        var version = policy.Evaluate(policyState, appVersion);

        if (session is null || user is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var notice = version.Notice;
        var maintenanceNotice = SystemStateService.MaintenanceNotice(stateValue);
        if (!string.IsNullOrWhiteSpace(maintenanceNotice))
            notice = string.IsNullOrWhiteSpace(notice) ? maintenanceNotice : notice + " · " + maintenanceNotice;

        object versionPayload = new
        {
            minVersion = version.MinVersion,
            blockedVersions = version.BlockedVersions,
            updateRequired = version.UpdateRequired,
            updatesEnabled = version.UpdatesEnabled && stateValue.Modules.UpdatesEnabled,
            mandatory = version.Mandatory,
            notice,
            currentVersion = version.CurrentVersion,
            severity = version.Severity
        };

        if (user.IsBlocked)
            return ApiErrors.Problem(context, StatusCodes.Status403Forbidden, "USER_BLOCKED",
                "La cuenta está bloqueada por el administrador.", "Cuenta bloqueada");
        if (user.IsSuspended)
            return ApiErrors.Problem(context, StatusCodes.Status403Forbidden, "USER_SUSPENDED",
                "La cuenta está suspendida temporalmente por el administrador.", "Cuenta suspendida");

        var device = deviceId.Trim();
        if (session.DeviceId != device)
            return ApiErrors.Problem(context, StatusCodes.Status403Forbidden, "DEVICE_MISMATCH",
                "Este equipo no coincide con el de la sesión.", "Equipo no válido");

        if (session.LicenseId is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no tiene licencia asociada.");

        var license = await licenseRepository.GetByIdAsync(session.LicenseId, ct: ct).ConfigureAwait(false);
        if (license is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La licencia de la sesión ya no existe.");

        var bindings = await licenses.GetActiveBindingsAsync(license.Id, ct).ConfigureAwait(false);
        var binding = bindings.FirstOrDefault(item => item.UserId == user.Id && item.DeviceId == device);
        var evaluation = licenses.EvaluateLicense(license, binding, device);
        var view = await licenses.ToViewAsync(license, ct).ConfigureAwait(false);

        if (!evaluation.Ok)
        {
            return Results.Json(new
            {
                ok = false,
                code = evaluation.Code,
                message = evaluation.Detail,
                user = ClientViews.ToUser(user),
                license = view,
                versionPolicy = versionPayload,
                serverTimeUtc = TextRules.UtcNow()
            });
        }

        return Results.Json(new
        {
            ok = true,
            code = (string?)null,
            message = (string?)null,
            user = ClientViews.ToUser(user),
            license = view,
            versionPolicy = versionPayload,
            serverTimeUtc = TextRules.UtcNow()
        });
    }

    /// <summary>
    /// Latido del cliente: guarda la versión y el SO del equipo y devuelve el estado de la licencia y la
    /// política de versiones. Sin Bearer se acepta <c>token</c> en el cuerpo para el arranque temprano.
    /// </summary>
    private static async Task<IResult> HeartbeatAsync(HttpContext context, HeartbeatRequest request, SessionService sessions,
        UserService users, LicenseService licenses, LicenseRepository licenseRepository, UpdatePolicyService policy,
        DeviceRepository devices, UpdateRepository updates, AuditRepository audit, SystemStateService state, CancellationToken ct)
    {
        var gate = await state.CheckClientAsync(ClientOperation.Validate, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);

        // Cuerpo obligatorio: sin él el buscador de cuerpo no puede inyectar nada y la sesión se toma del token.
        var token = BearerToken(context) ?? request.Token;
        var session = await sessions.FindAsync(token, renew: true, ct).ConfigureAwait(false);
        var user = session is null ? null : await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        if (session is null || user is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var deviceId = string.IsNullOrWhiteSpace(request.DeviceId) ? session.DeviceId : request.DeviceId.Trim();
        if (deviceId != session.DeviceId)
            return ApiErrors.Forbidden(context, "DEVICE_MISMATCH", "El equipo no coincide con el de la sesión.");

        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var version = policy.Evaluate(policyState, request.AppVersion);
        var ip = TextRules.ClientIp(context);

        await devices.RecordHeartbeatAsync(user.Id, deviceId, request.AppVersion, request.OsVersion, ct).ConfigureAwait(false);
        await devices.UpsertDeviceAsync(deviceId, request.AppVersion, request.OsVersion, ip, user.Id, ct).ConfigureAwait(false);
        await updates.EnsureVersionAsync(request.AppVersion, ct).ConfigureAwait(false);

        if (user.IsBlocked)
            return ApiErrors.Forbidden(context, "USER_BLOCKED", "La cuenta está bloqueada por el administrador.");
        if (user.IsSuspended)
            return ApiErrors.Forbidden(context, "USER_SUSPENDED", "La cuenta está suspendida temporalmente por el administrador.");

        LicenseRecord? license = session.LicenseId is null
            ? null
            : await licenseRepository.GetByIdAsync(session.LicenseId, ct: ct).ConfigureAwait(false);
        if (license is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La licencia de la sesión ya no existe.");

        var bindings = await licenses.GetActiveBindingsAsync(license.Id, ct).ConfigureAwait(false);
        var binding = bindings.FirstOrDefault(item => item.UserId == user.Id && item.DeviceId == deviceId);
        var evaluation = licenses.EvaluateLicense(license, binding, deviceId);
        var status = license.EffectiveStatus(TextRules.Now);

        if (!evaluation.Ok)
        {
            await audit.WriteAsync(evaluation.Code, user.Id, license.Id, evaluation.Detail, ip, ct).ConfigureAwait(false);
            return Results.Json(new
            {
                ok = false,
                code = evaluation.Code,
                message = evaluation.Detail,
                serverTimeUtc = TextRules.UtcNow(),
                license = new { expiresUtc = TimeText.FormatUtc(license.ExpiresUtc), status },
                versionPolicy = PolicyPayload(version)
            }, statusCode: ClientStatus.ForLicenseCode(evaluation.Code));
        }

        return Results.Json(new
        {
            ok = true,
            serverTimeUtc = TextRules.UtcNow(),
            license = new { expiresUtc = TimeText.FormatUtc(license.ExpiresUtc), status },
            versionPolicy = PolicyPayload(version)
        });
    }

    /// <summary>Libera el equipo de la sesión para que el usuario pueda activar la licencia en otro PC.</summary>
    private static async Task<IResult> ReleaseDeviceAsync(HttpContext context, ReleaseDeviceEndpointRequest request,
        SessionService sessions, UserService users, SystemStateService state, CancellationToken ct)
    {
        var gate = await state.CheckClientAsync(ClientOperation.ReleaseDevice, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);
        var token = BearerToken(context) ?? request.Token;
        var session = await sessions.FindAsync(token, renew: false, ct).ConfigureAwait(false);
        var user = session is null ? null : await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        if (session is null || user is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var deviceId = string.IsNullOrWhiteSpace(request.DeviceId) ? session.DeviceId : request.DeviceId.Trim();
        if (deviceId != session.DeviceId)
            return ApiErrors.Forbidden(context, "DEVICE_MISMATCH", "Solo puedes liberar el equipo de tu propia sesión.");

        var result = await users.ReleaseDeviceAsync(user, deviceId, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (!result.Ok) return result.ToHttpResult(context);

        await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, deviceId, serverTimeUtc = TextRules.UtcNow() });
    }

    /// <summary>Política de versiones pública para el arranque del cliente (sin datos de ninguna cuenta).</summary>
    private static async Task<IResult> GetVersionPolicyAsync(HttpContext context, string? appVersion, UpdatePolicyService policy, CancellationToken ct)
    {
        var state = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var view = policy.Evaluate(state, appVersion);
        return Results.Json(new
        {
            ok = true,
            minVersion = view.MinVersion,
            blockedVersions = view.BlockedVersions,
            updateRequired = view.UpdateRequired,
            updatesEnabled = view.UpdatesEnabled,
            mandatory = view.Mandatory,
            notice = view.Notice,
            serverTimeUtc = TextRules.UtcNow()
        });
    }

    /// <summary>Informe del updater al terminar una actualización: queda en <c>update_history</c>.</summary>
    private static async Task<IResult> ReportAsync(HttpContext context, UpdateReportRequest request, SessionService sessions,
        UserService users, UpdateRepository updates, DeviceRepository devices, AuditRepository audit, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.FromVersion) || string.IsNullOrWhiteSpace(request.ToVersion))
            return ApiErrors.BadRequest(context, "INVALID_VERSION", "Indica fromVersion y toVersion.");

        var token = BearerToken(context) ?? request.Token;
        var session = await sessions.FindAsync(token, renew: false, ct).ConfigureAwait(false);
        var user = session is null ? null : await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        if (session is null || user is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var status = NormalizeReportStatus(request.Status);
        var deviceId = string.IsNullOrWhiteSpace(request.DeviceId) ? session.DeviceId : request.DeviceId.Trim();
        var from = request.FromVersion.Trim();
        var to = request.ToVersion.Trim();

        await updates.AddHistoryAsync(user.Id, deviceId, from, to, status, request.Detail?.Truncate(500), ct).ConfigureAwait(false);
        await updates.EnsureVersionAsync(to, ct).ConfigureAwait(false);
        if (status == "UPDATED") await devices.UpsertDeviceAsync(deviceId, to, request.OsVersion, TextRules.ClientIp(context), user.Id, ct).ConfigureAwait(false);
        await audit.WriteAsync(AuditActions.UpdateReported, user.Id, deviceId,
            $"{from} -> {to} ({status})", TextRules.ClientIp(context), ct).ConfigureAwait(false);

        return Results.Json(new { ok = true, status, fromVersion = from, toVersion = to, serverTimeUtc = TextRules.UtcNow() });
    }

    /// <summary>
    /// Un único endpoint para el updater: repositorio (verificado y en whitelist) + última release por SemVer +
    /// assets con descarga firmada por el servidor y SHA-256 cuando se puede calcular.
    /// </summary>
    private static async Task<IResult> GatewayAsync(HttpContext context, string? url, string? currentVersion, GitHubService gitHub,
        UpdatePolicyService policy, DownloadTokenService tokens, SystemStateService state, CancellationToken ct)
    {
        var gate = await state.CheckClientAsync(ClientOperation.Updates, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);

        // Sin `url` se consulta el repositorio oficial; cualquier otro debe estar en la whitelist efectiva
        // (el oficial siempre lo está) o se responde igual que un repositorio inexistente desde el gateway.
        var repository = string.IsNullOrWhiteSpace(url) ? GitHubService.OfficialRepositoryUrl : url.Trim();
        if (!GitHubService.TryNormalize(repository, out var owner, out var repoName, out var urlError))
            return ApiErrors.BadRequest(context, "INVALID_GITHUB_URL", urlError);
        if (!gitHub.IsConfiguredRepository(owner, repoName))
            return ApiErrors.NotFound(context, "REPOSITORY_NOT_FOUND",
                "Ese repositorio no está en la whitelist del servidor. Solo se consulta el repositorio oficial.");

        var releases = await gitHub.GetReleasesAsync(repository, currentVersion, ct).ConfigureAwait(false);
        if (!releases.Ok || releases.Value is null) return releases.ToHttpResult(context);

        var repoInfo = await gitHub.GetRepositoryAsync(repository, ct).ConfigureAwait(false);
        var latest = releases.Value.Latest;
        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var version = policy.Evaluate(policyState, currentVersion);

        var assets = new List<object>();
        string? firstDownloadUrl = null;
        if (latest is not null)
        {
            var sums = await gitHub.GetChecksumManifestAsync(releases.Value.FullName, latest.Version, ct).ConfigureAwait(false);
            foreach (var asset in latest.Assets)
            {
                var sha256 = GitHubService.FindSha256(latest.Body, sums, asset.Name);
                var downloadUrl = tokens.Create("/api/v1/downloads/{token}", new DownloadTicket(
                    releases.Value.FullName, asset.Name, asset.Size, sha256));
                firstDownloadUrl ??= downloadUrl;
                assets.Add(new
                {
                    name = asset.Name,
                    size = asset.Size,
                    contentType = asset.ContentType,
                    sha256,
                    downloadUrl
                });
            }
        }

        var first = firstDownloadUrl;
        return Results.Json(new
        {
            ok = true,
            serverTimeUtc = TextRules.UtcNow(),
            repository = new
            {
                fullName = releases.Value.FullName,
                @private = repoInfo.Value?.Private ?? false,
                verified = releases.Value.RepositoryVerified,
                whitelisted = releases.Value.RepositoryWhitelisted
            },
            latest = latest is null ? null : new
            {
                version = latest.Version,
                name = latest.Name,
                publishedUtc = latest.PublishedUtc,
                body = latest.Body,
                assets
            },
            isNewer = releases.Value.IsNewer,
            downloadUrl = first,
            versionPolicy = PolicyPayload(version)
        });
    }

    /// <summary>
    /// Proxy compatible con la API de releases de GitHub que consume el cliente. Devuelve la última release
    /// publicada con los assets reescritos a descargas firmadas del servidor, de modo que un repositorio
    /// privado funcione sin exponer el token.
    /// </summary>
    private static async Task<IResult> ReleasesAsync(HttpContext context, string? url, string? currentVersion,
        GitHubService gitHub, DownloadTokenService tokens, SystemStateService state, CancellationToken ct)
    {
        var gate = await state.CheckClientAsync(ClientOperation.Updates, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);

        var repository = string.IsNullOrWhiteSpace(url) ? GitHubService.OfficialRepositoryUrl : url.Trim();
        if (!GitHubService.TryNormalize(repository, out var owner, out var repoName, out var urlError))
            return ApiErrors.BadRequest(context, "INVALID_GITHUB_URL", urlError);
        if (!gitHub.IsConfiguredRepository(owner, repoName))
            return ApiErrors.NotFound(context, "REPOSITORY_NOT_FOUND",
                "Ese repositorio no está en la whitelist del servidor. Solo se consulta el repositorio oficial.");

        var releases = await gitHub.GetReleasesAsync(repository, currentVersion, ct).ConfigureAwait(false);
        if (!releases.Ok || releases.Value is null) return releases.ToHttpResult(context);

        var latest = releases.Value.Latest;
        var items = new List<object>();
        if (latest is not null)
        {
            var sums = await gitHub.GetChecksumManifestAsync(releases.Value.FullName, latest.Version, ct).ConfigureAwait(false);
            var baseUrl = $"{context.Request.Scheme}://{context.Request.Host}";
            var assets = new List<object>();
            var body = latest.Body ?? string.Empty;

            foreach (var asset in latest.Assets)
            {
                var sha256 = GitHubService.FindSha256(latest.Body, sums, asset.Name);
                if (!string.IsNullOrWhiteSpace(sha256) && !body.Contains("SHA256:", StringComparison.OrdinalIgnoreCase))
                    body = body.TrimEnd() + $"\n\nSHA256: {sha256}";

                var downloadPath = tokens.Create("/api/v1/downloads/{token}", new DownloadTicket(
                    releases.Value.FullName, asset.Name, asset.Size, sha256));

                assets.Add(new
                {
                    name = asset.Name,
                    size = asset.Size,
                    content_type = asset.ContentType,
                    browser_download_url = baseUrl + downloadPath,
                    digest = string.IsNullOrWhiteSpace(sha256) ? null : "sha256:" + sha256
                });
            }

            items.Add(new
            {
                tag_name = "v" + latest.Version,
                name = latest.Name,
                body,
                draft = false,
                prerelease = latest.IsPrerelease,
                published_at = latest.PublishedUtc,
                html_url = latest.Url,
                assets
            });
        }

        return Results.Json(new { releases = items, isNewer = releases.Value.IsNewer });
    }

    /// <summary>
    /// Descarga de un asset de GitHub con un ticket HMAC firmado por el servidor (caducidad de 10 minutos). El
    /// cliente nunca recibe el token de GitHub ni llama a <c>api.github.com</c>.
    /// </summary>
    private static async Task<IResult> DownloadAsync(HttpContext context, string token, DownloadTokenService tokens,
        GitHubService gitHub, SystemStateService state, CancellationToken ct)
    {
        var gate = await state.CheckClientAsync(ClientOperation.Updates, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);

        if (!tokens.TryDecode(token, out var ticket, out var error))
            return ApiErrors.Problem(context, StatusCodes.Status403Forbidden, error,
                "El enlace de descarga ha caducado o no es válido. Vuelve a consultar la actualización.", "Descarga no permitida");

        var asset = await gitHub.DownloadAssetAsync(ticket.Repository, ticket.AssetName, ct).ConfigureAwait(false);
        if (!asset.Ok || asset.Content is null)
        {
            asset.Content?.Dispose();
            return ApiErrors.NotFound(context, asset.Code, asset.Detail);
        }

        var fileName = Path.GetFileName(ticket.AssetName);
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{fileName}\"";
        if (asset.Content.Content.Headers.ContentType is { } contentType) context.Response.ContentType = contentType.ToString();
        else context.Response.ContentType = "application/octet-stream";
        if (asset.Content.Content.Headers.ContentLength is { } length) context.Response.ContentLength = length;

        await using var stream = await asset.Content.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await stream.CopyToAsync(context.Response.Body, ct).ConfigureAwait(false);
        return Results.Empty;
    }

    private static object PolicyPayload(VersionPolicyView view) => new
    {
        minVersion = view.MinVersion,
        blockedVersions = view.BlockedVersions,
        updateRequired = view.UpdateRequired,
        updatesEnabled = view.UpdatesEnabled,
        mandatory = view.Mandatory,
        notice = view.Notice
    };

    private static string NormalizeReportStatus(string? status) =>
        (status ?? "UPDATED").Trim().ToUpperInvariant() switch
        {
            "UPDATED" or "SUCCESS" or "OK" => "UPDATED",
            "FAILED" or "ERROR" => "FAILED",
            "CANCELLED" or "CANCELED" => "CANCELLED",
            "STARTED" or "DOWNLOADING" => "STARTED",
            _ => "UNKNOWN"
        };

    private static string? BearerToken(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && header.Length > 7
            ? header["Bearer ".Length..].Trim()
            : null;
    }
}

public sealed record HeartbeatRequest(string? Token, string? DeviceId, string? AppVersion, string? OsVersion);

public sealed record ReleaseDeviceEndpointRequest(string? Token, string? DeviceId);

public sealed record UpdateReportRequest(string? Token, string? DeviceId, string? FromVersion, string? ToVersion,
    string? Status, string? Detail, string? OsVersion);

/// <summary>Datos firmados en el enlace de descarga (no contienen el token de GitHub).</summary>
public sealed record DownloadTicket(string Repository, string AssetName, long Size, string? Sha256);

/// <summary>
/// Firma URLs de descarga con HMAC-SHA256 sobre el secreto del servidor: el enlace caduca solo (10 minutos por
/// defecto) y no se puede intentar convertir en una consulta arbitraria a la API de GitHub.
/// </summary>
public sealed class DownloadTokenService
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly byte[] _key;
    private readonly TimeProvider _clock;

    public DownloadTokenService(ServerOptions options)
    {
        // Clave derivada distinta de la del checksum: una filtración de la clave de descarga no afecta a las keys.
        _key = HMACSHA256.HashData(options.ChecksumSecret, Encoding.UTF8.GetBytes("cloudmodz.download.v1"));
        _clock = options.TimeProvider;
    }

    /// <summary>Construye el enlace completo sustituyendo <c>{token}</c> del patrón por el ticket firmado.</summary>
    public string Create(string template, DownloadTicket ticket)
    {
        var expires = _clock.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds();
        var payload = Base64Url.Encode(Encoding.UTF8.GetBytes(
            $"{expires}|{ticket.Size}|{ticket.Sha256 ?? "-"}|{ticket.Repository}|{ticket.AssetName}"));
        var signature = Base64Url.Encode(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(payload)));
        return template.Replace("{token}", payload + "." + signature, StringComparison.Ordinal);
    }

    /// <summary>Verifica firma y caducidad y devuelve el ticket.</summary>
    public bool TryDecode(string? token, out DownloadTicket ticket, out string code)
    {
        ticket = new DownloadTicket(string.Empty, string.Empty, 0, null);
        code = "DOWNLOAD_TOKEN_INVALID";
        if (string.IsNullOrWhiteSpace(token)) return false;

        var parts = token.Split('.');
        if (parts.Length != 2) return false;

        var expected = Base64Url.Encode(HMACSHA256.HashData(_key, Encoding.UTF8.GetBytes(parts[0])));
        if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(parts[1])))
            return false;

        string decoded;
        try
        {
            decoded = Encoding.UTF8.GetString(Base64Url.Decode(parts[0]));
        }
        catch (FormatException)
        {
            return false;
        }

        var fields = decoded.Split('|');
        if (fields.Length != 5 || !long.TryParse(fields[0], System.Globalization.CultureInfo.InvariantCulture, out var expires))
            return false;

        if (expires < _clock.GetUtcNow().ToUnixTimeSeconds())
        {
            code = "DOWNLOAD_TOKEN_EXPIRED";
            return false;
        }

        if (!long.TryParse(fields[1], System.Globalization.CultureInfo.InvariantCulture, out var size)) return false;

        ticket = new DownloadTicket(fields[3], fields[4], size, fields[2] == "-" ? null : fields[2]);
        return true;
    }
}
