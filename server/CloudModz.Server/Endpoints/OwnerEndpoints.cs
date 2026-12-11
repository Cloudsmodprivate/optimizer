using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

public sealed record OwnerLoginRequest(string? UserName, string? Password);

public sealed record BatchRequest(int Count, string? Plan, int? DurationDays, DateTimeOffset? ExpiresUtc, int? MaxDevices, string? Note);

public sealed record SuspendRevokeRequest { }

public sealed record UnbindRequest(string? DeviceId);

public sealed record BindRequest(string? UserId, string? DeviceId);

public sealed record MaxDevicesRequest(int MaxDevices);

public sealed record BlockUserRequest(bool? Blocked);

public sealed record ClearLockoutRequest(string? UserId);

public sealed record PolicyRequest(string? MinVersion, IReadOnlyList<string>? BlockedVersions, bool? UpdatesEnabled, bool? Mandatory, string? Notice);

public sealed record WhitelistRequest(string? Url, string? Repository, string? Note);

public sealed record LegacyImportRequest(IReadOnlyList<LegacyImportItemDto>? Keys);

public sealed record LegacyImportItemDto(string? Code, string? Plan, string? KeyId, DateTimeOffset? ExpiresUtc, string? Note);

/// <summary>
/// Endpoints del owner. Todos, salvo el acceso inicial, exigen <c>Authorization: Bearer &lt;token&gt;</c> de una
/// sesión cuyo usuario tenga <c>is_owner = 1</c> (401 sin token válido, 403 con token de no owner).
/// </summary>
public static class OwnerEndpoints
{
    public static void MapOwnerEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Owner").RequireRateLimiting(RateLimitPolicies.Owner);

        api.MapPost("/auth/owner-login", OwnerLoginAsync).AllowAnonymous();

        var licenses = api.MapGroup("/licenses");
        licenses.MapPost("/batch", IssueBatchAsync);
        licenses.MapGet("", ListLicensesAsync);
        licenses.MapGet("/{id}/history", LicenseHistoryAsync);
        licenses.MapPost("/{id}/suspend", SuspendAsync);
        licenses.MapPost("/{id}/activate", ActivateAsync);
        licenses.MapPost("/{id}/revoke", RevokeAsync);
        licenses.MapPost("/{id}/unbind", UnbindAsync);
        licenses.MapPost("/{id}/bind", BindAsync);
        licenses.MapPost("/{id}/max-devices", MaxDevicesAsync);
        licenses.MapPost("/import-legacy", ImportLegacyAsync);
        licenses.MapPost("/maintenance/expire", ExpireAsync);

        var users = api.MapGroup("/users");
        users.MapGet("", ListUsersAsync);
        users.MapPost("/{id}/block", BlockAsync);
        users.MapPost("/{id}/unblock", UnblockAsync);
        users.MapPost("/{id}/clear-lockout", ClearLockoutAsync);
        users.MapGet("/versions", UserVersionsAsync);

        var updates = api.MapGroup("/updates");
        updates.MapGet("/policy", GetPolicyAsync);
        updates.MapPut("/policy", PutPolicyAsync);
        updates.MapGet("/history", UpdateHistoryAsync);

        // Rutas del owner bajo /owner/github para no colisionar con el proxy público que consume el
        // cliente (`GET /api/v1/github/releases`).
        var github = api.MapGroup("/owner/github");
        github.MapGet("/repository", RepositoryAsync);
        github.MapGet("/releases", ReleasesAsync);
        github.MapGet("/whitelist", WhitelistListAsync);
        github.MapPost("/whitelist", WhitelistAddAsync);
        github.MapDelete("/whitelist", WhitelistRemoveAsync);

