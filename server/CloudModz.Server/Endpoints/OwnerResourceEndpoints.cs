using System.Globalization;
using System.Text;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

public sealed record BatchRequest(int Count, string? Plan, int? DurationDays, DateTimeOffset? ExpiresUtc, int? MaxDevices, string? Note);

public sealed record ReasonRequest(string? Reason);

public sealed record UnbindRequest(string? DeviceId);

public sealed record BindRequest(string? UserId, string? DeviceId);

public sealed record MaxDevicesRequest(int MaxDevices);

public sealed record BlockUserRequest(bool? Blocked);

public sealed record ClearLockoutRequest(string? UserId);

public sealed record PolicyRequest(string? MinVersion, IReadOnlyList<string>? BlockedVersions, bool? UpdatesEnabled, bool? Mandatory, string? Notice);

public sealed record WhitelistRequest(string? Url, string? Repository, string? Note);

public sealed record LegacyImportRequest(IReadOnlyList<LegacyImportItemDto>? Keys);

public sealed record LegacyImportItemDto(string? Code, string? Plan, string? KeyId, DateTimeOffset? ExpiresUtc, string? Note);

public sealed record ExtendLicenseRequest(int? AddDays, DateTimeOffset? ExpiresUtc, bool? Lifetime, string? Note);

public sealed record NoteRequest(string? Note);

public sealed record BulkLicenseRequest(string? Action, IReadOnlyList<string>? Ids, int? AddDays, string? Reason);

public sealed record DeviceActionRequest(string? LicenseId, string? Reason);

public sealed record ResetPasswordRequest(string? NewPassword);

public sealed record BlockVersionRequest(string? Version, bool? Blocked, string? Reason);

public sealed record PublishReleaseRequest(string? Tag, string? Name, string? Changelog, bool? Prerelease);

