using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

public sealed record OwnerLoginRequest(string? UserName, string? Password, string? TotpCode = null);

public sealed record StaffLoginRequest(string? UserName, string? Password, string? TotpCode = null);

public sealed record AuditQueryRequest(string? Search, string? Category, string? Action, string? Actor, string? Result,
    string? From, string? To, int? Page, int? PageSize);

/// <summary>Utilidades compartidas por los endpoints del Owner Control Center.</summary>
public static class OwnerApi
{
    public static Task<ServiceResult<AdminPrincipal>> Auth(HttpContext context, AdminAccessService access, string? permission, CancellationToken ct) =>
        access.AuthorizeAsync(context, permission, ct);

    public static Task<ServiceResult<AdminPrincipal>> AuthOwner(HttpContext context, AdminAccessService access, CancellationToken ct) =>
        access.AuthorizeOwnerAsync(context, ct);

    public static Task AuditAsync(HttpContext context, AuditRepository audit, string action, AdminPrincipal principal, string? target,
        string? detail, string? category = null, string? oldValue = null, string? newValue = null, string? reason = null,
        string? result = "success", CancellationToken ct = default) =>
        audit.WriteRichAsync(new AuditWrite(action, principal.UserName, target, detail, TextRules.ClientIp(context), category,
            principal.SubjectType, oldValue, newValue, result, reason, context.TraceIdentifier), ct);

    public static string? BearerToken(HttpContext context)
    {
        var header = context.Request.Headers.Authorization.ToString();
        return header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) && header.Length > 7
            ? header["Bearer ".Length..].Trim()
            : null;
    }
}

/// <summary>
/// Acceso administrativo (owner y staff) y endpoints base del panel: login/logout, auditoría, aplicaciones,
/// heartbeats. Todas las rutas exigen Bearer y comprueban permisos en el servidor.
/// </summary>
public static class OwnerEndpoints
{
    public static void MapOwnerEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("Owner").RequireRateLimiting(RateLimitPolicies.Owner);

        api.MapPost("/auth/owner-login", OwnerLoginAsync).AllowAnonymous();
        api.MapPost("/auth/staff-login", StaffLoginAsync).AllowAnonymous();
        api.MapPost("/auth/admin-logout", AdminLogoutAsync);

        api.MapGet("/audit", AuditListAsync);
        api.MapGet("/audit/export", AuditExportAsync);
        api.MapGet("/applications", ApplicationsAsync);
        api.MapGet("/heartbeats", HeartbeatsAsync);