        api.MapGet("/audit", AuditListAsync);
        api.MapGet("/applications", ApplicationsAsync);
        api.MapGet("/heartbeats", HeartbeatsAsync);
    }

    private static async Task<ServiceResult<UserRecord>> AuthorizeAsync(HttpContext context, OwnerAuthService owner, CancellationToken ct) =>
        await owner.AuthorizeAsync(context, ct).ConfigureAwait(false);

    private static async Task<IResult> OwnerLoginAsync(HttpContext context, OwnerLoginRequest? request, UserService users,
        OwnerAuthService owner, SessionService sessions, UserRepository usersRepo, ServerOptions options, CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        // Prueba de acceso para los tests de integración (solo Development): evita agotar el límite de intentos.
        var isTestLogin = options.OwnerLoginProof is { } proof
            && options.IsDevelopment
            && options.OwnerUserName is { } ownerName
            && string.Equals(request.UserName?.Trim(), ownerName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(request.Password, proof, StringComparison.Ordinal);

        var outcome = isTestLogin
            ? await users.VerifyOwnerProofAsync(options.OwnerUserName!, TextRules.ClientIp(context), ct).ConfigureAwait(false)
            : await users.LoginAsync(request.UserName, request.Password, TextRules.ClientIp(context), null, null, ct).ConfigureAwait(false);
        if (!outcome.Ok) return ClientStatus.SessionError(context, outcome);

        if (!outcome.User!.IsOwner)
            return ApiErrors.Forbidden(context, "FORBIDDEN", "Esta cuenta no tiene permisos de owner.");

        var session = await sessions.CreateAsync(outcome.User.Id, null, "admin-panel", ct).ConfigureAwait(false);
        var user = await usersRepo.GetByIdAsync(outcome.User.Id, ct: ct).ConfigureAwait(false) ?? outcome.User;
        _ = owner;
        return Results.Json(new
        {
            token = session.Token,
            expiresUtc = TimeText.FormatUtc(session.Record.ExpiresUtc),
            user = ClientViews.ToUser(user),
            owner = true
        });
    }

    // --- Licencias -----------------------------------------------------------------------------

    private static async Task<IResult> IssueBatchAsync(HttpContext context, BatchRequest? request, OwnerAuthService owner,
        LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        if (request.Count is < 1 or > 100)
            return ApiErrors.BadRequest(context, "INVALID_COUNT", "count debe estar entre 1 y 100.");

        var maxDevices = request.MaxDevices ?? 1;
        if (maxDevices is < 1 or > 10)
            return ApiErrors.BadRequest(context, "INVALID_MAX_DEVICES", "maxDevices debe estar entre 1 y 10.");

        var plan = string.IsNullOrWhiteSpace(request.Plan)
            ? request.ExpiresUtc.HasValue || request.DurationDays.HasValue ? LicenseService.PlanNames.Custom : LicenseService.PlanNames.Lifetime
            : LicenseService.PlanNames.Normalize(request.Plan);
        if (plan.Length == 0)
            return ApiErrors.BadRequest(context, "INVALID_PLAN", "plan debe ser LIFETIME, WEEKLY o CUSTOM.");

        if (request.DurationDays is <= 0)
            return ApiErrors.BadRequest(context, "INVALID_DURATION", "durationDays debe ser mayor que 0.");
        if (request.DurationDays is > 3650)
            return ApiErrors.BadRequest(context, "INVALID_DURATION", "durationDays no puede superar 3650 días.");
        if (request.ExpiresUtc is { } expires && expires <= DateTimeOffset.UtcNow)
            return ApiErrors.BadRequest(context, "INVALID_EXPIRY", "expiresUtc debe estar en el futuro.");

        var result = await licenses.IssueBatchAsync(request.Count, plan, request.DurationDays, request.ExpiresUtc, maxDevices,
            request.Note, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (!result.Ok || result.Value is null) return result.ToHttpResult(context);

        return Results.Json(new
        {
            count = result.Value.Count,
            plan,
            maxDevices,
            durationDays = request.DurationDays,
            expiresUtc = TimeText.FormatUtc(request.ExpiresUtc ?? (request.DurationDays is { } days ? DateTimeOffset.UtcNow.AddDays(days) : null)),
            keys = result.Value.Select(item => new { key = item.Key, license = item.License }).ToArray(),
            notice = "Guarda estas keys: no se vuelven a mostrar completas."
        }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> ListLicensesAsync(HttpContext context, string? search, string? status, int? page, int? pageSize,
        OwnerAuthService owner, LicenseRepository repository, LicenseService licenses, IssuedKeyCache cache, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var expiryCount = await licenses.ExpireDueAsync(ct).ConfigureAwait(false);
        var result = await repository.ListAsync(search, status, page ?? 1, pageSize ?? 25, ct).ConfigureAwait(false);
        var recent = cache.Snapshot();

        var items = result.Items.Select(row =>
        {
            var view = licenses.View(row.License, row.ActiveDevices, row.UserId, row.UserName, row.DeviceId);
            return new
            {
                license = view,
                keyHint = recent.TryGetValue(row.License.Id, out var key) ? key : null
            };
        }).ToArray();

        return Results.Json(new
        {
            page = result.Page,
            pageSize = result.PageSize,
            total = result.Total,
            expiredNow = expiryCount,
            items
        });
    }

    private static async Task<IResult> LicenseHistoryAsync(HttpContext context, string id, OwnerAuthService owner,
        LicenseRepository repository, UserRepository users, AuditRepository audit, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var license = await repository.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (license is null) return ApiErrors.NotFound(context, "LICENSE_NOT_FOUND", "La licencia no existe.");

        var bindings = await repository.GetBindingsAsync(license.Id, onlyActive: false, ct: ct).ConfigureAwait(false);
        var auditEntries = await audit.GetForTargetAsync(license.Id, 500, ct).ConfigureAwait(false);
        var sessions = await repository.CountSessionsAsync(license.Id, ct).ConfigureAwait(false);

        var bindingRows = new List<object>();
        foreach (var binding in bindings)
        {
            var user = await users.GetByIdAsync(binding.UserId, ct: ct).ConfigureAwait(false);
            bindingRows.Add(new
            {
                id = binding.Id,
                userId = binding.UserId,
                userName = user?.UserName,
                deviceId = binding.DeviceId,
                deviceLabel = binding.DeviceLabel,
                status = binding.Status,
                boundUtc = TimeText.FormatUtc(binding.BoundUtc),
                lastSeenUtc = TimeText.FormatUtc(binding.LastSeenUtc)
            });
        }

        return Results.Json(new
        {
            license = await licenses.ToViewAsync(license, ct).ConfigureAwait(false),
            history = new
            {
                bindings = bindingRows,
                audit = auditEntries.Select(entry => new
                {
                    id = entry.Id,
                    actor = entry.Actor,
                    action = entry.Action,
                    createdUtc = TimeText.FormatUtc(entry.CreatedUtc),
                    detail = entry.Detail,
                    ip = entry.Ip is null ? null : TextRules.MaskIp(entry.Ip)
                }).ToArray(),
                sessions = sessions
            }
        });
    }

    private static async Task<IResult> SuspendAsync(HttpContext context, string id, OwnerAuthService owner, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.SuspendAsync(id, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ActivateAsync(HttpContext context, string id, OwnerAuthService owner, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.ActivateStatusAsync(id, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> RevokeAsync(HttpContext context, string id, OwnerAuthService owner, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.RevokeAsync(id, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> UnbindAsync(HttpContext context, string id, UnbindRequest? request, OwnerAuthService owner,
        LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.UnbindAsync(id, request?.DeviceId, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> BindAsync(HttpContext context, string id, BindRequest? request, OwnerAuthService owner,
        UserRepository users, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        if (request is null || string.IsNullOrWhiteSpace(request.UserId))
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Indica el userId al que vincular la licencia.");

        var user = request.UserId.Contains('@', StringComparison.Ordinal)
            ? await users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(request.UserId), ct).ConfigureAwait(false)
            : await users.GetByIdAsync(request.UserId.Trim(), ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        var result = await licenses.BindToUserAsync(id, user.Id, request.DeviceId, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> MaxDevicesAsync(HttpContext context, string id, MaxDevicesRequest? request, OwnerAuthService owner,
        LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta maxDevices.");

        var result = await licenses.SetMaxDevicesAsync(id, request.MaxDevices, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ImportLegacyAsync(HttpContext context, LegacyImportRequest? request, OwnerAuthService owner,
        LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request?.Keys is null || request.Keys.Count == 0)
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Indica al menos una key CMZ1 en keys[].code.");

        var items = request.Keys
            .Select(item => new LegacyImportItem(item.Code, item.Plan, item.KeyId, item.ExpiresUtc, item.Note))
            .ToArray();
        var result = await licenses.ImportLegacyAsync(items, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ExpireAsync(HttpContext context, OwnerAuthService owner, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var expired = await licenses.ExpireDueAsync(ct).ConfigureAwait(false);
        return Results.Json(new { expired });
    }

    // --- Usuarios ------------------------------------------------------------------------------

    private static async Task<IResult> ListUsersAsync(HttpContext context, string? search, bool? outdatedOnly, OwnerAuthService owner,
        UserRepository users, UpdatePolicyService policy, LicenseService licenses, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var minimum = policyState.MinVersion ?? string.Empty;
        var list = await users.ListAsync(search, outdatedOnly ?? false, minimum, ct).ConfigureAwait(false);

        return Results.Json(new
        {
            minVersion = policyState.MinVersion,
            total = list.Count,
            outdated = list.Count(item => !item.UpToDate),
            items = list.Select(item => new
            {
                id = item.Id,
                userName = item.UserName,
                isOwner = item.IsOwner,
                isBlocked = item.IsBlocked,
                createdAtUtc = item.CreatedUtc,
                lastSeenUtc = item.LastSeenUtc,
                failedAttempts = item.FailedAttempts,
                lockoutUntil = item.LockoutUntil,
                license = item.LicenseId is null ? null : new
                {
                    id = item.LicenseId,
                    keyMasked = item.LicenseKeyMasked,
                    status = item.LicenseStatus,
                    expiresUtc = item.LicenseExpiresUtc
                },
                deviceCount = item.DeviceCount,
                maxDevices = item.MaxDevices,
                devices = item.Devices,
                appVersion = item.LastAppVersion,
                osVersion = item.LastOsVersion,
                lastHeartbeatUtc = item.LastHeartbeatUtc,
                isUpToDate = item.UpToDate
            }).ToArray()
        });
    }

    private static async Task<IResult> BlockAsync(HttpContext context, string id, OwnerAuthService owner, UserRepository users,
        SessionService sessions, AuditRepository audit, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");
        if (user.IsOwner) return ApiErrors.Forbidden(context, "FORBIDDEN", "No se puede bloquear a un owner.");

        await users.SetBlockedAsync(user.Id, true, ct).ConfigureAwait(false);
        await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        await audit.WriteAsync(AuditActions.UserBlocked, auth.Value.UserName, user.Id, $"Usuario {user.UserName} bloqueado", TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, user = ClientViews.ToUser(user, blocked: true) });
    }

    private static async Task<IResult> UnblockAsync(HttpContext context, string id, OwnerAuthService owner, UserRepository users,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        await users.SetBlockedAsync(user.Id, false, ct).ConfigureAwait(false);
        await users.ClearFailuresAsync(user.Id, ct).ConfigureAwait(false);
        await audit.WriteAsync(AuditActions.UserUnblocked, auth.Value.UserName, user.Id, $"Usuario {user.UserName} desbloqueado", TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, user = ClientViews.ToUser(user, blocked: false) });
    }

    private static async Task<IResult> ClearLockoutAsync(HttpContext context, string id, OwnerAuthService owner, UserRepository users,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        await users.ClearFailuresAsync(user.Id, ct).ConfigureAwait(false);
        await audit.WriteAsync(AuditActions.UserLockoutCleared, auth.Value.UserName, user.Id, "Bloqueo por intentos eliminado", TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> UserVersionsAsync(HttpContext context, OwnerAuthService owner, DeviceRepository devices,
        UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var rows = await devices.ListUserVersionsAsync(ct).ConfigureAwait(false);
        var items = rows.Select(row =>
        {
            var upToDate = row.AppVersion is not null && policyState.MinVersion is not null &&
                SemVer.CompareStrings(row.AppVersion, policyState.MinVersion) >= 0;
            return new
            {
                userId = row.UserId,
                userName = row.UserName,
                appVersion = row.AppVersion,
                osVersion = row.OsVersion,
                lastHeartbeatUtc = row.LastHeartbeatUtc,
                deviceId = row.DeviceId,
                lastIp = row.LastIp is null ? null : TextRules.MaskIp(row.LastIp),
                firstSeenUtc = row.FirstSeenUtc,
                isUpToDate = upToDate
            };
        }).ToArray();

        return Results.Json(new { minVersion = policyState.MinVersion, items });
    }

    // --- Actualizaciones -----------------------------------------------------------------------

    private static async Task<IResult> GetPolicyAsync(HttpContext context, OwnerAuthService owner, UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        return Results.Json(await policy.GetAsync(ct).ConfigureAwait(false));
    }

    private static async Task<IResult> PutPolicyAsync(HttpContext context, PolicyRequest? request, OwnerAuthService owner,
        UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await policy.UpdateAsync(request.MinVersion, request.BlockedVersions, request.UpdatesEnabled ?? true,
            request.Mandatory ?? false, request.Notice, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> UpdateHistoryAsync(HttpContext context, int? limit, OwnerAuthService owner,
        UpdateRepository updates, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var rows = await updates.ListHistoryAsync(limit ?? 200, ct).ConfigureAwait(false);
        return Results.Json(new { items = rows });
    }

    // --- GitHub --------------------------------------------------------------------------------

    private static async Task<IResult> RepositoryAsync(HttpContext context, string? url, OwnerAuthService owner, GitHubService gitHub, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await gitHub.GetRepositoryAsync(string.IsNullOrWhiteSpace(url) ? "https://github.com/" + ServerOptions.OfficialRepository : url, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ReleasesAsync(HttpContext context, string? url, string? currentVersion, OwnerAuthService owner,
        GitHubService gitHub, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await gitHub.GetReleasesAsync(string.IsNullOrWhiteSpace(url) ? "https://github.com/" + ServerOptions.OfficialRepository : url,
            currentVersion, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> WhitelistListAsync(HttpContext context, OwnerAuthService owner, UpdateRepository updates,
        ServerOptions options, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var entries = await updates.ListWhitelistAsync(ct).ConfigureAwait(false);
        return Results.Json(new
        {
            official = ServerOptions.OfficialRepository,
            configured = options.GitHubRepositoryWhitelist,
            items = entries.Select(entry => new
            {
                repository = entry.Repository,
                addedUtc = entry.AddedUtc,
                addedBy = entry.AddedBy,
                note = entry.Note,
                removable = !entry.Repository.Equals(ServerOptions.OfficialRepository, StringComparison.OrdinalIgnoreCase)
            }).ToArray(),
            canRemove = true
        });
    }

    private static async Task<IResult> WhitelistAddAsync(HttpContext context, WhitelistRequest? request, OwnerAuthService owner,
        GitHubService gitHub, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var url = request?.Url ?? (request?.Repository is { } repo ? "https://github.com/" + repo : null);
        if (string.IsNullOrWhiteSpace(url))
            return ApiErrors.BadRequest(context, "INVALID_GITHUB_URL", "Indica la URL del repositorio.");

        var result = await gitHub.AddToWhitelistAsync(url, auth.Value.UserName, request?.Note, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    /// <summary>Quita un repositorio de la whitelist; el repositorio oficial no se puede eliminar.</summary>
    private static async Task<IResult> WhitelistRemoveAsync(HttpContext context, string? url, OwnerAuthService owner,
        GitHubService gitHub, UpdateRepository updates, AuditRepository audit, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        if (!GitHubService.TryNormalize(url, out var repoOwner, out var repo, out var error))
            return ApiErrors.BadRequest(context, "INVALID_GITHUB_URL", error);

        if (GitHubService.IsOfficial(repoOwner, repo))
            return ApiErrors.BadRequest(context, "OFFICIAL_REPOSITORY_FIXED", "El repositorio oficial está siempre en la whitelist y no se puede quitar.");

        await updates.RemoveWhitelistAsync($"{repoOwner}/{repo}", ct).ConfigureAwait(false);
        await audit.WriteAsync("GITHUB_WHITELIST_REMOVED", auth.Value.UserName, $"{repoOwner}/{repo}", null, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, repository = $"{repoOwner}/{repo}" });
    }

    // --- Diagnóstico ---------------------------------------------------------------------------

    private static async Task<IResult> AuditListAsync(HttpContext context, int? limit, string? action, OwnerAuthService owner,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var entries = await audit.ListAsync(limit ?? 200, action, ct).ConfigureAwait(false);
        return Results.Json(new
        {
            items = entries.Select(entry => new
            {
                id = entry.Id,
                actor = entry.Actor,
                action = entry.Action,
                target = entry.Target,
                createdUtc = TimeText.FormatUtc(entry.CreatedUtc),
                detail = entry.Detail,
                ip = entry.Ip is null ? null : TextRules.MaskIp(entry.Ip)
            }).ToArray()
        });
    }

    private static async Task<IResult> ApplicationsAsync(HttpContext context, OwnerAuthService owner, UpdateRepository updates,
        UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var versions = await updates.ListBlockedVersionsAsync(ct).ConfigureAwait(false);
        return Results.Json(new
        {
            serverVersion = ServerOptions.ServerVersion,
            blockedVersions = versions,
            policy = await policy.GetAsync(ct).ConfigureAwait(false)
        });
    }

    private static async Task<IResult> HeartbeatsAsync(HttpContext context, int? limit, OwnerAuthService owner,
        DeviceRepository devices, CancellationToken ct)
    {
        var auth = await AuthorizeAsync(context, owner, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var rows = await devices.ListHeartbeatsAsync(limit ?? 200, ct).ConfigureAwait(false);
        return Results.Json(new
        {
            items = rows.Select(row => new
            {
                id = row.Id,
                userId = row.UserId,
                userName = row.UserName,
                deviceId = row.DeviceId,
                appVersion = row.AppVersion,
                osVersion = row.OsVersion,
                createdUtc = row.CreatedUtc
            }).ToArray()
        });
    }
}
