using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

public sealed record MaintenanceModeRequest(bool? Enabled, string? Message, DateTimeOffset? EndsUtc, bool? BlockNewActivations, bool? AllowExistingSessions);

public sealed record ModulesRequest(bool? RegistrationsEnabled, bool? ClientLoginEnabled, bool? UpdatesEnabled, bool? OptimizationsEnabled, bool? NotificationsEnabled);

public sealed record PoliciesRequest(SecurityPolicy? Security, LicensePolicy? Licenses, NotificationPolicy? Notifications);

public sealed record EmergencyRequest(string? Password, string? Reason);

public sealed record StaffCreateRequest(string? UserName, string? Password, IReadOnlyList<string>? Permissions);

public sealed record StaffUpdateRequest(IReadOnlyList<string>? Permissions, bool? IsActive);

public sealed record StaffPasswordRequest(string? NewPassword);

public sealed record AccountPasswordRequest(string? CurrentPassword, string? NewPassword);

public sealed record TwoFactorCodeRequest(string? Code);

public sealed record TwoFactorDisableRequest(string? Password, string? Code);

/// <summary>Centro de sistema: estado, kill switch, mantenimiento, backups, staff, cuenta y búsqueda global.</summary>
public static class OwnerSystemEndpoints
{
    public static void Map(RouteGroupBuilder api)
    {
        api.MapGet("/system", SystemStatusAsync);
        api.MapGet("/system/state", SystemStateAsync);
        api.MapPost("/system/maintenance", SetMaintenanceAsync);
        api.MapPost("/system/modules", SetModulesAsync);
        api.MapPut("/system/policies", SetPoliciesAsync);
        api.MapPost("/emergency/activate", ActivateEmergencyAsync);
        api.MapPost("/emergency/deactivate", DeactivateEmergencyAsync);
        api.MapPost("/maintenance/run", RunMaintenanceAsync);

        api.MapGet("/backups", ListBackupsAsync);
        api.MapPost("/backups", CreateBackupAsync);
        api.MapGet("/backups/{id}/download", DownloadBackupAsync);
        api.MapPost("/backups/verify", VerifyBackupAsync);
        api.MapPost("/backups/restore", RestoreBackupAsync);
        api.MapDelete("/backups/{id}", DeleteBackupAsync);

        api.MapGet("/staff", ListStaffAsync);
        api.MapPost("/staff", CreateStaffAsync);
        api.MapPut("/staff/{id}", UpdateStaffAsync);
        api.MapPost("/staff/{id}/block", BlockStaffAsync);
        api.MapPost("/staff/{id}/unblock", UnblockStaffAsync);
        api.MapPost("/staff/{id}/password", ResetStaffPasswordAsync);
        api.MapPost("/staff/{id}/revoke-sessions", RevokeStaffSessionsAsync);
        api.MapDelete("/staff/{id}", DeleteStaffAsync);

        api.MapGet("/account/sessions", AccountSessionsAsync);
        api.MapPost("/account/password", ChangeOwnPasswordAsync);
        api.MapPost("/account/sessions/revoke-others", RevokeOtherSessionsAsync);
        api.MapPost("/account/2fa/setup", TwoFactorSetupAsync);
        api.MapPost("/account/2fa/enable", TwoFactorEnableAsync);
        api.MapPost("/account/2fa/disable", TwoFactorDisableAsync);

        api.MapGet("/search", SearchAsync);
    }

    // --- Estado del sistema -----------------------------------------------------------------------