/// <summary>Gestión de licencias, usuarios, dispositivos, actualizaciones y GitHub con RBAC.</summary>
public static class OwnerResourceEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        var licenses = api.MapGroup("/licenses");
        licenses.MapGet("", ListLicensesAsync);
        licenses.MapGet("/export", ExportLicensesAsync);
        licenses.MapGet("/{id}/history", LicenseHistoryAsync);
        licenses.MapPost("/batch", IssueBatchAsync);
        licenses.MapPost("/import-legacy", ImportLegacyAsync);
        licenses.MapPost("/maintenance/expire", ExpireAsync);
        licenses.MapPost("/bulk", BulkAsync);
        licenses.MapPost("/{id}/suspend", SuspendAsync);
        licenses.MapPost("/{id}/activate", ActivateAsync);
        licenses.MapPost("/{id}/revoke", RevokeAsync);
        licenses.MapPost("/{id}/unbind", UnbindAsync);
        licenses.MapPost("/{id}/bind", BindAsync);
        licenses.MapPost("/{id}/max-devices", MaxDevicesAsync);
        licenses.MapPost("/{id}/extend", ExtendAsync);
        licenses.MapPost("/{id}/note", NoteAsync);

        var users = api.MapGroup("/users");
        users.MapGet("", ListUsersAsync);
        users.MapGet("/versions", UserVersionsAsync);
        users.MapGet("/{id}", UserDetailAsync);
        users.MapPost("/{id}/block", BlockAsync);
        users.MapPost("/{id}/unblock", UnblockAsync);
        users.MapPost("/{id}/suspend", SuspendUserAsync);
        users.MapPost("/{id}/reactivate", ReactivateUserAsync);
        users.MapPost("/{id}/clear-lockout", ClearLockoutAsync);
        users.MapPost("/{id}/revoke-sessions", RevokeUserSessionsAsync);
        users.MapPost("/{id}/reset-password", ResetUserPasswordAsync);
        users.MapPost("/{id}/unlink-license", UnlinkUserLicenseAsync);
        users.MapPost("/{id}/notes", AddUserNoteAsync);

        var devices = api.MapGroup("/devices");
        devices.MapGet("", ListDevicesAsync);
        devices.MapGet("/{deviceId}/history", DeviceHistoryAsync);
        devices.MapPost("/{deviceId}/block", BlockDeviceAsync);
        devices.MapPost("/{deviceId}/unblock", UnblockDeviceAsync);
        devices.MapPost("/{deviceId}/unbind", UnbindDeviceAsync);
        devices.MapPost("/{deviceId}/revoke-sessions", RevokeDeviceSessionsAsync);

        var updates = api.MapGroup("/updates");
        updates.MapGet("/policy", GetPolicyAsync);
        updates.MapPut("/policy", PutPolicyAsync);
        updates.MapGet("/history", UpdateHistoryAsync);
        updates.MapGet("/versions", UpdateVersionsAsync);
        updates.MapPost("/block", BlockVersionAsync);
        updates.MapPost("/publish", PublishReleaseAsync);

        var github = api.MapGroup("/owner/github");
        github.MapGet("/repository", RepositoryAsync);
        github.MapGet("/releases", ReleasesAsync);
        github.MapGet("/whitelist", WhitelistListAsync);
        github.MapPost("/whitelist", WhitelistAddAsync);
        github.MapDelete("/whitelist", WhitelistRemoveAsync);
    }

    // --- Licencias -----------------------------------------------------------------------------

    private static async Task<IResult> IssueBatchAsync(HttpContext context, BatchRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysGenerate, ct).ConfigureAwait(false);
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

        await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseBatchIssued, auth.Value, plan,
            $"{result.Value.Count} key(s) emitidas · durationDays={request.DurationDays} · maxDevices={maxDevices}",
            AuditCategories.Licenses, newValue: $"{result.Value.Count} keys", reason: request.Note, ct: ct).ConfigureAwait(false);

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
        AdminAccessService access, LicenseRepository repository, LicenseService licenses, IssuedKeyCache cache, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysView, ct).ConfigureAwait(false);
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

    private static async Task<IResult> ExportLicensesAsync(HttpContext context, string? search, string? status, AdminAccessService access,
        LicenseRepository repository, LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await repository.ListAsync(search, status, 1, 500, ct).ConfigureAwait(false);
        var builder = new StringBuilder();
        builder.AppendLine("id,key_mask,status,plan,max_devices,active_devices,issued_utc,expires_utc,user_name,device_id,note");
        foreach (var row in result.Items)
        {
            var view = licenses.View(row.License, row.ActiveDevices, row.UserId, row.UserName, row.DeviceId);
            string[] fields =
            [
                view.Id, view.KeyMasked, view.Status, view.Plan, view.MaxDevices.ToString(CultureInfo.InvariantCulture),
                view.ActiveDevices.ToString(CultureInfo.InvariantCulture), view.IssuedUtc ?? string.Empty,
                view.ExpiresUtc ?? string.Empty, row.UserName ?? string.Empty, row.DeviceId ?? string.Empty,
                row.License.Note ?? string.Empty
            ];
            builder.AppendLine(string.Join(",", fields.Select(Csv)));
        }

        await OwnerApi.AuditAsync(context, audit, "LICENSES_EXPORTED", auth.Value, "licenses",
            $"{result.Items.Count} licencia(s) exportadas a CSV", AuditCategories.Licenses, ct: ct).ConfigureAwait(false);
        context.Response.Headers.ContentDisposition = "attachment; filename=\"cloudmodz-licencias.csv\"";
        return Results.File(Encoding.UTF8.GetBytes(builder.ToString()), "text/csv; charset=utf-8");
    }

    private static string Csv(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\n')
            ? "\"" + value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\""
            : value;

    private static async Task<IResult> LicenseHistoryAsync(HttpContext context, string id, AdminAccessService access,
        LicenseRepository repository, UserRepository users, AuditRepository audit, LicenseService licenses, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysView, ct).ConfigureAwait(false);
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
                audit = auditEntries.Select(entry => OwnerEndpoints.MapAudit(entry)).ToArray(),
                sessions
            }
        });
    }

    private static async Task<IResult> SuspendAsync(HttpContext context, string id, ReasonRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.SuspendAsync(id, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseSuspended, auth.Value, id,
                "Licencia suspendida desde el panel", AuditCategories.Licenses, oldValue: "ACTIVE", newValue: "SUSPENDED",
                reason: request?.Reason, ct: ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ActivateAsync(HttpContext context, string id, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.ActivateStatusAsync(id, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseActivated, auth.Value, id,
                "Licencia reactivada desde el panel", AuditCategories.Licenses, oldValue: "SUSPENDED", newValue: "ACTIVE", ct: ct)
                .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> RevokeAsync(HttpContext context, string id, ReasonRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysRevoke, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.RevokeAsync(id, auth.Value.UserName, TextRules.ClientIp(context), ct, request?.Reason).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseRevoked, auth.Value, id,
                "Revocación permanente desde el panel", AuditCategories.Licenses, newValue: "REVOKED", reason: request?.Reason, ct: ct)
                .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> UnbindAsync(HttpContext context, string id, UnbindRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await licenses.UnbindAsync(id, request?.DeviceId, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseUnbound, auth.Value, id,
                string.IsNullOrWhiteSpace(request?.DeviceId) ? "Todos los vínculos liberados" : $"Equipo {request.DeviceId} liberado",
                AuditCategories.Licenses, ct: ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> BindAsync(HttpContext context, string id, BindRequest? request, AdminAccessService access,
        UserRepository users, LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        if (request is null || string.IsNullOrWhiteSpace(request.UserId))
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Indica el userId al que vincular la licencia.");

        var user = request.UserId.Contains('@', StringComparison.Ordinal)
            ? await users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(request.UserId), ct).ConfigureAwait(false)
            : await users.GetByIdAsync(request.UserId.Trim(), ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        var result = await licenses.BindToUserAsync(id, user.Id, request.DeviceId, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseBound, auth.Value, id,
                $"Licencia vinculada manualmente a {user.UserName}", AuditCategories.Licenses, newValue: user.UserName, ct: ct)
                .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> MaxDevicesAsync(HttpContext context, string id, MaxDevicesRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta maxDevices.");

        var result = await licenses.SetMaxDevicesAsync(id, request.MaxDevices, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseMaxDevicesChanged, auth.Value, id,
                $"Límite de dispositivos actualizado a {request.MaxDevices}", AuditCategories.Licenses, newValue: request.MaxDevices.ToString(CultureInfo.InvariantCulture), ct: ct)
                .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ExtendAsync(HttpContext context, string id, ExtendLicenseRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await licenses.ExtendAsync(id, request.AddDays, request.ExpiresUtc, request.Lifetime ?? false, request.Note,
            auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseExtended, auth.Value, id,
                "Vigencia de licencia actualizada", AuditCategories.Licenses, newValue: request.Lifetime == true ? "lifetime" : request.ExpiresUtc?.ToString("O") ?? $"+{request.AddDays}d",
                reason: request.Note, ct: ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> NoteAsync(HttpContext context, string id, NoteRequest? request, AdminAccessService access,
        LicenseRepository repository, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta la nota.");
        var note = request.Note?.Trim() ?? string.Empty;
        if (note.Length > 300) return ApiErrors.BadRequest(context, "NOTE_TOO_LONG", "La nota no puede superar 300 caracteres.");

        var license = await repository.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (license is null) return ApiErrors.NotFound(context, "LICENSE_NOT_FOUND", "La licencia no existe.");

        await repository.UpdateNoteAsync(id, string.IsNullOrEmpty(note) ? null : note, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseNoteChanged, auth.Value, id, "Nota de licencia actualizada",
            AuditCategories.Licenses, oldValue: license.Note, newValue: string.IsNullOrEmpty(note) ? null : note, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, note = string.IsNullOrEmpty(note) ? null : note });
    }

    private static async Task<IResult> ImportLegacyAsync(HttpContext context, LegacyImportRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysGenerate, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request?.Keys is null || request.Keys.Count == 0)
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Indica al menos una key CMZ1 en keys[].code.");

        var items = request.Keys
            .Select(item => new LegacyImportItem(item.Code, item.Plan, item.KeyId, item.ExpiresUtc, item.Note))
            .ToArray();
        var result = await licenses.ImportLegacyAsync(items, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok && result.Value is not null)
            await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseImportedLegacy, auth.Value, "licenses",
                $"Importación legacy: {result.Value.Results.Count} key(s)", AuditCategories.Licenses, ct: ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ExpireAsync(HttpContext context, AdminAccessService access, LicenseService licenses,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.KeysManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var expired = await licenses.ExpireDueAsync(ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, "LICENSES_EXPIRED_SWEEP", auth.Value, "licenses",
            $"{expired} licencia(s) marcadas como expiradas", AuditCategories.Licenses, ct: ct).ConfigureAwait(false);
        return Results.Json(new { expired });
    }

    private static async Task<IResult> BulkAsync(HttpContext context, BulkLicenseRequest? request, AdminAccessService access,
        LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        if (request?.Ids is null || request.Ids.Count == 0)
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Indica ids y action.");
        var action = (request.Action ?? string.Empty).Trim().ToLowerInvariant();
        var permission = action == "revoke" ? AdminPermissions.KeysRevoke : AdminPermissions.KeysManage;
        if (action is not ("suspend" or "activate" or "revoke" or "unbind" or "extend"))
            return ApiErrors.BadRequest(context, "INVALID_ACTION", "action debe ser suspend, activate, revoke, unbind o extend.");

        var auth = await OwnerApi.Auth(context, access, permission, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var ids = request.Ids.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()).Distinct().Take(100).ToArray();
        if (ids.Length == 0) return ApiErrors.BadRequest(context, "INVALID_BODY", "Sin ids válidos (máximo 100).");
        if (action == "extend" && request.AddDays is not (>= 1 and <= 3650))
            return ApiErrors.BadRequest(context, "INVALID_DURATION", "addDays debe estar entre 1 y 3650 para extend.");

        var ip = TextRules.ClientIp(context);
        var succeeded = 0;
        var failures = new List<object>();
        foreach (var id in ids)
        {
            ServiceResult<LicenseView> result = action switch
            {
                "suspend" => await licenses.SuspendAsync(id, auth.Value.UserName, ip, ct).ConfigureAwait(false),
                "activate" => await licenses.ActivateStatusAsync(id, auth.Value.UserName, ip, ct).ConfigureAwait(false),
                "revoke" => await licenses.RevokeAsync(id, auth.Value.UserName, ip, ct, request.Reason).ConfigureAwait(false),
                "unbind" => await licenses.UnbindAsync(id, null, auth.Value.UserName, ip, ct).ConfigureAwait(false),
                _ => await licenses.ExtendAsync(id, request.AddDays, null, false, null, auth.Value.UserName, ip, ct).ConfigureAwait(false)
            };
            if (result.Ok) succeeded++;
            else failures.Add(new { id, code = result.Code, detail = result.Detail });
        }

        await OwnerApi.AuditAsync(context, audit, AuditActions.LicenseBulkAction, auth.Value, "licenses",
            $"Acción masiva '{action}' sobre {ids.Length} licencia(s): {succeeded} correctas, {failures.Count} fallidas",
            AuditCategories.Licenses, oldValue: string.Join(",", ids.Take(20)), newValue: action, reason: request.Reason, ct: ct)
            .ConfigureAwait(false);
        return Results.Json(new { action, processed = ids.Length, succeeded, failed = failures });
    }

    // --- Usuarios ------------------------------------------------------------------------------

    private static async Task<IResult> ListUsersAsync(HttpContext context, string? search, bool? outdatedOnly, AdminAccessService access,
        UserRepository users, UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersView, ct).ConfigureAwait(false);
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
                isSuspended = item.IsSuspended,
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

    private static async Task<IResult> UserDetailAsync(HttpContext context, string id, AdminAccessService access, UserRepository users,
        LicenseService licenses, LicenseRepository licensesRepo, SessionService sessions, DeviceRepository devices,
        UpdateRepository updates, ContentRepository content, AuditRepository audit, ServerOptions options, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        var pair = await licenses.FindUserLicenseAsync(user.Id, ct).ConfigureAwait(false);
        object? licenseView = null;
        var bindings = new List<object>();
        if (pair is not null)
        {
            licenseView = await licenses.ToViewAsync(pair.Value.License, ct).ConfigureAwait(false);
            foreach (var binding in await licensesRepo.GetBindingsAsync(pair.Value.License.Id, onlyActive: false, ct: ct).ConfigureAwait(false))
            {
                var device = await devices.GetDeviceAsync(binding.DeviceId, ct).ConfigureAwait(false);
                bindings.Add(new
                {
                    id = binding.Id,
                    deviceId = binding.DeviceId,
                    deviceLabel = binding.DeviceLabel,
                    userId = binding.UserId,
                    status = binding.Status,
                    boundUtc = TimeText.FormatUtc(binding.BoundUtc),
                    lastSeenUtc = TimeText.FormatUtc(binding.LastSeenUtc),
                    appVersion = device?.AppVersion,
                    osVersion = device?.OsVersion,
                    lastIp = device?.LastIp is null ? null : TextRules.MaskIp(device.LastIp)
                });
            }
        }

        var sessionRows = (await sessions.ListForUserAsync(user.Id, ct).ConfigureAwait(false)).Select(session => new
        {
            id = session.TokenHash[..Math.Min(12, session.TokenHash.Length)],
            deviceId = session.DeviceId,
            licenseId = session.LicenseId,
            issuedUtc = TimeText.FormatUtc(session.IssuedUtc),
            expiresUtc = TimeText.FormatUtc(session.ExpiresUtc),
            lastSeenUtc = TimeText.FormatUtc(session.LastSeenUtc),
            revoked = session.Revoked,
            active = !session.Revoked && session.ExpiresUtc > options.TimeProvider.GetUtcNow()
        }).ToArray();

        var notes = (await content.ListNotesAsync("user", user.Id, ct).ConfigureAwait(false)).Select(note => new
        {
            id = note.Id,
            note = note.Note,
            createdBy = note.CreatedBy,
            createdUtc = note.CreatedUtc
        }).ToArray();

        var auditEntries = (await audit.GetForTargetAsync(user.Id, 100, ct).ConfigureAwait(false))
            .Concat(await audit.GetForTargetAsync(user.UserName, 50, ct).ConfigureAwait(false))
            .GroupBy(entry => entry.Id).Select(group => group.First())
            .OrderByDescending(entry => entry.CreatedUtc).Take(100)
            .Select(entry => OwnerEndpoints.MapAudit(entry)).ToArray();

        var incidents = (await content.ListIncidentsAsync(null, null, null, 1, 200, ct).ConfigureAwait(false)).Items
            .Where(item => item.UserId == user.Id || string.Equals(item.Username, user.UserName, StringComparison.OrdinalIgnoreCase))
            .Take(50)
            .Select(item => new
            {
                id = item.Id, kind = item.Kind, severity = item.Severity, status = item.Status, detail = item.Detail,
                createdUtc = item.CreatedUtc, ip = item.Ip is null ? null : TextRules.MaskIp(item.Ip)
            }).ToArray();

        var updateHistory = (await updates.ListHistoryAsync(300, ct).ConfigureAwait(false))
            .Where(row => row.UserId == user.Id).Take(50).ToArray();

        return Results.Json(new
        {
            user = new
            {
                id = user.Id,
                userName = user.UserName,
                isOwner = user.IsOwner,
                isBlocked = user.IsBlocked,
                isSuspended = user.IsSuspended,
                createdAtUtc = TimeText.FormatUtc(user.CreatedUtc),
                lastSeenUtc = TimeText.FormatUtc(user.LastSeenUtc),
                failedAttempts = user.FailedAttempts,
                lockoutUntil = TimeText.FormatUtc(user.LockoutUntil),
                isLockedOut = user.LockoutUntil is { } lockout && lockout > options.TimeProvider.GetUtcNow(),
                totpEnabled = user.TotpEnabled,
                legacyAccount = user.LegacyAccount
            },
            license = licenseView,
            bindings = bindings.ToArray(),
            sessions = sessionRows,
            notes,
            audit = auditEntries,
            incidents,
            updateHistory
        });
    }

    private static async Task<IResult> BlockAsync(HttpContext context, string id, AdminAccessService access, UserRepository users,
        SessionService sessions, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");
        if (user.IsOwner) return ApiErrors.Forbidden(context, "FORBIDDEN", "No se puede bloquear a un owner.");

        await users.SetBlockedAsync(user.Id, true, ct).ConfigureAwait(false);
        await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserBlocked, auth.Value, user.Id, $"Usuario {user.UserName} bloqueado",
            AuditCategories.Users, oldValue: user.IsBlocked ? "blocked" : "active", newValue: "blocked", ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, user = ClientViews.ToUser(user, blocked: true) });
    }

    private static async Task<IResult> UnblockAsync(HttpContext context, string id, AdminAccessService access, UserRepository users,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        await users.SetBlockedAsync(user.Id, false, ct).ConfigureAwait(false);
        await users.ClearFailuresAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserUnblocked, auth.Value, user.Id, $"Usuario {user.UserName} desbloqueado",
            AuditCategories.Users, oldValue: "blocked", newValue: "active", ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, user = ClientViews.ToUser(user, blocked: false) });
    }

    private static async Task<IResult> SuspendUserAsync(HttpContext context, string id, ReasonRequest? request, AdminAccessService access,
        UserRepository users, SessionService sessions, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");
        if (user.IsOwner) return ApiErrors.Forbidden(context, "FORBIDDEN", "No se puede suspender a un owner.");

        await users.SetSuspendedAsync(user.Id, true, ct).ConfigureAwait(false);
        var revoked = await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserSuspended, auth.Value, user.Id,
            $"Usuario {user.UserName} suspendido temporalmente ({revoked} sesión(es) cerradas)", AuditCategories.Users,
            oldValue: "active", newValue: "suspended", reason: request?.Reason, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> ReactivateUserAsync(HttpContext context, string id, AdminAccessService access, UserRepository users,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        await users.SetSuspendedAsync(user.Id, false, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserReactivated, auth.Value, user.Id, $"Usuario {user.UserName} reactivado",
            AuditCategories.Users, oldValue: "suspended", newValue: "active", ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> ClearLockoutAsync(HttpContext context, string id, AdminAccessService access,
        UserRepository users, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        await users.ClearFailuresAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserLockoutCleared, auth.Value, user.Id, "Bloqueo por intentos eliminado",
            AuditCategories.Users, reason: "manual", ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> RevokeUserSessionsAsync(HttpContext context, string id, AdminAccessService access,
        UserRepository users, SessionService sessions, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");

        var count = await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserSessionsRevoked, auth.Value, user.Id,
            $"{count} sesión(es) revocadas para {user.UserName}", AuditCategories.Users, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, revoked = count });
    }

    private static async Task<IResult> ResetUserPasswordAsync(HttpContext context, string id, ResetPasswordRequest? request,
        AdminAccessService access, UserRepository users, PasswordHasher hasher, SessionService sessions, AuditRepository audit,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");
        if (user.IsOwner) return ApiErrors.Forbidden(context, "FORBIDDEN", "La contraseña de un owner se cambia desde su propia cuenta.");
        var error = TextRules.ValidatePassword(request?.NewPassword);
        if (error is not null) return ApiErrors.BadRequest(context, "INVALID_PASSWORD", error);

        var hash = hasher.Hash(request!.NewPassword!);
        await users.UpdatePasswordAsync(user.Id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
        await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserPasswordReset, auth.Value, user.Id,
            $"Contraseña de {user.UserName} restablecida por administración", AuditCategories.Users, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> UnlinkUserLicenseAsync(HttpContext context, string id, AdminAccessService access,
        UserRepository users, LicenseService licenses, SessionService sessions, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");
        var pair = await licenses.FindUserLicenseAsync(user.Id, ct).ConfigureAwait(false);
        if (pair is null) return ApiErrors.NotFound(context, "LICENSE_NOT_FOUND", "El usuario no tiene licencia vinculada.");

        var result = await licenses.UnbindAsync(pair.Value.License.Id, null, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (!result.Ok) return result.ToHttpResult(context);
        await sessions.RevokeAllForUserAsync(user.Id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.UserLicenseUnlinked, auth.Value, user.Id,
            $"Licencia desvinculada de {user.UserName}", AuditCategories.Users, oldValue: pair.Value.License.Id, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private static async Task<IResult> AddUserNoteAsync(HttpContext context, string id, NoteRequest? request, AdminAccessService access,
        UserRepository users, ContentRepository content, AuditRepository audit, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var user = await users.GetByIdAsync(id, ct: ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.NotFound(context, "USER_NOT_FOUND", "El usuario no existe.");
        var note = request?.Note?.Trim() ?? string.Empty;
        if (note.Length is < 2 or > 2000)
            return ApiErrors.BadRequest(context, "INVALID_NOTE", "La nota debe tener entre 2 y 2000 caracteres.");

        var now = TimeText.FormatUtc(clock.GetUtcNow());
        await content.InsertNoteAsync(new AdminNoteRecord(Guid.NewGuid().ToString("D"), "user", user.Id, note, auth.Value.UserName, now), ct)
            .ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.AdminNoteAdded, auth.Value, user.Id, "Nota administrativa añadida al usuario",
            AuditCategories.Users, newValue: note.Length > 200 ? note[..200] + "…" : note, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> UserVersionsAsync(HttpContext context, AdminAccessService access, DeviceRepository devices,
        UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UsersView, ct).ConfigureAwait(false);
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

    // --- Dispositivos --------------------------------------------------------------------------

    private static async Task<IResult> ListDevicesAsync(HttpContext context, string? search, int? limit, AdminAccessService access,
        DeviceRepository devices, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var rows = await devices.ListDevicesAsync(search, limit ?? 200, ct).ConfigureAwait(false);
        var allBindings = await devices.ListBindingsAsync(null, 5000, ct).ConfigureAwait(false);
        var grouped = allBindings.GroupBy(item => item.DeviceId).ToDictionary(group => group.Key, group => group.ToList());

        var items = rows.Select(row =>
        {
            grouped.TryGetValue(row.DeviceId, out var deviceBindings);
            var bindings = deviceBindings ?? [];
            var blocked = row.BlockedBindings > 0;
            return new
            {
                deviceId = row.DeviceId,
                userId = row.UserId,
                userName = row.UserName,
                appVersion = row.AppVersion,
                osVersion = row.OsVersion,
                lastIp = row.LastIp is null ? null : TextRules.MaskIp(row.LastIp),
                firstSeenUtc = row.FirstSeenUtc,
                lastSeenUtc = row.LastSeenUtc,
                activeBindings = row.ActiveBindings,
                blockedBindings = row.BlockedBindings,
                activeSessions = row.ActiveSessions,
                blocked,
                bindings = bindings.Select(binding => new
                {
                    id = binding.Id,
                    licenseId = binding.LicenseId,
                    keyMasked = binding.LicenseKeyMasked,
                    licenseStatus = binding.LicenseStatus,
                    licenseExpiresUtc = binding.LicenseExpiresUtc,
                    userId = binding.UserId,
                    userName = binding.UserName,
                    status = binding.Status,
                    deviceLabel = binding.DeviceLabel,
                    boundUtc = binding.BoundUtc,
                    lastSeenUtc = binding.LastSeenUtc
                }).ToArray()
            };
        }).ToArray();

        return Results.Json(new
        {
            total = items.Length,
            items,
            blockedDevices = items.Count(item => item.blocked),
            totalBindings = allBindings.Count(binding => binding.Status != "RELEASED")
        });
    }

    private static async Task<IResult> DeviceHistoryAsync(HttpContext context, string deviceId, AdminAccessService access,
        DeviceRepository devices, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var device = await devices.GetDeviceAsync(deviceId, ct).ConfigureAwait(false);
        if (device is null) return ApiErrors.NotFound(context, "DEVICE_NOT_FOUND", "El dispositivo no existe.");
        var bindings = await devices.ListBindingsAsync(deviceId, 200, ct).ConfigureAwait(false);
        var sessions = await devices.ListSessionsForDeviceAsync(deviceId, ct).ConfigureAwait(false);
        return Results.Json(new
        {
            device = new
            {
                deviceId = device.DeviceId,
                userId = device.UserId,
                userName = device.UserName,
                appVersion = device.AppVersion,
                osVersion = device.OsVersion,
                lastIp = device.LastIp is null ? null : TextRules.MaskIp(device.LastIp),
                firstSeenUtc = device.FirstSeenUtc,
                lastSeenUtc = device.LastSeenUtc,
                activeBindings = device.ActiveBindings,
                blockedBindings = device.BlockedBindings,
                activeSessions = device.ActiveSessions
            },
            bindings = bindings.Select(binding => new
            {
                id = binding.Id,
                licenseId = binding.LicenseId,
                keyMasked = binding.LicenseKeyMasked,
                licenseStatus = binding.LicenseStatus,
                licenseExpiresUtc = binding.LicenseExpiresUtc,
                userId = binding.UserId,
                userName = binding.UserName,
                status = binding.Status,
                deviceLabel = binding.DeviceLabel,
                boundUtc = binding.BoundUtc,
                lastSeenUtc = binding.LastSeenUtc
            }).ToArray(),
            sessions
        });
    }

    private static async Task<IResult> BlockDeviceAsync(HttpContext context, string deviceId, DeviceActionRequest? request,
        AdminAccessService access, DeviceRepository devices, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var device = await devices.GetDeviceAsync(deviceId, ct).ConfigureAwait(false);
        if (device is null) return ApiErrors.NotFound(context, "DEVICE_NOT_FOUND", "El dispositivo no existe.");

        var changed = await devices.UpdateDeviceBindingsStatusAsync(deviceId, request?.LicenseId, "ACTIVE", "BLOCKED", ct).ConfigureAwait(false);
        if (changed == 0) return ApiErrors.Conflict(context, "NO_ACTIVE_BINDINGS", "El equipo no tiene vínculos activos que bloquear.");
        var revoked = await devices.RevokeSessionsForDeviceAsync(deviceId, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.DeviceBindingBlocked, auth.Value, deviceId,
            $"{changed} vínculo(s) bloqueado(s); {revoked} sesión(es) cerradas", AuditCategories.Devices,
            oldValue: "ACTIVE", newValue: "BLOCKED", reason: request?.Reason, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, changed, revokedSessions = revoked });
    }

    private static async Task<IResult> UnblockDeviceAsync(HttpContext context, string deviceId, DeviceActionRequest? request,
        AdminAccessService access, DeviceRepository devices, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var device = await devices.GetDeviceAsync(deviceId, ct).ConfigureAwait(false);
        if (device is null) return ApiErrors.NotFound(context, "DEVICE_NOT_FOUND", "El dispositivo no existe.");

        var changed = await devices.UpdateDeviceBindingsStatusAsync(deviceId, request?.LicenseId, "BLOCKED", "ACTIVE", ct).ConfigureAwait(false);
        if (changed == 0) return ApiErrors.Conflict(context, "NO_BLOCKED_BINDINGS", "El equipo no tiene vínculos bloqueados que reactivar.");
        await OwnerApi.AuditAsync(context, audit, AuditActions.DeviceBindingUnblocked, auth.Value, deviceId,
            $"{changed} vínculo(s) reactivado(s)", AuditCategories.Devices, oldValue: "BLOCKED", newValue: "ACTIVE",
            reason: request?.Reason, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, changed });
    }

    private static async Task<IResult> UnbindDeviceAsync(HttpContext context, string deviceId, DeviceActionRequest? request,
        AdminAccessService access, DeviceRepository devices, LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var device = await devices.GetDeviceAsync(deviceId, ct).ConfigureAwait(false);
        if (device is null) return ApiErrors.NotFound(context, "DEVICE_NOT_FOUND", "El dispositivo no existe.");

        var released = 0;
        var failures = new List<object>();
        if (!string.IsNullOrWhiteSpace(request?.LicenseId))
        {
            var result = await licenses.UnbindAsync(request.LicenseId.Trim(), deviceId, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
            if (result.Ok) released = 1; else failures.Add(new { licenseId = request.LicenseId, code = result.Code, detail = result.Detail });
        }
        else
        {
            var bindings = await devices.ListBindingsAsync(deviceId, 200, ct).ConfigureAwait(false);
            foreach (var licenseId in bindings.Where(item => item.Status != "RELEASED").Select(item => item.LicenseId).Distinct())
            {
                var result = await licenses.UnbindAsync(licenseId, deviceId, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
                if (result.Ok) released++; else failures.Add(new { licenseId, code = result.Code, detail = result.Detail });
            }
        }

        var revoked = await devices.RevokeSessionsForDeviceAsync(deviceId, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.DeviceUnbound, auth.Value, deviceId,
            $"{released} vínculo(s) liberado(s); {revoked} sesión(es) cerradas", AuditCategories.Devices, reason: request?.Reason, ct: ct)
            .ConfigureAwait(false);
        return Results.Json(new { ok = failures.Count == 0, released, revokedSessions = revoked, failed = failures });
    }

    private static async Task<IResult> RevokeDeviceSessionsAsync(HttpContext context, string deviceId, AdminAccessService access,
        DeviceRepository devices, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var device = await devices.GetDeviceAsync(deviceId, ct).ConfigureAwait(false);
        if (device is null) return ApiErrors.NotFound(context, "DEVICE_NOT_FOUND", "El dispositivo no existe.");
        var revoked = await devices.RevokeSessionsForDeviceAsync(deviceId, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.DeviceSessionsRevoked, auth.Value, deviceId,
            $"{revoked} sesión(es) revocadas para el equipo", AuditCategories.Devices, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, revoked });
    }

    // --- Actualizaciones y GitHub -----------------------------------------------------------------

    private static async Task<IResult> GetPolicyAsync(HttpContext context, AdminAccessService access, UpdatePolicyService policy,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        return Results.Json(await policy.GetAsync(ct).ConfigureAwait(false));
    }

    private static async Task<IResult> PutPolicyAsync(HttpContext context, PolicyRequest? request, AdminAccessService access,
        UpdatePolicyService policy, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var before = await policy.GetAsync(ct).ConfigureAwait(false);
        var result = await policy.UpdateAsync(request.MinVersion, request.BlockedVersions, request.UpdatesEnabled ?? true,
            request.Mandatory ?? false, request.Notice, auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (result.Ok)
            await OwnerApi.AuditAsync(context, audit, AuditActions.UpdatePolicyChanged, auth.Value, "update_policy",
                "Política de actualizaciones modificada", AuditCategories.Updates,
                oldValue: $"{before.MinVersion}|{string.Join(',', before.BlockedVersions)}|{before.UpdatesEnabled}",
                newValue: $"{request.MinVersion}|{string.Join(',', request.BlockedVersions ?? [])}|{request.UpdatesEnabled ?? true}",
                reason: request.Notice, ct: ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> UpdateHistoryAsync(HttpContext context, int? limit, AdminAccessService access,
        UpdateRepository updates, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var rows = await updates.ListHistoryAsync(limit ?? 200, ct).ConfigureAwait(false);
        return Results.Json(new { items = rows });
    }

    private static async Task<IResult> UpdateVersionsAsync(HttpContext context, AdminAccessService access, UpdatePolicyService policy,
        AnalyticsRepository analytics, UpdateRepository updates, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var state = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var blocked = await updates.ListBlockedVersionsAsync(ct).ConfigureAwait(false);
        var distribution = await analytics.VersionDistributionAsync(ct).ConfigureAwait(false);
        var versions = distribution.Select(item => new
        {
            version = item.Name,
            devices = item.Value,
            blocked = blocked.Any(value => value.Equals(item.Name, StringComparison.OrdinalIgnoreCase)),
            minimum = state.MinVersion is not null && SemVer.CompareStrings(item.Name, state.MinVersion) >= 0
        }).ToArray();

        return Results.Json(new
        {
            minVersion = state.MinVersion,
            updatesEnabled = state.UpdatesEnabled,
            mandatory = state.Mandatory,
            notice = state.Notice,
            blockedVersions = blocked,
            versions
        });
    }

    private static async Task<IResult> BlockVersionAsync(HttpContext context, BlockVersionRequest? request, AdminAccessService access,
        UpdatePolicyService policy, UpdateRepository updates, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null || string.IsNullOrWhiteSpace(request.Version))
            return ApiErrors.BadRequest(context, "INVALID_VERSION", "Indica version.");
        var version = request.Version.Trim();
        if (version.Length > 32 || !System.Text.RegularExpressions.Regex.IsMatch(version, @"^\d+\.\d+\.\d+([\-+][0-9A-Za-z.\-]+)?$"))
            return ApiErrors.BadRequest(context, "INVALID_VERSION", "La versión debe tener formato SemVer, por ejemplo 1.2.0.");

        var state = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var blocked = (await updates.ListBlockedVersionsAsync(ct).ConfigureAwait(false)).ToList();
        var block = request.Blocked ?? true;
        if (block && !blocked.Contains(version, StringComparer.OrdinalIgnoreCase)) blocked.Add(version);
        if (!block) blocked.RemoveAll(item => item.Equals(version, StringComparison.OrdinalIgnoreCase));

        var result = await policy.UpdateAsync(state.MinVersion, blocked, state.UpdatesEnabled, state.Mandatory, state.Notice,
            auth.Value.UserName, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (!result.Ok) return result.ToHttpResult(context);

        await OwnerApi.AuditAsync(context, audit, AuditActions.UpdatePolicyChanged, auth.Value, "update_policy",
            block ? $"Versión {version} bloqueada" : $"Versión {version} desbloqueada", AuditCategories.Updates,
            oldValue: block ? "allowed" : "blocked", newValue: block ? "blocked" : "allowed", reason: request.Reason, ct: ct)
            .ConfigureAwait(false);
        return Results.Json(new { ok = true, blockedVersions = blocked });
    }

    private static async Task<IResult> PublishReleaseAsync(HttpContext context, PublishReleaseRequest? request, AdminAccessService access,
        GitHubService gitHub, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await gitHub.CreateReleaseAsync(null, request.Tag, request.Name, request.Changelog, request.Prerelease ?? false,
            auth.Value.UserName, TextRules.ClientIp(context), context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> RepositoryAsync(HttpContext context, string? url, AdminAccessService access, GitHubService gitHub,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await gitHub.GetRepositoryAsync(string.IsNullOrWhiteSpace(url) ? "https://github.com/" + ServerOptions.OfficialRepository : url, ct)
            .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ReleasesAsync(HttpContext context, string? url, string? currentVersion, AdminAccessService access,
        GitHubService gitHub, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await gitHub.GetReleasesAsync(string.IsNullOrWhiteSpace(url) ? "https://github.com/" + ServerOptions.OfficialRepository : url,
            currentVersion, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> WhitelistListAsync(HttpContext context, AdminAccessService access, UpdateRepository updates,
        ServerOptions options, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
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

    private static async Task<IResult> WhitelistAddAsync(HttpContext context, WhitelistRequest? request, AdminAccessService access,
        GitHubService gitHub, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var url = request?.Url ?? (request?.Repository is { } repo ? "https://github.com/" + repo : null);
        if (string.IsNullOrWhiteSpace(url))
            return ApiErrors.BadRequest(context, "INVALID_GITHUB_URL", "Indica la URL del repositorio.");

        var result = await gitHub.AddToWhitelistAsync(url, auth.Value.UserName, request?.Note, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> WhitelistRemoveAsync(HttpContext context, string? url, AdminAccessService access,
        GitHubService gitHub, UpdateRepository updates, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        if (!GitHubService.TryNormalize(url, out var repoOwner, out var repo, out var error))
            return ApiErrors.BadRequest(context, "INVALID_GITHUB_URL", error);

        if (GitHubService.IsOfficial(repoOwner, repo))
            return ApiErrors.BadRequest(context, "OFFICIAL_REPOSITORY_FIXED", "El repositorio oficial está siempre en la whitelist y no se puede quitar.");

        await updates.RemoveWhitelistAsync($"{repoOwner}/{repo}", ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, "GITHUB_WHITELIST_REMOVED", auth.Value, $"{repoOwner}/{repo}",
            "Repositorio eliminado de la whitelist", AuditCategories.Updates, oldValue: $"{repoOwner}/{repo}", ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, repository = $"{repoOwner}/{repo}" });
    }
}
