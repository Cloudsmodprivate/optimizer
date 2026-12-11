using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

public sealed record RegisterRequest(string? UserName, string? Password, string? Key, string? DeviceId, string? DeviceLabel, string? ClientVersion);

public sealed record LoginRequest(string? UserName, string? Password, string? DeviceId, string? DeviceLabel, string? ClientVersion);

public sealed record ActivateRequest(string? UserName, string? Password, string? Key, string? DeviceId, string? DeviceLabel, DateTimeOffset? ExpiresUtc);

public sealed record ValidateRequest(string? Token, string? DeviceId, string? AppVersion, string? OsVersion);

public sealed record LogoutRequest(string? Token);

public sealed record ReleaseDeviceRequest(string? Token, string? DeviceId);

/// <summary>Utilidades compartidas por los endpoints del cliente para construir respuestas de sesión.</summary>
public sealed class ClientApi
{
    private readonly SessionService _sessions;
    private readonly LicenseService _licenses;
    private readonly DeviceRepository _devices;
    private readonly UpdateRepository _updates;

    public ClientApi(SessionService sessions, LicenseService licenses, DeviceRepository devices, UpdateRepository updates)
    {
        _sessions = sessions;
        _licenses = licenses;
        _devices = devices;
        _updates = updates;
    }

    /// <summary>Valida formato + checksum de la key y devuelve el texto canónico.</summary>
    public static ServiceResult<string> ValidateKey(string? key, KeyFormatService keys) =>
        keys.TryValidate(key, out var canonical, out var error)
            ? ServiceResult<string>.Success(canonical)
            : ServiceResult<string>.BadRequest("KEY_INVALID", KeyFormatService.ErrorMessage(error));

    /// <summary>Crea la sesión y devuelve el sobre común <c>{token, expiresUtc, user, license}</c>.</summary>
    public async Task<SessionEnvelope> StartSessionAsync(UserRecord user, LicenseRecord license, string deviceId, CancellationToken ct)
    {
        var session = await _sessions.CreateAsync(user.Id, license.Id, deviceId, ct).ConfigureAwait(false);
        var pair = await _licenses.FindUserLicenseAsync(user.Id, ct).ConfigureAwait(false);
        var view = pair is not null && pair.Value.License.Id == license.Id
            ? await _licenses.ToViewAsync(pair.Value.License, ct).ConfigureAwait(false)
            : await _licenses.ToViewAsync(license, ct).ConfigureAwait(false);

        return new SessionEnvelope(
            session.Token,
            TimeText.FormatUtc(session.Record.ExpiresUtc),
            ClientViews.ToUser(user),
            view);
    }

    public async Task TouchClientAsync(UserRecord user, string? deviceId, string? appVersion, string? osVersion, string? ip, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(deviceId))
            await _devices.UpsertDeviceAsync(deviceId.Trim(), appVersion, osVersion, ip, user.Id, ct).ConfigureAwait(false);
        await _updates.EnsureVersionAsync(appVersion, ct).ConfigureAwait(false);
    }
}

public sealed record SessionEnvelope(string Token, string ExpiresUtc, UserView User, LicenseView License);

/// <summary>Proyecciones de respuesta que no exponen hash, salt ni tokens.</summary>
public static class ClientViews
{
    public static UserView ToUser(UserRecord user, bool? blocked = null) => new(
        user.Id, user.UserName, user.IsOwner, blocked ?? user.IsBlocked,
        TimeText.FormatUtc(user.CreatedUtc), TimeText.FormatUtc(user.LastSeenUtc));
}

/// <summary>Correspondencia entre códigos de error de licencia y estados HTTP del cliente.</summary>
public static class ClientStatus
{
    /// <summary>403 para estados administrativos (suspensión, revocación, equipo bloqueado); 409 para el resto.</summary>
    public static int ForLicenseCode(string code) => code switch
    {
        "LICENSE_SUSPENDED" => StatusCodes.Status403Forbidden,
        "LICENSE_REVOKED" => StatusCodes.Status403Forbidden,
        "DEVICE_NOT_BOUND" => StatusCodes.Status403Forbidden,
        "DEVICE_BLOCKED" => StatusCodes.Status403Forbidden,
        "DEVICE_BELONGS_TO_OTHER_USER" => StatusCodes.Status403Forbidden,
        "USER_BLOCKED" => StatusCodes.Status403Forbidden,
        _ => StatusCodes.Status409Conflict
    };