    private static async Task<IResult> SystemStatusAsync(HttpContext context, AdminAccessService access, MaintenanceRepository maintenance,
        SystemStateService stateService, UpdatePolicyService policy, ContentRepository content, AnalyticsRepository analytics,
        DeviceRepository devices, GitHubService gitHub, MetricsService metrics, UserRepository users, ServerOptions options,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.StatsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var state = await stateService.GetAsync(ct).ConfigureAwait(false);
        var stats = await maintenance.GetStatsAsync(ct).ConfigureAwait(false);
        var dbBytes = maintenance.DatabaseBytes();
        var snapshot = metrics.Snapshot();
        var policyState = await policy.LoadPolicyAsync(ct).ConfigureAwait(false);
        var activeStaff = await analytics.ActiveStaffAsync(ct).ConfigureAwait(false);
        var activeNotifications = (await content.ListNotificationsAsync(null, "active", ct).ConfigureAwait(false)).Count;
        var (_, optimizationsTotal) = await content.ListOptimizationsAsync(null, null, null, null, 1, 1, ct).ConfigureAwait(false);
        var openIncidents = await content.CountIncidentsAsync("open", ct).ConfigureAwait(false);
        var criticalOpen = (await content.ListIncidentsAsync("critical", "open", null, 1, 1, ct).ConfigureAwait(false)).Total;

        var ownerPasswordChanged = false;
        var totpEnabled = false;
        var ownerName = auth.Value.UserName;
        if (auth.Value.IsOwner)
        {
            var owner = await users.GetByIdAsync(auth.Value.Id, ct: ct).ConfigureAwait(false);
            totpEnabled = owner?.TotpEnabled ?? false;
            ownerPasswordChanged = await audit.HasActionForTargetAsync(AuditActions.OwnerPasswordChanged, auth.Value.Id, ct).ConfigureAwait(false);
        }

        var emergency = state.Emergency.Active;
        var maintenanceOn = state.Maintenance.Enabled;
        var updatesReady = gitHub.HasToken && state.Modules.UpdatesEnabled;

        object Component(string id, string name, string status, string detail) => new { id, name, status, detail };

        var components = new object[]
        {
            Component("api", "API", "online", $"v{ServerOptions.ServerVersion} · {stats.Users} usuario(s) · {stats.Devices} dispositivo(s)"),
            Component("database", "Base de datos", "online", $"SQLite WAL · {dbBytes} bytes · esquema v{LicenseStore.CurrentSchemaVersion}"),
            Component("licensing", "Licencias", emergency ? "emergency" : maintenanceOn ? "maintenance" :
                (state.Modules.ClientLoginEnabled && state.Modules.RegistrationsEnabled ? "online" : "degraded"),
                $"{stats.LicensesActive} activas · {stats.ActiveSessions} sesión(es) · {stats.ActiveBindings} vínculo(s)"),
            Component("updates", "Actualizaciones", !state.Modules.UpdatesEnabled ? "disabled" : updatesReady ? "online" : "degraded",
                !state.Modules.UpdatesEnabled ? "Módulo desactivado" :
                gitHub.HasToken ? "GitHub configurado" : "CLOUDMODZ_GITHUB_TOKEN no configurado (repo privado no consultable)"),
            Component("auth", "Autenticación", "online", $"{stats.Owners} owner(s) · {activeStaff} staff activo(s)"),
            Component("security", "Seguridad", emergency ? "emergency" : criticalOpen > 0 ? "degraded" : "online",
                $"{openIncidents} incidente(s) abierto(s) · {criticalOpen} crítico(s)"),
            Component("notifications", "Notificaciones", state.Modules.NotificationsEnabled ? "online" : "disabled", $"{activeNotifications} activa(s)"),
            Component("optimizations", "Optimizaciones", state.Modules.OptimizationsEnabled ? "online" : "disabled", $"{optimizationsTotal} registrada(s)")
        };

        var ownerInfo = new
        {
            userName = ownerName,
            subjectType = auth.Value.SubjectType,
            totpEnabled,
            passwordChanged = ownerPasswordChanged,
            isBootstrapAccount = string.Equals(ownerName, "FuckFivem", StringComparison.OrdinalIgnoreCase)
        };

        var versionDistribution = await analytics.VersionDistributionAsync(ct).ConfigureAwait(false);

        return Results.Json(new
        {
            serverTimeUtc = TextRules.UtcNow(),
            version = ServerOptions.ServerVersion,
            schemaVersion = LicenseStore.CurrentSchemaVersion,
            databaseBytes = dbBytes,
            uptimeSeconds = (long)(options.TimeProvider.GetUtcNow() - metrics.StartedUtc).TotalSeconds,
            stats,
            state,
            policy = new
            {
                minVersion = policyState.MinVersion,
                blockedVersions = policyState.BlockedVersions,
                updatesEnabled = policyState.UpdatesEnabled,
                mandatory = policyState.Mandatory,
                notice = policyState.Notice,
                updatedBy = policyState.UpdatedBy,
                updatedUtc = TimeText.FormatUtc(policyState.UpdatedUtc)
            },
            components,
            owner = ownerInfo,
            counts = new
            {
                activeStaff,
                openIncidents,
                criticalOpen,
                activeNotifications,
                optimizations = optimizationsTotal,
                githubWhitelist = stats.GitHubWhitelist,
                versions = versionDistribution.Select(item => new { version = item.Name, devices = item.Value }).ToArray()
            },
            github = new
            {
                repository = ServerOptions.OfficialRepository,
                tokenConfigured = gitHub.HasToken,
                whitelist = stats.GitHubWhitelist
            },
            api = snapshot,
            activeSessions = stats.ActiveSessions,
            devicesOnline = stats.Devices
        });
    }

