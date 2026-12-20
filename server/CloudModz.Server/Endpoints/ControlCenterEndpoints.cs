using System.Globalization;
using System.Text;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

public sealed record NotificationRequest(string? Title, string? Body, string? Priority, string? Audience,
    string? TargetUserId, string? Status, string? PublishUtc, string? ExpiresUtc, bool? PublishNow = null);

public sealed record OptimizationRequest(string? Id, string? Name, string? Description, string? Category, string? Compatibility,
    string? Risk, string? Status, string? Version, string? Requirements, string? ApplyMethod, string? RestoreMethod);

public sealed record OptimizationStatusRequest(string? Status, string? Reason);

public sealed record IncidentStatusRequest(string? Status, string? Notes);

public sealed record IncidentNoteRequest(string? Note);

public sealed record OptimizationUsageRequest(string? Id, string? Outcome);

/// <summary>Analítica, notificaciones, optimizaciones y centro de seguridad (RBAC por permiso).</summary>
public static class ControlCenterEndpoints
{
    public static void MapControlCenterEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").WithTags("ControlCenter").RequireRateLimiting(RateLimitPolicies.Owner);

        api.MapGet("/analytics/overview", AnalyticsOverviewAsync);
        api.MapGet("/analytics/export", AnalyticsExportAsync);

        var notifications = api.MapGroup("/notifications");
        notifications.MapGet("", ListNotificationsAsync);
        notifications.MapPost("", CreateNotificationAsync);
        notifications.MapPut("/{id}", UpdateNotificationAsync);
        notifications.MapDelete("/{id}", DeleteNotificationAsync);

        var optimizations = api.MapGroup("/optimizations");
        optimizations.MapGet("", ListOptimizationsAsync);
        optimizations.MapPost("", CreateOptimizationAsync);
        optimizations.MapPut("/{id}", UpdateOptimizationAsync);
        optimizations.MapPost("/{id}/status", SetOptimizationStatusAsync);

        var security = api.MapGroup("/security");
        security.MapGet("/overview", SecurityOverviewAsync);
        security.MapGet("/incidents", ListIncidentsAsync);
        security.MapGet("/incidents/{id}", IncidentDetailAsync);
        security.MapPost("/incidents/{id}/status", SetIncidentStatusAsync);
        security.MapPost("/incidents/{id}/notes", AddIncidentNoteAsync);
        security.MapPost("/scan", RunScanAsync);
        security.MapGet("/export", ExportIncidentsAsync);