        OwnerResourceEndpoints.Map(api);
        OwnerSystemEndpoints.Map(api);
    }

    private static async Task<IResult> OwnerLoginAsync(HttpContext context, OwnerLoginRequest? request, UserService users,
        OwnerAuthService owner, SessionService sessions, UserRepository usersRepo, TotpService totp,
        ControlCenterRepository control, AuditRepository audit, ServerOptions options, CancellationToken ct)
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

        var user = await usersRepo.GetByIdAsync(outcome.User.Id, ct: ct).ConfigureAwait(false) ?? outcome.User;
        if (user.TotpEnabled)
        {
            var code = request.TotpCode?.Trim();
            if (string.IsNullOrWhiteSpace(code))
                return ApiErrors.Problem(context, StatusCodes.Status401Unauthorized, "TOTP_REQUIRED",
                    "Escribe el código de 6 dígitos de tu app de autenticación.", "Verificación en dos pasos");
            var now = options.TimeProvider.GetUtcNow();
            var valid = totp.Verify(user.TotpSecret, code, now)
                        || await control.ConsumeRecoveryCodeAsync("owner", user.Id, TotpService.HashRecoveryCode(code), ct).ConfigureAwait(false);
            if (!valid)
            {
                await audit.WriteRichAsync(new AuditWrite(AuditActions.LoginDenied, user.UserName, user.Id,
                    "Código 2FA inválido en el acceso del owner", TextRules.ClientIp(context), AuditCategories.Security,
                    "owner", Result: "denied", RequestId: context.TraceIdentifier), ct).ConfigureAwait(false);
                return ApiErrors.Problem(context, StatusCodes.Status401Unauthorized, "INVALID_TOTP",
                    "El código de verificación no es válido.", "Verificación en dos pasos");
            }
        }

        var session = await sessions.CreateAsync(user.Id, null, "admin-panel", ct).ConfigureAwait(false);
        _ = owner;
        await audit.WriteRichAsync(new AuditWrite("OWNER_PANEL_LOGIN", user.UserName, user.Id, "Acceso al panel de administración",
            TextRules.ClientIp(context), AuditCategories.Authentication, "owner", RequestId: context.TraceIdentifier), ct).ConfigureAwait(false);

        return Results.Json(new
        {
            token = session.Token,
            expiresUtc = TimeText.FormatUtc(session.Record.ExpiresUtc),
            user = ClientViews.ToUser(user),
            owner = true,
            subjectType = "owner",
            permissions = AdminPermissions.All,
            totpEnabled = user.TotpEnabled
        });
    }

    private static async Task<IResult> StaffLoginAsync(HttpContext context, StaffLoginRequest? request, AdminAccessService access,
        CancellationToken ct)
    {
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");
        var result = await access.StaffLoginAsync(request.UserName, request.Password, request.TotpCode,
            TextRules.ClientIp(context), ct).ConfigureAwait(false);
        if (!result.Ok || result.Value is null) return result.ToHttpResult(context);

        var staff = result.Value.Staff;
        return Results.Json(new
        {
            token = result.Value.Token,
            expiresUtc = result.Value.ExpiresUtc,
            user = new { id = staff.Id, userName = staff.UserName, isOwner = false, isBlocked = staff.IsBlocked },
            owner = false,
            subjectType = "staff",
            permissions = staff.Permissions,
            staff,
            totpEnabled = staff.TotpEnabled
        });
    }

    private static async Task<IResult> AdminLogoutAsync(HttpContext context, AdminAccessService access, SessionService sessions,
        ControlCenterRepository control, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var principal = auth.Value;

        if (principal.IsOwner)
        {
            var token = OwnerApi.BearerToken(context);
            if (!string.IsNullOrWhiteSpace(token)) await sessions.RevokeAsync(token, ct).ConfigureAwait(false);
        }
        else
        {
            await control.RevokeStaffSessionAsync(principal.TokenHash, ct).ConfigureAwait(false);
        }

        await OwnerApi.AuditAsync(context, audit, AuditActions.Logout, principal, "admin-panel", "Cierre de sesión del panel",
            AuditCategories.Authentication, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    // --- Auditoría -------------------------------------------------------------------------------

    internal static async Task<(IReadOnlyList<AuditEntry> Items, int Total)> QueryAuditAsync(AuditQueryRequest query, AuditRepository audit,
        CancellationToken ct)
    {
        var page = Math.Max(1, query.Page ?? 1);
        var pageSize = Math.Clamp(query.PageSize ?? 50, 1, 500);
        var request = new AuditQuery(
            string.IsNullOrWhiteSpace(query.Search) ? null : query.Search.Trim(),
            string.IsNullOrWhiteSpace(query.Category) ? null : query.Category.Trim().ToLowerInvariant(),
            string.IsNullOrWhiteSpace(query.Action) ? null : query.Action.Trim(),
            string.IsNullOrWhiteSpace(query.Actor) ? null : query.Actor.Trim(),
            string.IsNullOrWhiteSpace(query.Result) ? null : query.Result.Trim(),
            TimeText.Parse(query.From),
            TimeText.Parse(query.To),
            page,
            pageSize);
        return await audit.SearchAsync(request, ct).ConfigureAwait(false);
    }

    internal static object MapAudit(AuditEntry entry) => new
    {
        id = entry.Id,
        actor = entry.Actor,
        action = entry.Action,
        target = entry.Target,
        createdUtc = TimeText.FormatUtc(entry.CreatedUtc),
        detail = entry.Detail,
        ip = entry.Ip is null ? null : TextRules.MaskIp(entry.Ip),
        category = AuditCategories.Of(entry.Action, entry.Category),
        role = entry.Role,
        oldValue = entry.OldValue,
        newValue = entry.NewValue,
        result = entry.Result,
        reason = entry.Reason,
        requestId = entry.RequestId
    };

    private static async Task<IResult> AuditListAsync(HttpContext context, string? search, string? category, string? action,
        string? actor, string? result, string? from, string? to, int? page, int? pageSize, AdminAccessService access,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.LogsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var (items, total) = await QueryAuditAsync(new AuditQueryRequest(search, category, action, actor, result, from, to, page ?? 1, pageSize ?? 50), audit, ct)
            .ConfigureAwait(false);
        return Results.Json(new
        {
            page = Math.Max(1, page ?? 1),
            pageSize = Math.Clamp(pageSize ?? 50, 1, 500),
            total,
            categories = AuditCategories.All,
            items = items.Select(MapAudit).ToArray()
        });
    }

    private static async Task<IResult> AuditExportAsync(HttpContext context, string? search, string? category, string? action,
        string? actor, string? result, string? from, string? to, AdminAccessService access, AuditRepository audit,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.LogsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var (items, _) = await QueryAuditAsync(new AuditQueryRequest(search, category, action, actor, result, from, to, 1, 500), audit, ct)
            .ConfigureAwait(false);
        // Segunda página si existe para exportar hasta 1000 filas.
        var rows = new List<AuditEntry>(items);
        if (items.Count == 500)
        {
            var (more, _) = await QueryAuditAsync(new AuditQueryRequest(search, category, action, actor, result, from, to, 2, 500), audit, ct)
                .ConfigureAwait(false);
            rows.AddRange(more);
        }

        var builder = new System.Text.StringBuilder();
        builder.AppendLine("id,created_utc,actor,role,category,action,target,result,ip,detail,old_value,new_value,reason,request_id");
        foreach (var entry in rows)
        {
            string[] fields =
            [
                entry.Id.ToString(System.Globalization.CultureInfo.InvariantCulture), TimeText.FormatUtc(entry.CreatedUtc),
                entry.Actor ?? string.Empty, entry.Role ?? string.Empty,
                AuditCategories.Of(entry.Action, entry.Category), entry.Action, entry.Target ?? string.Empty, entry.Result ?? string.Empty,
                entry.Ip is null ? string.Empty : TextRules.MaskIp(entry.Ip), entry.Detail ?? string.Empty, entry.OldValue ?? string.Empty,
                entry.NewValue ?? string.Empty, entry.Reason ?? string.Empty, entry.RequestId ?? string.Empty
            ];
            builder.AppendLine(string.Join(",", fields.Select(CsvEscape)));
        }

        await OwnerApi.AuditAsync(context, audit, "AUDIT_EXPORTED", auth.Value, "audit_log",
            $"{rows.Count} entrada(s) exportadas a CSV", AuditCategories.Server, ct: ct).ConfigureAwait(false);

        var bytes = System.Text.Encoding.UTF8.GetBytes(builder.ToString());
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"cloudmodz-auditoria-{DateTime.UtcNow:yyyyMMdd-HHmmss}.csv\"";
        return Results.File(bytes, "text/csv; charset=utf-8");
    }

    private static string CsvEscape(string value) =>
        value.Contains(',') || value.Contains('"') || value.Contains('\n') || value.Contains('\r')
            ? "\"" + value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\""
            : value;

    // --- Diagnóstico -----------------------------------------------------------------------------

    private static async Task<IResult> ApplicationsAsync(HttpContext context, AdminAccessService access, UpdateRepository updates,
        UpdatePolicyService policy, AnalyticsRepository analytics, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.UpdatesView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var versions = await updates.ListBlockedVersionsAsync(ct).ConfigureAwait(false);
        var distribution = await analytics.VersionDistributionAsync(ct).ConfigureAwait(false);
        return Results.Json(new
        {
            serverVersion = ServerOptions.ServerVersion,
            blockedVersions = versions,
            policy = await policy.GetAsync(ct).ConfigureAwait(false),
            versions = distribution.Select(item => new { version = item.Name, devices = item.Value }).ToArray()
        });
    }

    private static async Task<IResult> HeartbeatsAsync(HttpContext context, int? limit, AdminAccessService access,
        DeviceRepository devices, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.DevicesView, ct).ConfigureAwait(false);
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