    private static async Task<IResult> SystemStateAsync(HttpContext context, AdminAccessService access, SystemStateService state,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, AdminPermissions.StatsView, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        return Results.Json(new { state = await state.GetAsync(ct).ConfigureAwait(false), serverTimeUtc = TextRules.UtcNow() });
    }

    // --- Mutaciones exclusivas del owner ----------------------------------------------------------

    private static async Task<IResult> SetMaintenanceAsync(HttpContext context, MaintenanceModeRequest? request, AdminAccessService access,
        SystemStateService state, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var current = await state.GetAsync(ct).ConfigureAwait(false);
        var result = await state.SetMaintenanceAsync(auth.Value.UserName, request.Enabled ?? false, request.Message, request.EndsUtc,
            request.BlockNewActivations ?? current.Maintenance.BlockNewActivations,
            request.AllowExistingSessions ?? current.Maintenance.AllowExistingSessions,
            TextRules.ClientIp(context), context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> SetModulesAsync(HttpContext context, ModulesRequest? request, AdminAccessService access,
        SystemStateService state, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var current = await state.GetAsync(ct).ConfigureAwait(false);
        var modules = new ModuleState(
            request.RegistrationsEnabled ?? current.Modules.RegistrationsEnabled,
            request.ClientLoginEnabled ?? current.Modules.ClientLoginEnabled,
            request.UpdatesEnabled ?? current.Modules.UpdatesEnabled,
            request.OptimizationsEnabled ?? current.Modules.OptimizationsEnabled,
            request.NotificationsEnabled ?? current.Modules.NotificationsEnabled);
        var result = await state.SetModulesAsync(auth.Value.UserName, modules, TextRules.ClientIp(context), context.TraceIdentifier, ct)
            .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> SetPoliciesAsync(HttpContext context, PoliciesRequest? request, AdminAccessService access,
        SystemStateService state, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await state.SetPoliciesAsync(auth.Value.UserName, request.Security, request.Licenses, request.Notifications,
            TextRules.ClientIp(context), context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ActivateEmergencyAsync(HttpContext context, EmergencyRequest? request, AdminAccessService access,
        SystemStateService state, UserRepository users, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var owner = await users.GetByIdAsync(auth.Value.Id, ct: ct).ConfigureAwait(false);
        if (owner is null) return ApiErrors.NotFound(context, "ACCOUNT_NOT_FOUND", "El owner no existe.");
        var result = await state.SetEmergencyAsync(owner, request.Password, request.Reason, true, TextRules.ClientIp(context),
            context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> DeactivateEmergencyAsync(HttpContext context, EmergencyRequest? request, AdminAccessService access,
        SystemStateService state, UserRepository users, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var owner = await users.GetByIdAsync(auth.Value.Id, ct: ct).ConfigureAwait(false);
        if (owner is null) return ApiErrors.NotFound(context, "ACCOUNT_NOT_FOUND", "El owner no existe.");
        var result = await state.SetEmergencyAsync(owner, request.Password, request.Reason, false, TextRules.ClientIp(context),
            context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> RunMaintenanceAsync(HttpContext context, ReasonRequest? request, AdminAccessService access,
        MaintenanceRepository maintenance, SystemStateService stateService, LicenseService licenses, AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);

        var state = await stateService.GetAsync(ct).ConfigureAwait(false);
        var before = maintenance.DatabaseBytes();
        var now = DateTimeOffset.UtcNow;
        var expiredLicenses = await licenses.ExpireDueAsync(ct).ConfigureAwait(false);
        var sessions = await maintenance.PurgeSessionsAsync(ct).ConfigureAwait(false);
        var heartbeats = await maintenance.PurgeHeartbeatsAsync(now.AddDays(-state.Security.HeartbeatRetentionDays), ct).ConfigureAwait(false);
        var history = await maintenance.PurgeUpdateHistoryAsync(now.AddDays(-state.Security.HeartbeatRetentionDays), ct).ConfigureAwait(false);
        var auditPurged = await maintenance.PurgeAuditAsync(now.AddDays(-state.Security.AuditRetentionDays), ct).ConfigureAwait(false);
        await maintenance.OptimizeAsync(ct).ConfigureAwait(false);
        var after = maintenance.DatabaseBytes();

        var summary = new
        {
            ok = true,
            expiredLicenses,
            sessionsPurged = sessions,
            heartbeatsPurged = heartbeats,
            updateHistoryPurged = history,
            auditPurged,
            bytesBefore = before,
            bytesAfter = after,
            bytesReclaimed = Math.Max(0, before - after),
            completedUtc = TextRules.UtcNow()
        };
        await OwnerApi.AuditAsync(context, audit, AuditActions.MaintenanceRun, auth.Value, "database",
            $"Mantenimiento general: {sessions} sesiones, {heartbeats} heartbeats, {history} historial, {auditPurged} auditoría, {expiredLicenses} licencias expiradas; {before}->{after} bytes",
            AuditCategories.Server, reason: request?.Reason, ct: ct).ConfigureAwait(false);
        return Results.Json(summary);
    }

    // --- Backups ---------------------------------------------------------------------------------

    private static async Task<IResult> ListBackupsAsync(HttpContext context, AdminAccessService access, BackupService backups, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var items = await backups.ListAsync(ct).ConfigureAwait(false);
        return Results.Json(new
        {
            items = items.Select(item => new
            {
                id = item.Id,
                fileName = item.FileName,
                sizeBytes = item.SizeBytes,
                sha256 = item.Sha256,
                encrypted = item.Encrypted,
                kind = item.Kind,
                createdUtc = item.CreatedUtc,
                createdBy = item.CreatedBy,
                downloadUrl = $"/api/v1/backups/{item.Id}/download"
            }).ToArray(),
            encryption = "AES-256-GCM (clave derivada del secreto del servidor)"
        });
    }

    private static async Task<IResult> CreateBackupAsync(HttpContext context, AdminAccessService access, BackupService backups, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await backups.CreateAsync("manual", auth.Value.UserName, TextRules.ClientIp(context), ct: ct).ConfigureAwait(false);
        if (!result.Ok || result.Value is null) return result.ToHttpResult(context);
        var record = result.Value;
        return Results.Json(new
        {
            ok = true,
            backup = new
            {
                id = record.Id,
                fileName = record.FileName,
                sizeBytes = record.SizeBytes,
                sha256 = record.Sha256,
                encrypted = true,
                kind = record.Kind,
                createdUtc = record.CreatedUtc,
                downloadUrl = $"/api/v1/backups/{record.Id}/download"
            }
        }, statusCode: StatusCodes.Status201Created);
    }

    private static async Task<IResult> DownloadBackupAsync(HttpContext context, string id, AdminAccessService access, BackupService backups,
        AuditRepository audit, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await backups.ReadAsync(id, ct).ConfigureAwait(false);
        if (!result.Ok || result.Value.Bytes is null) return result.ToHttpResult(context);

        await OwnerApi.AuditAsync(context, audit, AuditActions.BackupDownloaded, auth.Value, id,
            $"Copia descargada: {result.Value.FileName}", AuditCategories.Backups, ct: ct).ConfigureAwait(false);
        context.Response.Headers.ContentDisposition = $"attachment; filename=\"{result.Value.FileName}\"";
        return Results.File(result.Value.Bytes, "application/octet-stream");
    }

    private static async Task<IResult> DeleteBackupAsync(HttpContext context, string id, AdminAccessService access, BackupService backups,
        CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await backups.DeleteAsync(auth.Value.UserName, id, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<(byte[]? Bytes, string? Error)> ReadBackupUploadAsync(HttpContext context, CancellationToken ct)
    {
        if (!context.Request.HasFormContentType) return (null, "Envía la copia como multipart/form-data con el campo 'file'.");
        if (context.Request.ContentLength is > 64 * 1024 * 1024) return (null, "El archivo supera el máximo de 64 MB.");
        var form = await context.Request.ReadFormAsync(ct).ConfigureAwait(false);
        var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
        if (file is null || file.Length == 0) return (null, "Selecciona un archivo de copia (.cmzbak).");
        if (file.Length > 64 * 1024 * 1024) return (null, "El archivo supera el máximo de 64 MB.");
        using var memory = new MemoryStream();
        await file.CopyToAsync(memory, ct).ConfigureAwait(false);
        return (memory.ToArray(), null);
    }

    private static async Task<IResult> VerifyBackupAsync(HttpContext context, AdminAccessService access, BackupService backups, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var (bytes, error) = await ReadBackupUploadAsync(context, ct).ConfigureAwait(false);
        if (bytes is null) return ApiErrors.BadRequest(context, "INVALID_UPLOAD", error ?? "Archivo no válido.");

        var form = await context.Request.ReadFormAsync(ct).ConfigureAwait(false);
        var result = await backups.VerifyUploadAsync(form["password"].ToString(), auth.Value.Id, bytes, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> RestoreBackupAsync(HttpContext context, AdminAccessService access, BackupService backups,
        CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var (bytes, error) = await ReadBackupUploadAsync(context, ct).ConfigureAwait(false);
        if (bytes is null) return ApiErrors.BadRequest(context, "INVALID_UPLOAD", error ?? "Archivo no válido.");

        var form = await context.Request.ReadFormAsync(ct).ConfigureAwait(false);
        var result = await backups.RestoreUploadAsync(form["password"].ToString(), form["confirmation"].ToString(), bytes,
            auth.Value.Id, auth.Value.UserName, TextRules.ClientIp(context), context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    // --- Staff -----------------------------------------------------------------------------------

    private static async Task<IResult> ListStaffAsync(HttpContext context, AdminAccessService access, ControlCenterRepository control,
        CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var staff = await control.ListStaffAsync(ct).ConfigureAwait(false);
        return Results.Json(new
        {
            items = staff.Select(item => new
            {
                id = item.Id,
                userName = item.UserName,
                isActive = item.IsActive,
                isBlocked = item.IsBlocked,
                permissions = item.Permissions,
                createdUtc = TimeText.FormatUtc(item.CreatedUtc),
                createdBy = item.CreatedBy,
                lastSeenUtc = TimeText.FormatUtc(item.LastSeenUtc),
                totpEnabled = item.TotpEnabled,
                failedAttempts = item.FailedAttempts,
                lockoutUntil = TimeText.FormatUtc(item.LockoutUntil)
            }).ToArray(),
            availablePermissions = AdminPermissions.All
        });
    }

    private static async Task<IResult> CreateStaffAsync(HttpContext context, StaffCreateRequest? request, AdminAccessService access,
        CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await access.CreateStaffAsync(auth.Value.UserName, request.UserName, request.Password, request.Permissions,
            TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.Ok ? Results.Json(result.Value, statusCode: StatusCodes.Status201Created) : result.ToHttpResult(context);
    }

    private static async Task<IResult> UpdateStaffAsync(HttpContext context, string id, StaffUpdateRequest? request, AdminAccessService access,
        CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await access.UpdateStaffAsync(auth.Value.UserName, id, request.Permissions, request.IsActive,
            TextRules.ClientIp(context), context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> BlockStaffAsync(HttpContext context, string id, AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.SetStaffBlockedAsync(auth.Value.UserName, id, true, TextRules.ClientIp(context), context.TraceIdentifier, ct)
            .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> UnblockStaffAsync(HttpContext context, string id, AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.SetStaffBlockedAsync(auth.Value.UserName, id, false, TextRules.ClientIp(context), context.TraceIdentifier, ct)
            .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> ResetStaffPasswordAsync(HttpContext context, string id, StaffPasswordRequest? request,
        AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.ResetStaffPasswordAsync(auth.Value.UserName, id, request?.NewPassword, TextRules.ClientIp(context),
            context.TraceIdentifier, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> RevokeStaffSessionsAsync(HttpContext context, string id, AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.RevokeStaffSessionsAsync(auth.Value.UserName, id, TextRules.ClientIp(context), context.TraceIdentifier, ct)
            .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> DeleteStaffAsync(HttpContext context, string id, AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.AuthOwner(context, access, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.DeleteStaffAsync(auth.Value.UserName, id, TextRules.ClientIp(context), context.TraceIdentifier, ct)
            .ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    // --- Cuenta propia ---------------------------------------------------------------------------

    private static async Task<IResult> AccountSessionsAsync(HttpContext context, AdminAccessService access,
        UserRepository users, ControlCenterRepository control, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var principal = auth.Value;
        var sessions = await access.ListOwnSessionsAsync(principal, ct).ConfigureAwait(false);
        var totpEnabled = false;
        var passwordChanged = false;
        if (principal.IsOwner)
        {
            var owner = await users.GetByIdAsync(principal.Id, ct: ct).ConfigureAwait(false);
            totpEnabled = owner?.TotpEnabled ?? false;
        }
        else
        {
            var staff = await control.GetStaffByIdAsync(principal.Id, ct).ConfigureAwait(false);
            totpEnabled = staff?.TotpEnabled ?? false;
        }

        return Results.Json(new
        {
            sessions,
            totpEnabled,
            passwordChanged,
            account = new { id = principal.Id, userName = principal.UserName, subjectType = principal.SubjectType, isOwner = principal.IsOwner, permissions = principal.Permissions }
        });
    }

    private static async Task<IResult> ChangeOwnPasswordAsync(HttpContext context, AccountPasswordRequest? request, AdminAccessService access,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        if (request is null) return ApiErrors.BadRequest(context, "INVALID_BODY", "Falta el cuerpo JSON.");

        var result = await access.ChangeOwnPasswordAsync(auth.Value, request.CurrentPassword, request.NewPassword,
            TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.Ok ? Results.Json(new { ok = true }) : result.ToHttpResult(context);
    }

    private static async Task<IResult> RevokeOtherSessionsAsync(HttpContext context, AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var revoked = await access.RevokeOtherOwnSessionsAsync(auth.Value, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return Results.Json(new { ok = true, revoked });
    }

    private static async Task<IResult> TwoFactorSetupAsync(HttpContext context, AdminAccessService access, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.BeginTwoFactorAsync(auth.Value, ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> TwoFactorEnableAsync(HttpContext context, TwoFactorCodeRequest? request, AdminAccessService access,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.ConfirmTwoFactorAsync(auth.Value, request?.Code, TextRules.ClientIp(context), ct).ConfigureAwait(false);
        return result.ToHttpResult(context);
    }

    private static async Task<IResult> TwoFactorDisableAsync(HttpContext context, TwoFactorDisableRequest? request, AdminAccessService access,
        CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var result = await access.DisableTwoFactorAsync(auth.Value, request?.Password, request?.Code, TextRules.ClientIp(context), ct)
            .ConfigureAwait(false);
        return result.Ok ? Results.Json(new { ok = true }) : result.ToHttpResult(context);
    }

    // --- Búsqueda global -------------------------------------------------------------------------

    private static async Task<IResult> SearchAsync(HttpContext context, string? q, AdminAccessService access, UserRepository users,
        LicenseRepository licenses, DeviceRepository devices, ControlCenterRepository control, ContentRepository content,
        UpdatePolicyService policy, CancellationToken ct)
    {
        var auth = await OwnerApi.Auth(context, access, null, ct).ConfigureAwait(false);
        if (!auth.Ok || auth.Value is null) return auth.ToHttpResult(context);
        var principal = auth.Value;
        var term = q?.Trim() ?? string.Empty;
        if (term.Length < 2)
            return Results.Json(new { query = term, users = Array.Empty<object>(), licenses = Array.Empty<object>(), devices = Array.Empty<object>(), staff = Array.Empty<object>(), notifications = Array.Empty<object>(), optimizations = Array.Empty<object>(), incidents = Array.Empty<object>() });

        object[] userRows = [];
        if (principal.Has(AdminPermissions.UsersView))
        {
            var list = await users.ListAsync(term, false, "", ct).ConfigureAwait(false);
            userRows = list.Take(5).Select(item => (object)new
            {
                id = item.Id, title = item.UserName,
                subtitle = (item.IsBlocked ? "bloqueado · " : item.IsSuspended ? "suspendido · " : string.Empty) + (item.LicenseKeyMasked ?? "sin licencia"),
                status = item.IsBlocked ? "blocked" : item.IsSuspended ? "suspended" : "active"
            }).ToArray();
        }

        object[] licenseRows = [];
        if (principal.Has(AdminPermissions.KeysView))
        {
            var result = await licenses.ListAsync(term, null, 1, 5, ct).ConfigureAwait(false);
            licenseRows = result.Items.Select(row => (object)new
            {
                id = row.License.Id, title = row.License.KeyMasked, subtitle = $"{row.License.Status} · {row.License.Plan}",
                status = row.License.Status
            }).ToArray();
        }

        object[] deviceRows = [];
        if (principal.Has(AdminPermissions.DevicesView))
        {
            var list = await devices.ListDevicesAsync(term, 5, ct).ConfigureAwait(false);
            deviceRows = list.Select(row => (object)new
            {
                id = row.DeviceId, title = row.DeviceId,
                subtitle = (row.UserName ?? "sin usuario") + " · " + (row.AppVersion ?? "versión desconocida"),
                status = row.BlockedBindings > 0 ? "blocked" : "active"
            }).ToArray();
        }

        object[] staffRows = [];
        if (principal.IsOwner)
        {
            var list = await control.ListStaffAsync(ct).ConfigureAwait(false);
            staffRows = list.Where(item => item.UserName.Contains(term, StringComparison.OrdinalIgnoreCase)).Take(5)
                .Select(item => (object)new
                {
                    id = item.Id, title = item.UserName,
                    subtitle = $"{item.Permissions.Count} permiso(s) · {(item.IsBlocked ? "bloqueado" : item.IsActive ? "activo" : "inactivo")}",
                    status = item.IsBlocked ? "blocked" : item.IsActive ? "active" : "inactive"
                }).ToArray();
        }

        object[] notificationRows = [];
        if (principal.Has(AdminPermissions.NotificationsManage))
        {
            var list = await content.ListNotificationsAsync(term, null, ct).ConfigureAwait(false);
            notificationRows = list.Take(5).Select(item => (object)new
            {
                id = item.Id, title = item.Title, subtitle = $"{item.Priority} · {item.Status} · {item.Audience}", status = item.Status
            }).ToArray();
        }

        object[] optimizationRows = [];
        if (principal.Has(AdminPermissions.OptimizationsView))
        {
            var (items, _) = await content.ListOptimizationsAsync(term, null, null, null, 1, 5, ct).ConfigureAwait(false);
            optimizationRows = items.Select(item => (object)new
            {
                id = item.Id, title = item.Name, subtitle = $"{item.Category} · {item.Status}", status = item.Status
            }).ToArray();
        }

        object[] incidentRows = [];
        if (principal.Has(AdminPermissions.SecurityView))
        {
            var (items, _) = await content.ListIncidentsAsync(null, null, term, 1, 5, ct).ConfigureAwait(false);
            incidentRows = items.Select(item => (object)new
            {
                id = item.Id, title = item.Kind, subtitle = $"{item.Severity} · {item.Status} · {item.Detail}", status = item.Status
            }).ToArray();
        }

        return Results.Json(new
        {
            query = term,
            users = userRows,
            licenses = licenseRows,
            devices = deviceRows,
            staff = staffRows,
            notifications = notificationRows,
            optimizations = optimizationRows,
            incidents = incidentRows
        });
    }
}