    public static IResult SessionError(HttpContext context, LoginOutcome outcome)
    {
        var status = outcome.Code switch
        {
            "ACCOUNT_LOCKED" => StatusCodes.Status429TooManyRequests,
            "USER_BLOCKED" => StatusCodes.Status403Forbidden,
            _ => StatusCodes.Status401Unauthorized
        };

        if (outcome.RetryAfter is { } retry)
        {
            context.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retry.TotalSeconds))
                .ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        return ApiErrors.Problem(context, status, outcome.Code, outcome.Detail,
            status == StatusCodes.Status429TooManyRequests ? "Demasiados intentos" : "No autorizado");
    }
}

/// <summary>Endpoints públicos del cliente: registro, acceso, renovación, validación y liberación de equipo.</summary>
public static class ClientEndpoints
{
    public static void MapClientEndpoints(this IEndpointRouteBuilder app)
    {
        var auth = app.MapGroup("/api/v1/auth").WithTags("Cliente");

        auth.MapPost("/register", RegisterAsync).RequireRateLimiting(RateLimitPolicies.Auth);
        auth.MapPost("/login", LoginAsync).RequireRateLimiting(RateLimitPolicies.Auth);
        auth.MapPost("/activate", ActivateAsync).RequireRateLimiting(RateLimitPolicies.Auth);
        auth.MapPost("/validate", ValidateAsync).RequireRateLimiting(RateLimitPolicies.Api);
        auth.MapPost("/logout", LogoutAsync).RequireRateLimiting(RateLimitPolicies.Api);
        auth.MapPost("/release-device", ReleaseDeviceAsync).RequireRateLimiting(RateLimitPolicies.Api);
    }