        // Endpoints públicos/autenticados para el cliente WPF.
        var client = app.MapGroup("/api/v1/client").WithTags("Cliente");
        client.MapGet("/optimizations", ClientOptimizationsAsync).RequireRateLimiting(RateLimitPolicies.Api);
        client.MapPost("/optimizations/usage", ClientOptimizationUsageAsync).RequireRateLimiting(RateLimitPolicies.Api);
    }

    // --- Analítica -------------------------------------------------------------------------------

    private static async Task<IResult> AnalyticsOverviewAsync(HttpContext context, string? range, DateTimeOffset? from, DateTimeOffset? to,
        AdminAccessService access, AnalyticsService analytics, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.StatsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await analytics.GetAsync(range, from, to, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> AnalyticsExportAsync(HttpContext context, string? format, string? range, DateTimeOffset? from,
        DateTimeOffset? to, AdminAccessService access, AnalyticsService analytics, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.StatsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var result = await analytics.GetAsync(range, from, to, ct).ConfigureAwait(false);
        if (!result.Ok || result.Value is null) return result.ToHttpResult(context);
        var overview = result.Value;
        var kind = (format ?? "csv").Trim().ToLowerInvariant();
        var stamp = DateTime.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);

        if (kind == "pdf")
        {
            var lines = new List<string>
            {
                $"Generado: {overview.GeneratedUtc}",
                $"Rango: {overview.Range} ({overview.FromUtc} - {overview.ToUtc})",
                string.Empty,
                $"Usuarios: {overview.Totals.Users} (nuevos: {overview.Totals.UsersNew}, bloqueados: {overview.Totals.UsersBlocked}, suspendidos: {overview.Totals.UsersSuspended})",
                $"Staff activo: {overview.Totals.ActiveStaff} | Owners: {overview.Totals.Owners}",
                $"Sesiones activas: {overview.Totals.SessionsActive} | Dispositivos: {overview.Totals.Devices}",
                $"Registros en rango: {overview.Totals.RegistrationsInRange} | Activaciones: {overview.Totals.ActivationsInRange}",
                string.Empty,
                "LICENCIAS",
                $"Total: {overview.Licenses.Total} | Activas: {overview.Licenses.Active} | Suspendidas: {overview.Licenses.Suspended}",
                $"Revocadas: {overview.Licenses.Revoked} | Expiradas: {overview.Licenses.Expired} | Disponibles: {overview.Licenses.Available}",
                $"Duración media: {overview.Licenses.AverageDurationDays} días | Dispositivos por licencia: {overview.Licenses.AverageDevicesPerLicense}",
                string.Empty,
                "SEGURIDAD",
                $"Logins fallidos en rango: {overview.Security.FailedLoginsInRange} | Cuentas bloqueadas: {overview.Security.LockedAccounts}",
                $"Incidentes abiertos: {overview.Security.OpenIncidents} | Críticos: {overview.Security.CriticalIncidents}",
                string.Empty,
                "VERSIONES",
                "Version                Dispositivos"
            };
            foreach (var version in overview.Versions.Take(25))
                lines.Add($"{version.Name,-22} {version.Value}");
            lines.Add(string.Empty);
            lines.Add("ACTUALIZACIONES");
            foreach (var item in overview.UpdateStatuses) lines.Add($"{item.Name,-22} {item.Value}");
            lines.Add(string.Empty);
            lines.Add("OPTIMIZACIONES MAS USADAS");
            foreach (var item in overview.Optimizations.Take(20))
                lines.Add($"{item.Name.Truncate(50),-52} usos={item.Usage} ok={item.Success} errores={item.Errors} rollback={item.Rollbacks}");
            lines.Add(string.Empty);
            lines.Add("SERIE");
            foreach (var point in overview.Series.Take(90))
                lines.Add($"{point.Label}: nuevos={point.UsersCreated} logins={point.Logins} fallos={point.FailedLogins} activos={point.ActiveDevices} keys={point.LicensesIssued} revoc={point.Revocations} exp={point.Expirations}");

            await OwnerApi.AuditAsync(context, audit, "ANALYTICS_EXPORTED", auth.Value, "analytics", $"Reporte PDF ({overview.Range})",
                AuditCategories.Server, ct: ct).ConfigureAwait(false);
            context.Response.Headers.ContentDisposition = $"attachment; filename=\"cloudmodz-analitica-{stamp}.pdf\"";
            return Results.File(PdfReportWriter.Write("Cloud Modz - Reporte de analitica", lines), "application/pdf");
        }

        await OwnerApi.AuditAsync(context, audit, "ANALYTICS_EXPORTED", auth.Value, "analytics", $"Reporte CSV ({overview.Range})",
            AuditCategories.Server, ct: ct).ConfigureAwait(false);
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"cloudmodz-analitica-{stamp}.csv\"";
        return Results.File(Encoding.UTF8.GetBytes(analytics.ToCsv(overview)), "text/csv; charset=utf-8");
    }

    // --- Notificaciones ---------------------------------------------------------------------------

    private static async Task<IResult> ListNotificationsAsync(HttpContext context, string? search, string? status,
        AdminAccessService access, ContentRepository content, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.NotificationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        await content.SweepNotificationsAsync(ct).ConfigureAwait(false);
        var items = await content.ListNotificationsAsync(search, status, ct).ConfigureAwait(false);
        return Results.Json(new { items = items.Select(MapNotification).ToArray() });
    }

    private static object MapNotification(NotificationRecord item) => new
    {
        id = item.Id,
        title = item.Title,
        body = item.Body,
        priority = item.Priority,
        audience = item.Audience,
        targetUserId = item.TargetUserId,
        status = item.Status,
        createdUtc = item.CreatedUtc,
        createdBy = item.CreatedBy,
        updatedAt = item.UpdatedAt,
        publishUtc = item.PublishUtc,
        expiresUtc = item.ExpiresUtc
    };

    private static async Task<IResult> CreateNotificationAsync(HttpContext context, NotificationRequest? request, AdminAccessService access,
        ContentRepository content, UserRepository users, AuditRepository audit, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.NotificationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var validation = await ValidateNotificationAsync(request, users, clock, ct).ConfigureAwait(false);
        if (validation.Error is not null) return ApiErrors.BadRequest(context, validation.Error.Value.Code, validation.Error.Value.Detail);

        var now = clock.GetUtcNow();
        var nowText = TimeText.FormatUtc(now);
        var status = request.PublishNow == true ? "active" : validation.Status;
        var publish = status == "active" ? validation.PublishUtc ?? nowText : validation.PublishUtc;
        var record = new NotificationRecord(Guid.NewGuid().ToString("D"), validation.Title, validation.Body, validation.Priority,
            validation.Audience, validation.TargetUserId, status, nowText, auth.Value.UserName, nowText, publish,
            TimeText.FormatUtc(validation.ExpiresUtc));
        await content.InsertNotificationAsync(record, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.NotificationCreated, auth.Value, record.Id,
            $"Notificación '{record.Title}' ({record.Priority}/{record.Audience}/{record.Status})", AuditCategories.Notifications, ct: ct)
            .ConfigureAwait(false);
        return Results.Json(MapNotification(record), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> UpdateNotificationAsync(HttpContext context, string id, NotificationRequest? request,
        AdminAccessService access, ContentRepository content, UserRepository users, AuditRepository audit, TimeProvider clock,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.NotificationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var existing = await content.GetNotificationAsync(id, ct).ConfigureAwait(false);
        if (existing is null) return ApiErrors.NotFound(context, "NOTIFICATION_NOT_FOUND", "La notificación no existe.");
        var validation = await ValidateNotificationAsync(request, users, clock, ct).ConfigureAwait(false);
        if (validation.Error is not null) return ApiErrors.BadRequest(context, validation.Error.Value.Code, validation.Error.Value.Detail);

        var nowText = TimeText.FormatUtc(clock.GetUtcNow());
        var status = request.PublishNow == true ? "active" : validation.Status;
        var publish = status == "active" ? validation.PublishUtc ?? nowText : validation.PublishUtc;
        var record = existing with
        {
            Title = validation.Title, Body = validation.Body, Priority = validation.Priority, Audience = validation.Audience,
            TargetUserId = validation.TargetUserId, Status = status, UpdatedAt = nowText, PublishUtc = publish,
            ExpiresUtc = TimeText.FormatUtc(validation.ExpiresUtc)
        };
        await content.UpdateNotificationAsync(record, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.NotificationUpdated, auth.Value, id,
            $"Notificación '{record.Title}' actualizada", AuditCategories.Notifications, oldValue: existing.Status, newValue: status,
            ct: ct).ConfigureAwait(false);
        return Results.Json(MapNotification(record));
    }

    private static async Task<IResult> DeleteNotificationAsync(HttpContext context, string id, AdminAccessService access,
        ContentRepository content, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.NotificationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var existing = await content.GetNotificationAsync(id, ct).ConfigureAwait(false);
        if (existing is null) return ApiErrors.NotFound(context, "NOTIFICATION_NOT_FOUND", "La notificación no existe.");
        await content.DeleteNotificationAsync(id, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.NotificationDeleted, auth.Value, id,
            $"Notificación '{existing.Title}' eliminada", AuditCategories.Notifications, oldValue: existing.Title, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true });
    }

    private sealed record NotificationValidation(string Title, string Body, string Priority, string Audience, string? TargetUserId,
        string Status, string? PublishUtc, DateTimeOffset? ExpiresUtc, (string Code, string Detail)? Error);

    private static async Task<NotificationValidation> ValidateNotificationAsync(NotificationRequest request, UserRepository users,
        TimeProvider clock, CancellationToken ct)
    {
        var title = request.Title?.Trim() ?? string.Empty;
        var body = request.Body?.Trim() ?? string.Empty;
        var priority = (request.Priority ?? "info").Trim().ToLowerInvariant();
        var audience = (request.Audience ?? "all").Trim().ToLowerInvariant();
        var status = (request.Status ?? "draft").Trim().ToLowerInvariant();
        string? targetUserId = null;

        (string, string)? error = null;
        if (title.Length is < 2 or > 120) error = ("INVALID_TITLE", "El título debe tener entre 2 y 120 caracteres.");
        else if (body.Length is < 1 or > 2000) error = ("INVALID_BODY_TEXT", "El mensaje debe tener entre 1 y 2000 caracteres.");
        else if (priority is not ("info" or "warning" or "critical")) error = ("INVALID_PRIORITY", "priority debe ser info, warning o critical.");
        else if (audience is not ("all" or "user")) error = ("INVALID_AUDIENCE", "audience debe ser all o user.");
        else if (status is not ("draft" or "active" or "expired")) error = ("INVALID_STATUS", "status debe ser draft, active o expired.");
        else if (audience == "user")
        {
            if (string.IsNullOrWhiteSpace(request.TargetUserId)) error = ("TARGET_REQUIRED", "Indica targetUserId para audiencia user.");
            else
            {
                var user = await users.GetByIdAsync(request.TargetUserId.Trim(), ct: ct).ConfigureAwait(false);
                if (user is null) error = ("USER_NOT_FOUND", "El usuario destinatario no existe.");
                else targetUserId = user.Id;
            }
        }

        var publishUtc = TimeText.Parse(request.PublishUtc);
        var expires = TimeText.Parse(request.ExpiresUtc);
        if (error is null && request.PublishUtc is { Length: > 0 } && publishUtc is null)
            error = ("INVALID_PUBLISH_DATE", "publishUtc no es una fecha válida.");
        if (error is null && request.ExpiresUtc is { Length: > 0 } && expires is null)
            error = ("INVALID_EXPIRES_DATE", "expiresUtc no es una fecha válida.");
        if (error is null && expires is { } expiry)
        {
            var now = clock.GetUtcNow();
            if (expiry <= now) error = ("INVALID_EXPIRES_DATE", "expiresUtc debe estar en el futuro.");
            else if (publishUtc is { } pub && expiry <= pub) error = ("INVALID_EXPIRES_DATE", "expiresUtc debe ser posterior a publishUtc.");
        }

        return new NotificationValidation(title, body, priority, audience, targetUserId, status,
            TimeText.FormatUtc(publishUtc), expires, error);
    }

    // --- Optimizaciones ---------------------------------------------------------------------------

    private static object MapOptimization(OptimizationRecord item) => new
    {
        id = item.Id,
        name = item.Name,
        description = item.Description,
        category = item.Category,
        compatibility = item.Compatibility,
        risk = item.Risk,
        status = item.Status,
        version = item.Version,
        requirements = item.Requirements,
        applyMethod = item.ApplyMethod,
        restoreMethod = item.RestoreMethod,
        createdUtc = item.CreatedUtc,
        updatedAt = item.UpdatedAt,
        updatedBy = item.UpdatedBy,
        usageCount = item.UsageCount,
        successCount = item.SuccessCount,
        rollbackCount = item.RollbackCount,
        errorCount = item.ErrorCount
    };

    private static async Task<IResult> ListOptimizationsAsync(HttpContext context, string? search, string? status, string? category,
        string? risk, int? page, int? pageSize, AdminAccessService access, ContentRepository content, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.OptimizationsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var currentPage = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 50, 1, 500);
        var (items, total) = await content.ListOptimizationsAsync(search, status, category, risk, currentPage, size, ct).ConfigureAwait(false);
        var categories = await content.ListOptimizationCategoriesAsync(ct).ConfigureAwait(false);
        return Results.Json(new
        {
            page = currentPage,
            pageSize = size,
            total,
            categories,
            items = items.Select(MapOptimization).ToArray()
        });
    }

    private static async Task<IResult> CreateOptimizationAsync(HttpContext context, OptimizationRequest? request, AdminAccessService access,
        ContentRepository content, AuditRepository audit, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.OptimizationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var error = ValidateOptimization(request, out var cleaned);
        if (error is not null) return ApiErrors.BadRequest(context, error.Value.Code, error.Value.Detail);

        var id = string.IsNullOrWhiteSpace(request.Id)
            ? Slugify(cleaned.Name)
            : request.Id.Trim();
        if (!System.Text.RegularExpressions.Regex.IsMatch(id, @"^[A-Za-z0-9._-]{3,64}$"))
            return ApiErrors.BadRequest(context, "INVALID_ID", "id debe tener 3-64 caracteres [A-Za-z0-9._-].");
        if (await content.GetOptimizationAsync(id, ct).ConfigureAwait(false) is not null)
            return ApiErrors.Conflict(context, "OPTIMIZATION_EXISTS", "Ya existe una optimización con ese id.");

        var now = TimeText.FormatUtc(clock.GetUtcNow());
        var record = new OptimizationRecord(id, cleaned.Name, cleaned.Description, cleaned.Category, cleaned.Compatibility,
            cleaned.Risk, cleaned.Status, cleaned.Version, cleaned.Requirements, cleaned.ApplyMethod, cleaned.RestoreMethod,
            now, now, auth.Value.UserName, 0, 0, 0, 0);
        await content.InsertOptimizationAsync(record, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.OptimizationCreated, auth.Value, id,
            $"Optimización '{record.Name}' registrada ({record.Category}/{record.Risk})", AuditCategories.Optimizations,
            newValue: record.Status, ct: ct).ConfigureAwait(false);
        return Results.Json(MapOptimization(record), statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> UpdateOptimizationAsync(HttpContext context, string id, OptimizationRequest? request,
        AdminAccessService access, ContentRepository content, AuditRepository audit, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.OptimizationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var existing = await content.GetOptimizationAsync(id, ct).ConfigureAwait(false);
        if (existing is null) return ApiErrors.NotFound(context, "OPTIMIZATION_NOT_FOUND", "La optimización no existe.");
        var error = ValidateOptimization(request, out var cleaned);
        if (error is not null) return ApiErrors.BadRequest(context, error.Value.Code, error.Value.Detail);

        var record = existing with
        {
            Name = cleaned.Name, Description = cleaned.Description, Category = cleaned.Category, Compatibility = cleaned.Compatibility,
            Risk = cleaned.Risk, Status = cleaned.Status, Version = cleaned.Version, Requirements = cleaned.Requirements,
            ApplyMethod = cleaned.ApplyMethod, RestoreMethod = cleaned.RestoreMethod,
            UpdatedAt = TimeText.FormatUtc(clock.GetUtcNow()), UpdatedBy = auth.Value.UserName
        };
        await content.UpdateOptimizationAsync(record, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.OptimizationUpdated, auth.Value, id,
            $"Optimización '{record.Name}' actualizada", AuditCategories.Optimizations, oldValue: $"{existing.Status}/{existing.Risk}",
            newValue: $"{record.Status}/{record.Risk}", ct: ct).ConfigureAwait(false);
        return Results.Json(MapOptimization(record));
    }

    private static async Task<IResult> SetOptimizationStatusAsync(HttpContext context, string id, OptimizationStatusRequest? request,
        AdminAccessService access, ContentRepository content, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.OptimizationsManage, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var status = (request?.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (status is not ("active" or "beta" or "retired" or "disabled"))
            return ApiErrors.BadRequest(context, "INVALID_STATUS", "Status debe ser active, beta, retired o disabled.");

        var existing = await content.GetOptimizationAsync(id, ct).ConfigureAwait(false);
        if (existing is null) return ApiErrors.NotFound(context, "OPTIMIZATION_NOT_FOUND", "La optimización no existe.");
        await content.SetOptimizationStatusAsync(id, status, auth.Value.UserName, ct).ConfigureAwait(false);
        var action = status is "retired" or "disabled" ? AuditActions.OptimizationRetired : AuditActions.OptimizationUpdated;
        await OwnerApi.AuditAsync(context, audit, action, auth.Value, id, $"Estado de optimización: {existing.Status} -> {status}",
            AuditCategories.Optimizations, oldValue: existing.Status, newValue: status, reason: request?.Reason, ct: ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, id, status });
    }

    private sealed record CleanOptimization(string Name, string Description, string Category, string Compatibility, string Risk,
        string Status, string Version, string? Requirements, string? ApplyMethod, string? RestoreMethod);

    private static (string Code, string Detail)? ValidateOptimization(OptimizationRequest request, out CleanOptimization cleaned)
    {
        var name = request.Name?.Trim() ?? string.Empty;
        var description = request.Description?.Trim() ?? string.Empty;
        var category = request.Category?.Trim() ?? string.Empty;
        var compatibility = request.Compatibility?.Trim() ?? "Windows 10/11";
        var risk = (request.Risk ?? "low").Trim().ToLowerInvariant();
        var status = (request.Status ?? "active").Trim().ToLowerInvariant();
        var version = (request.Version ?? "1.0").Trim();
        var requirements = string.IsNullOrWhiteSpace(request.Requirements) ? null : request.Requirements.Trim();
        var apply = string.IsNullOrWhiteSpace(request.ApplyMethod) ? null : request.ApplyMethod.Trim();
        var restore = string.IsNullOrWhiteSpace(request.RestoreMethod) ? null : request.RestoreMethod.Trim();
        cleaned = new CleanOptimization(name, description, category, compatibility, risk, status, version, requirements, apply, restore);

        if (name.Length is < 2 or > 120) return ("INVALID_NAME", "El nombre debe tener entre 2 y 120 caracteres.");
        if (description.Length > 1000) return ("INVALID_DESCRIPTION", "La descripción no puede superar 1000 caracteres.");
        if (category.Length is < 2 or > 60) return ("INVALID_CATEGORY", "La categoría debe tener entre 2 y 60 caracteres.");
        if (compatibility.Length > 200) return ("INVALID_COMPATIBILITY", "La compatibilidad no puede superar 200 caracteres.");
        if (risk is not ("low" or "medium" or "high")) return ("INVALID_RISK", "risk debe ser low, medium o high.");
        if (status is not ("active" or "beta" or "retired" or "disabled")) return ("INVALID_STATUS", "status debe ser active, beta, retired o disabled.");
        if (version.Length > 20) return ("INVALID_VERSION", "La versión no puede superar 20 caracteres.");
        if (requirements is { Length: > 1000 } || apply is { Length: > 1000 } || restore is { Length: > 1000 })
            return ("INVALID_DETAIL", "Los campos técnicos no pueden superar 1000 caracteres.");
        return null;
    }

    private static string Slugify(string name)
    {
        var builder = new StringBuilder();
        foreach (var character in name.ToLowerInvariant())
        {
            if (char.IsAsciiLetterOrDigit(character)) builder.Append(character);
            else if (character is ' ' or '-' or '_' or '.') builder.Append('-');
        }

        var slug = builder.ToString().Trim('-');
        while (slug.Contains("--", StringComparison.Ordinal)) slug = slug.Replace("--", "-", StringComparison.Ordinal);
        if (slug.Length > 56) slug = slug[..56];
        if (slug.Length < 3) slug = "opt-" + Guid.NewGuid().ToString("N")[..8];
        return slug;
    }

    // --- Endpoints del cliente para optimizaciones -----------------------------------------------

    private static async Task<IResult> ClientOptimizationsAsync(HttpContext context, SystemStateService state, ContentRepository content,
        CancellationToken ct)
    {
        var gate = await state.CheckClientAsync(ClientOperation.Optimizations, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);

        var disabled = await content.ListDisabledOptimizationIdsAsync(ct).ConfigureAwait(false);
        var (items, _) = await content.ListOptimizationsAsync(null, null, null, null, 1, 500, ct).ConfigureAwait(false);
        var active = items.Where(item => item.Status is "active" or "beta").Select(item => new
        {
            id = item.Id, name = item.Name, description = item.Description, category = item.Category,
            compatibility = item.Compatibility, risk = item.Risk, status = item.Status, version = item.Version,
            requirements = item.Requirements, applyMethod = item.ApplyMethod, restoreMethod = item.RestoreMethod
        }).ToArray();

        return Results.Json(new
        {
            ok = true,
            optimizations = active,
            disabledIds = disabled,
            serverTimeUtc = TextRules.UtcNow()
        });
    }

    private static async Task<IResult> ClientOptimizationUsageAsync(HttpContext context, OptimizationUsageRequest? request,
        SessionService sessions, UserService users, SystemStateService state, ContentRepository content, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Id))
            return ApiErrors.BadRequest(context, "INVALID_BODY", "Indica id y outcome.");
        var gate = await state.CheckClientAsync(ClientOperation.Optimizations, ct).ConfigureAwait(false);
        if (!gate.Ok) return gate.ToHttpResult(context);

        var header = context.Request.Headers.Authorization.ToString();
        var token = header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? header[7..].Trim() : null;
        var session = string.IsNullOrWhiteSpace(token) ? null : await sessions.FindAsync(token, renew: false, ct).ConfigureAwait(false);
        if (session is null)
            return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no existe, ha caducado o se ha revocado.");
        var user = await users.GetUserByIdAsync(session.UserId, ct).ConfigureAwait(false);
        if (user is null) return ApiErrors.Unauthorized(context, "SESSION_INVALID", "La sesión no es válida.");
        if (user.IsBlocked || user.IsSuspended)
            return ApiErrors.Forbidden(context, "USER_BLOCKED", "La cuenta no está activa.");

        var outcome = (request.Outcome ?? string.Empty).Trim().ToLowerInvariant();
        if (outcome is not ("success" or "error" or "rollback"))
            return ApiErrors.BadRequest(context, "INVALID_OUTCOME", "outcome debe ser success, error o rollback.");
        var recorded = await content.RecordOptimizationUsageAsync(request.Id.Trim(), outcome, ct).ConfigureAwait(false);
        if (!recorded) return ApiErrors.NotFound(context, "OPTIMIZATION_NOT_FOUND", "La optimización no está registrada.");
        return Results.Json(new { ok = true, id = request.Id.Trim(), outcome, serverTimeUtc = TextRules.UtcNow() });
    }

    // --- Seguridad -------------------------------------------------------------------------------

    private static object MapIncident(IncidentRecord item) => new
    {
        id = item.Id,
        kind = item.Kind,
        severity = item.Severity,
        source = item.Source,
        userId = item.UserId,
        username = item.Username,
        deviceId = item.DeviceId,
        ip = item.Ip is null ? null : TextRules.MaskIp(item.Ip),
        detail = item.Detail,
        status = item.Status,
        notes = item.Notes,
        createdUtc = item.CreatedUtc,
        updatedAt = item.UpdatedAt,
        reviewedBy = item.ReviewedBy,
        reviewedUtc = item.ReviewedUtc
    };

    private static async Task<IResult> SecurityOverviewAsync(HttpContext context, AdminAccessService access, SystemStateService stateService,
        ContentRepository content, ControlCenterRepository control, AnalyticsRepository analytics, AuditRepository audit,
        UserRepository users, MaintenanceRepository maintenance, GitHubService gitHub, ServerOptions options, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var state = await stateService.GetAsync(ct).ConfigureAwait(false);
        var now = options.TimeProvider.GetUtcNow();
        var failedHour = (await analytics.FailedLoginsAsync(now.AddHours(-1), now, 13, ct).ConfigureAwait(false)).Values.Sum();
        var failedDay = (await analytics.FailedLoginsAsync(now.AddDays(-1), now, 13, ct).ConfigureAwait(false)).Values.Sum();
        var locked = await analytics.LockedAccountsAsync(ct).ConfigureAwait(false);
        var byKind = await content.CountIncidentsByKindAsync(ct).ConfigureAwait(false);
        var open = await content.CountIncidentsAsync("open", ct).ConfigureAwait(false);
        var openCritical = (await content.ListIncidentsAsync("critical", "open", null, 1, 1, ct).ConfigureAwait(false)).Total;
        var staff = await control.ListStaffAsync(ct).ConfigureAwait(false);
        var backups = await control.ListBackupsAsync(ct).ConfigureAwait(false);
        var stats = await maintenance.GetStatsAsync(ct).ConfigureAwait(false);

        var owner = auth.Value.IsOwner
            ? await users.GetByIdAsync(auth.Value.Id, ct: ct).ConfigureAwait(false)
            : await users.GetByNormalizedNameAsync(TextRules.NormalizeUserName("FuckFivem"), ct).ConfigureAwait(false);
        var ownerChanged = owner is not null && await audit.HasActionForTargetAsync(AuditActions.OwnerPasswordChanged, owner.Id, ct).ConfigureAwait(false);

        object Check(string id, string label, string status, string detail) => new { id, label, status, detail };

        var checks = new object[]
        {
            Check("owner-password", "Contraseña del owner personalizada", ownerChanged ? "ok" : "warning",
                ownerChanged ? "La contraseña del owner fue cambiada desde el panel" : "Sigue activa la contraseña inicial; cámbiala en Cuenta"),
            Check("owner-2fa", "2FA del owner", owner?.TotpEnabled == true ? "ok" : "warning",
                owner?.TotpEnabled == true ? "TOTP activado" : "TOTP desactivado"),
            Check("staff-2fa", "2FA del staff", staff.Count == 0 ? "ok" : staff.All(item => item.TotpEnabled) ? "ok" : "warning",
                staff.Count == 0 ? "Sin administradores secundarios" : $"{staff.Count(item => item.TotpEnabled)}/{staff.Count} con TOTP"),
            Check("kill-switch", "Kill switch de emergencia", state.Emergency.Active ? "critical" : "ok",
                state.Emergency.Active ? "ACTIVADO: " + state.Emergency.Reason : "Inactivo"),
            Check("maintenance", "Modo mantenimiento", state.Maintenance.Enabled ? "warning" : "ok",
                state.Maintenance.Enabled ? "Activado: " + state.Maintenance.Message : "Desactivado"),
            Check("github-token", "Token de GitHub del servidor", gitHub.HasToken ? "ok" : "warning",
                gitHub.HasToken ? "Configurado para el repositorio oficial" : "No configurado"),
            Check("https", "Redirección HTTPS", options.HttpsRedirection ? "ok" : "warning",
                options.HttpsRedirection ? "Activa en el servidor" : "Desactivada (el proxy del borde puede terminar TLS)"),
            Check("backups", "Copias de seguridad", backups.Count > 0 ? "ok" : "warning",
                backups.Count > 0 ? $"{backups.Count} copia(s) cifrada(s) disponible(s)" : "Aún no hay copias; crea una en Backup & Restore"),
            Check("failed-logins", "Intentos fallidos (24h)", failedDay > 25 ? "warning" : "ok", $"{failedDay} en 24h · {failedHour} en la última hora"),
            Check("locked-accounts", "Cuentas bloqueadas por intentos", locked > 0 ? "warning" : "ok", $"{locked} cuenta(s) bloqueada(s)")
        };

        return Results.Json(new
        {
            serverTimeUtc = TextRules.UtcNow(),
            state = new { emergency = state.Emergency, maintenance = state.Maintenance, modules = state.Modules },
            checks,
            metrics = new
            {
                openIncidents = open,
                openCritical,
                lockedAccounts = locked,
                failedLoginsLastHour = failedHour,
                failedLoginsLast24h = failedDay,
                activeClientSessions = stats.ActiveSessions,
                activeBindings = stats.ActiveBindings,
                devices = stats.Devices
            },
            incidentsByKind = byKind.Select(item => new { kind = item.Kind, severity = item.Severity, count = item.Count }).ToArray()
        });
    }

    private static async Task<IResult> ListIncidentsAsync(HttpContext context, string? severity, string? status, string? search,
        int? page, int? pageSize, AdminAccessService access, ContentRepository content, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var currentPage = Math.Max(1, page ?? 1);
        var size = Math.Clamp(pageSize ?? 50, 1, 200);
        var (items, total) = await content.ListIncidentsAsync(severity, status, search, currentPage, size, ct).ConfigureAwait(false);
        return Results.Json(new
        {
            page = currentPage,
            pageSize = size,
            total,
            open = await content.CountIncidentsAsync("open", ct).ConfigureAwait(false),
            items = items.Select(MapIncident).ToArray()
        });
    }

    private static async Task<IResult> IncidentDetailAsync(HttpContext context, string id, AdminAccessService access,
        ContentRepository content, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var incident = await content.GetIncidentAsync(id, ct).ConfigureAwait(false);
        return incident is null
            ? ApiErrors.NotFound(context, "INCIDENT_NOT_FOUND", "El incidente no existe.")
            : Results.Json(MapIncident(incident));
    }

    private static async Task<IResult> SetIncidentStatusAsync(HttpContext context, string id, IncidentStatusRequest? request,
        AdminAccessService access, ContentRepository content, AuditRepository audit, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var status = (request?.Status ?? string.Empty).Trim().ToLowerInvariant();
        if (status is not ("open" or "investigating" or "resolved" or "dismissed"))
            return ApiErrors.BadRequest(context, "INVALID_STATUS", "status debe ser open, investigating, resolved o dismissed.");

        var incident = await content.GetIncidentAsync(id, ct).ConfigureAwait(false);
        if (incident is null) return ApiErrors.NotFound(context, "INCIDENT_NOT_FOUND", "El incidente no existe.");

        var now = TimeText.FormatUtc(clock.GetUtcNow());
        var notes = string.IsNullOrWhiteSpace(request?.Notes) ? incident.Notes : request!.Notes!.Trim();
        if (notes is { Length: > 4000 }) return ApiErrors.BadRequest(context, "NOTES_TOO_LONG", "Las notas no pueden superar 4000 caracteres.");
        var updated = incident with
        {
            Status = status, Notes = notes, UpdatedAt = now, ReviewedBy = auth.Value.UserName, ReviewedUtc = now
        };
        await content.UpdateIncidentAsync(updated, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.IncidentReviewed, auth.Value, id,
            $"Incidente {incident.Kind} ({incident.Severity}) -> {status}", AuditCategories.Security,
            oldValue: incident.Status, newValue: status, reason: request?.Notes, ct: ct).ConfigureAwait(false);
        return Results.Json(MapIncident(updated));
    }

    private static async Task<IResult> AddIncidentNoteAsync(HttpContext context, string id, IncidentNoteRequest? request,
        AdminAccessService access, ContentRepository content, AuditRepository audit, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var note = request?.Note?.Trim() ?? string.Empty;
        if (note.Length is < 2 or > 1000)
            return ApiErrors.BadRequest(context, "INVALID_NOTE", "La nota debe tener entre 2 y 1000 caracteres.");
        var incident = await content.GetIncidentAsync(id, ct).ConfigureAwait(false);
        if (incident is null) return ApiErrors.NotFound(context, "INCIDENT_NOT_FOUND", "El incidente no existe.");

        var now = TimeText.FormatUtc(clock.GetUtcNow());
        var appended = string.IsNullOrWhiteSpace(incident.Notes)
            ? $"[{now} · {auth.Value.UserName}] {note}"
            : incident.Notes.TrimEnd() + $"\n[{now} · {auth.Value.UserName}] {note}";
        if (appended.Length > 8000) return ApiErrors.BadRequest(context, "NOTES_TOO_LONG", "El expediente del incidente está lleno.");
        var updated = incident with { Notes = appended, UpdatedAt = now };
        await content.UpdateIncidentAsync(updated, ct).ConfigureAwait(false);
        await OwnerApi.AuditAsync(context, audit, AuditActions.IncidentNoteAdded, auth.Value, id, "Nota añadida al incidente",
            AuditCategories.Security, newValue: note.Length > 160 ? note[..160] + "…" : note, ct: ct).ConfigureAwait(false);
        return Results.Json(MapIncident(updated));
    }

    private sealed record ScanTarget(string Kind, string Severity, string? UserId, string? Username, string? Ip, string Detail, string DedupeKey);

    private static async Task<IResult> RunScanAsync(HttpContext context, AdminAccessService access, AuditRepository audit,
        ContentRepository content, TimeProvider clock, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var now = clock.GetUtcNow();
        var since = now.AddHours(-1);
        var (entries, _) = await audit.SearchAsync(new AuditQuery(Action: AuditActions.LoginFailed, FromUtc: since, ToUtc: now, Page: 1, PageSize: 500), ct)
            .ConfigureAwait(false);
        var (staffEntries, _) = await audit.SearchAsync(new AuditQuery(Action: AuditActions.StaffLoginFailed, FromUtc: since, ToUtc: now, Page: 1, PageSize: 500), ct)
            .ConfigureAwait(false);
        var all = entries.Concat(staffEntries).ToList();
        var targets = new List<ScanTarget>();

        foreach (var group in all.GroupBy(entry => entry.Target ?? entry.Actor ?? "desconocido").Where(group => group.Count() >= 5))
        {
            var first = group.OrderByDescending(entry => entry.CreatedUtc).First();
            targets.Add(new ScanTarget("BRUTE_FORCE_SUSPECTED", group.Count() >= 10 ? "high" : "medium",
                first.Action == AuditActions.LoginFailed ? first.Actor : null, first.Target, first.Ip,
                $"{group.Count()} intentos fallidos en la última hora sobre '{group.Key}'",
                "user:" + group.Key.ToLowerInvariant()));
        }

        foreach (var group in all.Where(entry => !string.IsNullOrWhiteSpace(entry.Ip)).GroupBy(entry => entry.Ip!))
        {
            var distinctTargets = group.Select(entry => entry.Target ?? entry.Actor).Distinct().Count();
            if (group.Count() >= 6 && distinctTargets >= 3)
            {
                targets.Add(new ScanTarget("CREDENTIAL_STUFFING_SUSPECTED", "critical", null, null, group.Key,
                    $"{group.Count()} intentos fallidos contra {distinctTargets} cuentas desde la misma IP en la última hora",
                    "ip:" + group.Key));
            }
        }

        var existing = (await content.ListIncidentsAsync(null, null, null, 1, 200, ct).ConfigureAwait(false)).Items
            .Where(item => item.Status is "open" or "investigating" && TimeText.Parse(item.CreatedUtc) >= since).ToList();
        var created = new List<object>();
        foreach (var target in targets)
        {
            var duplicate = existing.Any(item => item.Kind == target.Kind &&
                ((target.DedupeKey.StartsWith("user:", StringComparison.Ordinal) && string.Equals(item.Username, target.Username, StringComparison.OrdinalIgnoreCase)) ||
                 (target.DedupeKey.StartsWith("ip:", StringComparison.Ordinal) && item.Ip == target.Ip)));
            if (duplicate) continue;

            var record = new IncidentRecord(Guid.NewGuid().ToString("D"), target.Kind, target.Severity, "security-scan",
                target.UserId, target.Username, null, target.Ip, target.Detail, "open", null, TimeText.FormatUtc(now), null, null, null);
            await content.InsertIncidentAsync(record, ct).ConfigureAwait(false);
            await OwnerApi.AuditAsync(context, audit, AuditActions.IncidentDetected, auth.Value, record.Id,
                $"{record.Kind} ({record.Severity}): {record.Detail}", AuditCategories.Security, ct: ct).ConfigureAwait(false);
            created.Add(MapIncident(record));
        }

        await OwnerApi.AuditAsync(context, audit, "SECURITY_SCAN", auth.Value, "security",
            $"Escaneo manual: {all.Count} intento(s) fallido(s) analizados, {created.Count} incidente(s) nuevo(s)", AuditCategories.Security, ct: ct)
            .ConfigureAwait(false);
        return Results.Json(new
        {
            ok = true,
            scannedUtc = TimeText.FormatUtc(now),
            failedLoginsAnalyzed = all.Count,
            suspectsEvaluated = targets.Count,
            created = created.ToArray()
        });
    }

    private static async Task<IResult> ExportIncidentsAsync(HttpContext context, string? severity, string? status, AdminAccessService access,
        ContentRepository content, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.SecurityView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var (items, _) = await content.ListIncidentsAsync(severity, status, null, 1, 200, ct).ConfigureAwait(false);
        var builder = new StringBuilder();
        builder.AppendLine("id,created_utc,kind,severity,status,source,username,device_id,ip,detail,notes,reviewed_by,reviewed_utc");
        foreach (var item in items)
        {
            string[] fields =
            [
                item.Id, item.CreatedUtc, item.Kind, item.Severity, item.Status, item.Source ?? string.Empty,
                item.Username ?? string.Empty, item.DeviceId ?? string.Empty,
                item.Ip is null ? string.Empty : TextRules.MaskIp(item.Ip), item.Detail, item.Notes ?? string.Empty,
                item.ReviewedBy ?? string.Empty, item.ReviewedUtc ?? string.Empty
            ];
            builder.AppendLine(string.Join(",", fields.Select(value =>
                value.Contains(',') || value.Contains('"') || value.Contains('\n')
                    ? "\"" + value.Replace("\"", "\"\"").Replace("\r", " ").Replace("\n", " ") + "\""
                    : value)));
        }

        await OwnerApi.AuditAsync(context, audit, "SECURITY_EXPORTED", auth.Value, "security_incidents",
            $"{items.Count} incidente(s) exportados a CSV", AuditCategories.Security, ct: ct).ConfigureAwait(false);
        context.Response.Headers.ContentDisposition = "attachment; filename=\"cloudmodz-incidentes.csv\"";
        return Results.File(Encoding.UTF8.GetBytes(builder.ToString()), "text/csv; charset=utf-8");
    }
}