    private static async Task<IResult> RegisterAsync(HttpContext context, RegisterRequest? request, ClientApi api, UserService users,
        KeyFormatService keys, AuditRepository audit, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON del registro.");

        var keyResult = ClientApi.ValidateKey(request.Key, keys);
        if (!keyResult.Ok) return keyResult.ToHttpResult(context);
        if (string.IsNullOrWhiteSpace(request.DeviceId))
            return ApiErrors.BadRequest(context, "INVALID_DEVICE", "deviceId es obligatorio.");

        var ip = TextRules.ClientIp(context);
        var result = await users.RegisterAsync(request.UserName, request.Password, keyResult.Value!, request.DeviceId,
            request.DeviceLabel, ip, ct).ConfigureAwait(false);
        if (!result.Ok) return result.ToHttpResult(context);

        var (user, license, _) = result.Value;
        await api.TouchClientAsync(user, request.DeviceId, request.ClientVersion, null, ip, ct).ConfigureAwait(false);
        await audit.WriteAsync(AuditActions.LicenseBound, user.Id, license.Id, $"Registro con equipo {request.DeviceId}", ip, ct).ConfigureAwait(false);

        var envelope = await api.StartSessionAsync(user, license, request.DeviceId.Trim(), ct).ConfigureAwait(false);
        return Results.Json(envelope, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> LoginAsync(HttpContext context, LoginRequest? request, ClientApi api, UserService users,
        LicenseService licenses, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON del acceso.");

        var ip = TextRules.ClientIp(context);
        var outcome = await users.LoginAsync(request.UserName, request.Password, ip, request.DeviceId, request.ClientVersion, ct).ConfigureAwait(false);
        if (!outcome.Ok) return ClientStatus.SessionError(context, outcome);

        var pair = await licenses.FindUserLicenseAsync(outcome.User!.Id, ct, request.DeviceId?.Trim()).ConfigureAwait(false);
        if (pair is null)
            return ApiErrors.NotFound(context, "LICENSE_NOT_FOUND", "La cuenta no tiene ninguna licencia vinculada.");

        var device = string.IsNullOrWhiteSpace(request.DeviceId) ? pair.Value.Binding.DeviceId : request.DeviceId.Trim();
        var evaluation = licenses.EvaluateLicense(pair.Value.License, pair.Value.Binding, device);
        if (!evaluation.Ok)
            return ApiErrors.Problem(context, ClientStatus.ForLicenseCode(evaluation.Code), evaluation.Code, evaluation.Detail, "Licencia no válida");

        await api.TouchClientAsync(outcome.User, request.DeviceId, request.ClientVersion, null, ip, ct).ConfigureAwait(false);

        var envelope = await api.StartSessionAsync(outcome.User, pair.Value.License, device, ct).ConfigureAwait(false);
        return Results.Json(envelope);
    }

    /// <summary>
    /// Renovación con una key nueva sobre la cuenta y el equipo existentes (no crea cuenta ni sesión nueva
    /// aparte: devuelve el sobre de sesión como el resto).
    /// </summary>
    private static async Task<IResult> ActivateAsync(HttpContext context, ActivateRequest? request, ClientApi api, UserService users,
        KeyFormatService keys, LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON de la activación.");

        var keyResult = ClientApi.ValidateKey(request.Key, keys);
        if (!keyResult.Ok) return keyResult.ToHttpResult(context);

        var ip = TextRules.ClientIp(context);
        var outcome = await users.VerifyCredentialsAsync(request.UserName, request.Password, ip, ct).ConfigureAwait(false);
        if (!outcome.Ok) return ClientStatus.SessionError(context, outcome);

        var user = outcome.User!;
        var pair = await licenses.FindUserLicenseAsync(user.Id, ct).ConfigureAwait(false);
        var device = pair?.Binding.DeviceId;
        if (!string.IsNullOrWhiteSpace(request.DeviceId)) device = request.DeviceId.Trim();

        if (device is null)
            return ApiErrors.Conflict(context, "DEVICE_NOT_BOUND", "El usuario no tiene ningún equipo vinculado; usa /auth/register.");

        var renewal = await licenses.RenewAsync(user, keyResult.Value!, request.ExpiresUtc, ct).ConfigureAwait(false);
        if (!renewal.Ok) return renewal.ToHttpResult(context);

        // Tras renovar, el equipo debe quedar ligado a la licencia principal (más "ligado" no cuesta binding).
        var bind = await licenses.EnsureBindingAsync(renewal.Value.License.Id, user.Id, device, request.DeviceLabel, ip, ct).ConfigureAwait(false);
        if (!bind.Ok) return ServiceResult<LicenseView>.Fail(bind.Status, bind.Code, bind.Detail).ToHttpResult(context);

        await audit.WriteAsync(AuditActions.LicenseBound, user.Id, renewal.Value.License.Id,
            $"Renovación: {renewal.Value.AddedDays} día(s) añadidos", ip, ct).ConfigureAwait(false);

        var envelope = await api.StartSessionAsync(user, renewal.Value.License, device, ct).ConfigureAwait(false);
        return Results.Json(new { addedDays = renewal.Value.AddedDays, session = envelope });
    }

    private static async Task<IResult> ValidateAsync(HttpContext context, ValidateRequest? request, ClientApi api, UserService users,
        SessionService sessions, LicenseService licenses, LicenseRepository licenseRepository, UpdatePolicyService policy,
        DeviceRepository devices, UpdateRepository updates, AuditRepository audit, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON de validación.");
        if (string.IsNullOrWhiteSpace(request.DeviceId))
            return ApiErrors.BadRequest(context, "INVALID_DEVICE", "deviceId es obligatorio.");

        var session = await sessions.FindAsync(request.Token, renew: true, ct).ConfigureAwait(false);
        if (session is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var user = await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no es válida.");

        var ip = TextRules.ClientIp(context);
        var deviceId = request.DeviceId.Trim();
        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var version = policy.Evaluate(policyState, request.AppVersion);

        // Heartbeat: cada validación deja constancia de la versión y el SO que usa el equipo.
        await devices.RecordHeartbeatAsync(user.Id, deviceId, request.AppVersion, request.OsVersion, ct).ConfigureAwait(false);
        await api.TouchClientAsync(user, deviceId, request.AppVersion, request.OsVersion, ip, ct).ConfigureAwait(false);

        var lastHeartbeat = await devices.GetLastHeartbeatAsync(user.Id, ct).ConfigureAwait(false);
        if (lastHeartbeat is not null)
        {
            var previous = await devices.GetPreviousAppVersionAsync(deviceId, lastHeartbeat.Id, ct).ConfigureAwait(false);
            if (previous is not null && !string.Equals(previous, request.AppVersion, StringComparison.OrdinalIgnoreCase))
                await updates.AddHistoryAsync(user.Id, deviceId, previous, request.AppVersion, "UPDATED", "Actualización detectada en heartbeat", ct).ConfigureAwait(false);
        }

        var versionPayload = new
        {
            minVersion = version.MinVersion,
            blockedVersions = version.BlockedVersions,
            updateRequired = version.UpdateRequired,
            updatesEnabled = version.UpdatesEnabled,
            mandatory = version.Mandatory,
            notice = version.Notice,
            currentVersion = version.CurrentVersion,
            severity = version.Severity
        };

        if (user.IsBlocked)
        {
            await audit.WriteAsync("DEVICE_BLOCKED", user.Id, user.UserName, "Validación con cuenta bloqueada", ip, ct).ConfigureAwait(false);
            await sessions.RevokeAsync(request.Token!, ct).ConfigureAwait(false);
            return Blocked(context, "USER_BLOCKED", "La cuenta está bloqueada por el administrador.", user, null, versionPayload);
        }

        if (session.DeviceId != deviceId)
            return Blocked(context, "DEVICE_MISMATCH", "Este equipo no coincide con el de la sesión.", user, null, versionPayload);

        if (session.LicenseId is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no tiene licencia asociada.");

        var license = await licenseRepository.GetByIdAsync(session.LicenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La licencia de la sesión ya no existe.");

        var bindings = await licenses.GetActiveBindingsAsync(license.Id, ct).ConfigureAwait(false);
        var binding = bindings.FirstOrDefault(item => item.UserId == user.Id && item.DeviceId == deviceId);
        var evaluation = licenses.EvaluateLicense(license, binding, deviceId);
        var view = await licenses.ToViewAsync(license, ct).ConfigureAwait(false);

        if (!evaluation.Ok)
        {
            await audit.WriteAsync(evaluation.Code, user.Id, license.Id, evaluation.Detail, ip, ct).ConfigureAwait(false);
            await sessions.RevokeAsync(request.Token!, ct).ConfigureAwait(false);
            return Results.Json(new
            {
                ok = false,
                code = evaluation.Code,
                message = evaluation.Detail,
                user = ClientViews.ToUser(user),
                license = view,
                versionPolicy = versionPayload
            }, statusCode: StatusCodes.Status200OK);
        }

        if (version.UpdateRequired &&
            !await updates.HasRecentHistoryAsync(deviceId, "UPDATE_REQUIRED", version.Notice, TimeSpan.FromHours(1), ct).ConfigureAwait(false))
        {
            await updates.AddHistoryAsync(user.Id, deviceId, request.AppVersion, version.MinVersion, "UPDATE_REQUIRED", version.Notice, ct).ConfigureAwait(false);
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
    /// Rechazo de negocio con HTTP 200 y <c>ok:false</c>: el cliente debe mostrar el aviso y cerrar sesión
    /// local. Se usa para bloqueos administrativos y para versiones bloqueadas.
    /// </summary>
    private static IResult Blocked(HttpContext context, string code, string message, UserRecord user,
        LicenseView? license, object versionPayload) =>
        Results.Json(new
        {
            ok = false,
            code,
            message,
            user = ClientViews.ToUser(user),
            license,
            versionPolicy = versionPayload
        }, statusCode: StatusCodes.Status200OK);

    private static async Task<IResult> LogoutAsync(HttpContext context, LogoutRequest? request, SessionService sessions, AuditRepository audit, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Token))
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el token de la sesión.");

        var session = await sessions.FindAsync(request.Token, renew: false, ct).ConfigureAwait(false);
        await sessions.RevokeAsync(request.Token.Trim(), ct).ConfigureAwait(false);
        if (session is not null)
            await audit.WriteAsync(AuditActions.Logout, session.UserId, "sessions", null, TextRules.ClientIp(context), ct).ConfigureAwait(false);

        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> ReleaseDeviceAsync(HttpContext context, ReleaseDeviceRequest? request, SessionService sessions,
        UserService users, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var session = await sessions.FindAsync(request.Token, renew: false, ct).ConfigureAwait(false);
        if (session is null) return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var user = await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no es válida.");

        var device = string.IsNullOrWhiteSpace(request.DeviceId) ? session.DeviceId : request.DeviceId.Trim();
        if (device != session.DeviceId)
            return ApiErrors.Forbidden(context, "DEVICE_MISMATCH", "Solo puedes liberar el equipo de tu propia sesión.");

        var result = await users.ReleaseDeviceAsync(user, device, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (!result.Ok) return result.ToHttpResult(context);

        await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, license = result.Value });
    }
}
