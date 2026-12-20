using System.Text.Json;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

public sealed record EmergencyState(
    bool Active,
    string? Reason,
    string? ActivatedBy,
    string? ActivatedUtc,
    string? DeactivatedBy,
    string? DeactivatedUtc);

public sealed record MaintenanceState(
    bool Enabled,
    string Message,
    string? EndsUtc,
    bool BlockNewActivations,
    bool AllowExistingSessions,
    string? UpdatedBy,
    string? UpdatedUtc);

public sealed record ModuleState(
    bool RegistrationsEnabled,
    bool ClientLoginEnabled,
    bool UpdatesEnabled,
    bool OptimizationsEnabled,
    bool NotificationsEnabled = true);

public sealed record SecurityPolicy(
    int MaxFailedAttempts,
    int LockoutMinutes,
    int SessionDays,
    int AuditRetentionDays,
    int HeartbeatRetentionDays,
    int OfflineGraceHours);

public sealed record LicensePolicy(int DefaultMaxDevices, int MaxDevicesCeiling);

public sealed record NotificationPolicy(int DefaultExpiryDays, bool AutoNotifyMaintenance);

public sealed record SystemState(
    EmergencyState Emergency,
    MaintenanceState Maintenance,
    ModuleState Modules,
    SecurityPolicy Security,
    LicensePolicy Licenses,
    NotificationPolicy Notifications)
{
    public static SystemState Default { get; } = new(
        new EmergencyState(false, null, null, null, null, null),
        new MaintenanceState(false, string.Empty, null, true, true, null, null),
        new ModuleState(true, true, true, true, true),
        new SecurityPolicy(5, 15, 30, 180, 30, 72),
        new LicensePolicy(1, 10),
        new NotificationPolicy(14, true));
}

public enum ClientOperation
{
    Register,
    Login,
    Activate,
    Validate,
    ReleaseDevice,
    Updates,
    Optimizations,
    Notifications
}

/// <summary>
/// Estado global del servicio: kill switch de emergencia, modo mantenimiento, módulos y políticas. Vive
/// en la base de datos (no en el EXE) y se consulta en cada operación sensible del backend.
/// </summary>
public sealed class SystemStateService
{
    private const string StateKey = "system.state.v1";
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly ControlCenterRepository _repository;
    private readonly AuditRepository _audit;
    private readonly ContentRepository _content;
    private readonly PasswordHasher _hasher;
    private readonly DeviceRepository _devices;
    private readonly TimeProvider _clock;

    public SystemStateService(ControlCenterRepository repository, AuditRepository audit, ContentRepository content,
        PasswordHasher hasher, DeviceRepository devices, TimeProvider clock)
    {
        _repository = repository;
        _audit = audit;
        _content = content;
        _hasher = hasher;
        _devices = devices;
        _clock = clock;
    }

    public async Task<SystemState> GetAsync(CancellationToken ct = default)
    {
        var json = await _repository.GetSettingAsync(StateKey, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(json)) return SystemState.Default;
        try
        {
            var parsed = JsonSerializer.Deserialize<SystemState>(json, JsonOptions);
            return parsed ?? SystemState.Default;
        }
        catch (JsonException)
        {
            return SystemState.Default;
        }
    }

    public Task SaveAsync(SystemState state, string actor, CancellationToken ct = default) =>
        _repository.SetSettingAsync(StateKey, JsonSerializer.Serialize(state, JsonOptions), actor, ct);

    /// <summary>
    /// Comprueba si la operación del cliente está permitida ahora mismo. Devuelve el fallo tipado para que
    /// los endpoints respondan con el código correcto (emergencia, mantenimiento o módulo desactivado).
    /// </summary>
    public async Task<ServiceResult<bool>> CheckClientAsync(ClientOperation operation, CancellationToken ct = default)
    {
        var state = await GetAsync(ct).ConfigureAwait(false);
        return Evaluate(state, operation);
    }

    public static ServiceResult<bool> Evaluate(SystemState state, ClientOperation operation)
    {
        if (state.Emergency.Active)
        {
            return ServiceResult<bool>.Fail(StatusCodes.Status423Locked, "EMERGENCY_STOP",
                "El servicio está temporalmente en pausa por una emergencia de seguridad. Inténtalo más tarde.");
        }

        if (state.Maintenance.Enabled)
        {
            var message = string.IsNullOrWhiteSpace(state.Maintenance.Message)
                ? "El servicio está en mantenimiento. Vuelve a intentarlo en unos minutos."
                : state.Maintenance.Message.Trim();
            if (operation is ClientOperation.Register or ClientOperation.Login or ClientOperation.Activate && state.Maintenance.BlockNewActivations)
                return ServiceResult<bool>.Fail(StatusCodes.Status503ServiceUnavailable, "MAINTENANCE", message);
            if (operation == ClientOperation.Validate && !state.Maintenance.AllowExistingSessions)
                return ServiceResult<bool>.Fail(StatusCodes.Status503ServiceUnavailable, "MAINTENANCE", message);
        }

        var modules = state.Modules;
        var failure = operation switch
        {
            ClientOperation.Register when !modules.RegistrationsEnabled =>
                ServiceResult<bool>.Fail(StatusCodes.Status503ServiceUnavailable, "REGISTRATIONS_DISABLED", "El registro de cuentas nuevas está desactivado temporalmente."),
            ClientOperation.Login when !modules.ClientLoginEnabled =>
                ServiceResult<bool>.Fail(StatusCodes.Status503ServiceUnavailable, "LOGIN_DISABLED", "El acceso de clientes está desactivado temporalmente."),
            ClientOperation.Updates when !modules.UpdatesEnabled =>
                ServiceResult<bool>.Fail(StatusCodes.Status503ServiceUnavailable, "UPDATES_DISABLED", "Las actualizaciones están desactivadas temporalmente."),
            ClientOperation.Optimizations when !modules.OptimizationsEnabled =>
                ServiceResult<bool>.Fail(StatusCodes.Status503ServiceUnavailable, "OPTIMIZATIONS_DISABLED", "Las optimizaciones están desactivadas temporalmente."),
            _ => ServiceResult<bool>.Success(true)
        };
        return failure;
    }

    /// <summary>Aviso de mantenimiento para incluir en las respuestas que siguen permitidas.</summary>
    public static string? MaintenanceNotice(SystemState state) =>
        state.Maintenance.Enabled
            ? (string.IsNullOrWhiteSpace(state.Maintenance.Message)
                ? "El servicio está en mantenimiento. Algunas operaciones pueden fallar."
                : state.Maintenance.Message.Trim())
            : null;

    public async Task<ServiceResult<EmergencyState>> SetEmergencyAsync(UserRecord owner, string? password, string? reason, bool activate, string? ip, string? requestId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(password) || !_hasher.Verify(password, owner.PasswordHash, owner.PasswordSalt, owner.Iterations))
            return ServiceResult<EmergencyState>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "La contraseña del owner no es correcta.");

        var trimmedReason = reason?.Trim();
        if (string.IsNullOrWhiteSpace(trimmedReason) || trimmedReason.Length < 8)
            return ServiceResult<EmergencyState>.Fail(StatusCodes.Status400BadRequest, "REASON_REQUIRED", "Escribe un motivo de al menos 8 caracteres.");
        if (trimmedReason.Length > 500)
            return ServiceResult<EmergencyState>.Fail(StatusCodes.Status400BadRequest, "REASON_TOO_LONG", "El motivo no puede superar 500 caracteres.");

        var state = await GetAsync(ct).ConfigureAwait(false);
        var now = TimeText.FormatUtc(_clock.GetUtcNow());

        if (activate)
        {
            if (state.Emergency.Active)
                return ServiceResult<EmergencyState>.Fail(StatusCodes.Status409Conflict, "EMERGENCY_ALREADY_ACTIVE", "El kill switch ya está activado.");

            var emergency = new EmergencyState(true, trimmedReason, owner.UserName, now, null, null);
            var updated = state with { Emergency = emergency };
            await SaveAsync(updated, owner.UserName, ct).ConfigureAwait(false);
            var revoked = await _devices.RevokeLicensingSessionsAsync(ct).ConfigureAwait(false);

            await _audit.WriteRichAsync(new AuditWrite(AuditActions.EmergencyActivated, owner.UserName, "system",
                $"Kill switch activado; {revoked} sesión(es) de clientes revocadas", ip, Category: AuditCategories.Emergency,
                Role: "owner", OldValue: "inactive", NewValue: "active", Reason: trimmedReason, RequestId: requestId), ct).ConfigureAwait(false);
            await RecordIncidentAsync("EMERGENCY_KILL_SWITCH", "critical", "owner", null, owner.UserName, null, ip,
                "Kill switch activado: " + trimmedReason, ct).ConfigureAwait(false);

            return ServiceResult<EmergencyState>.Success(emergency);
        }

        if (!state.Emergency.Active)
            return ServiceResult<EmergencyState>.Fail(StatusCodes.Status409Conflict, "EMERGENCY_NOT_ACTIVE", "El kill switch no está activado.");

        var deactivated = state.Emergency with { Active = false, DeactivatedBy = owner.UserName, DeactivatedUtc = now };
        var next = state with { Emergency = deactivated };
        await SaveAsync(next, owner.UserName, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.EmergencyDeactivated, owner.UserName, "system",
            "Kill switch desactivado", ip, Category: AuditCategories.Emergency, Role: "owner",
            OldValue: "active", NewValue: "inactive", Reason: trimmedReason, RequestId: requestId), ct).ConfigureAwait(false);

        return ServiceResult<EmergencyState>.Success(deactivated);
    }

    public async Task<ServiceResult<MaintenanceState>> SetMaintenanceAsync(string actor, bool enabled, string? message, DateTimeOffset? endsUtc,
        bool blockNewActivations, bool allowExistingSessions, string? ip, string? requestId, CancellationToken ct = default)
    {
        if (message is { Length: > 500 })
            return ServiceResult<MaintenanceState>.Fail(StatusCodes.Status400BadRequest, "MESSAGE_TOO_LONG", "El mensaje no puede superar 500 caracteres.");
        if (endsUtc is { } ends && ends <= _clock.GetUtcNow())
            return ServiceResult<MaintenanceState>.Fail(StatusCodes.Status400BadRequest, "INVALID_END", "La fecha estimada de fin debe estar en el futuro.");

        var state = await GetAsync(ct).ConfigureAwait(false);
        var now = TimeText.FormatUtc(_clock.GetUtcNow());
        var previous = state.Maintenance;
        var maintenance = new MaintenanceState(enabled, enabled ? (message?.Trim() ?? string.Empty) : string.Empty,
            enabled ? TimeText.FormatUtc(endsUtc) : null, enabled && blockNewActivations, enabled && allowExistingSessions,
            actor, now);
        var updated = state with { Maintenance = maintenance };
        await SaveAsync(updated, actor, ct).ConfigureAwait(false);

        await _audit.WriteRichAsync(new AuditWrite(AuditActions.MaintenanceChanged, actor, "system",
            enabled ? "Modo mantenimiento activado" : "Modo mantenimiento desactivado", ip,
            Category: AuditCategories.Configuration, Role: "owner",
            OldValue: previous.Enabled ? "enabled" : "disabled", NewValue: enabled ? "enabled" : "disabled",
            RequestId: requestId), ct).ConfigureAwait(false);

        if (enabled && state.Notifications.AutoNotifyMaintenance)
        {
            var notice = new NotificationRecord(Guid.NewGuid().ToString("D"), "Mantenimiento programado",
                string.IsNullOrWhiteSpace(message) ? "El servicio está en mantenimiento. Volveremos pronto." : message.Trim(),
                "warning", "all", null, "active", now, actor, now, now, TimeText.FormatUtc(endsUtc));
            await _content.InsertNotificationAsync(notice, ct).ConfigureAwait(false);
        }

        return ServiceResult<MaintenanceState>.Success(maintenance);
    }

    public async Task<ServiceResult<ModuleState>> SetModulesAsync(string actor, ModuleState modules, string? ip, string? requestId, CancellationToken ct = default)
    {
        var state = await GetAsync(ct).ConfigureAwait(false);
        var previous = state.Modules;
        await SaveAsync(state with { Modules = modules }, actor, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.ModulesChanged, actor, "system",
            "Módulos actualizados", ip, Category: AuditCategories.Configuration, Role: "owner",
            OldValue: JsonSerializer.Serialize(previous, JsonOptions), NewValue: JsonSerializer.Serialize(modules, JsonOptions),
            RequestId: requestId), ct).ConfigureAwait(false);
        return ServiceResult<ModuleState>.Success(modules);
    }

    public async Task<ServiceResult<SystemState>> SetPoliciesAsync(string actor, SecurityPolicy? security, LicensePolicy? licenses,
        NotificationPolicy? notifications, string? ip, string? requestId, CancellationToken ct = default)
    {
        var state = await GetAsync(ct).ConfigureAwait(false);
        if (security is not null)
        {
            if (security.MaxFailedAttempts is < 3 or > 10)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "maxFailedAttempts debe estar entre 3 y 10.");
            if (security.LockoutMinutes is < 1 or > 120)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "lockoutMinutes debe estar entre 1 y 120.");
            if (security.SessionDays is < 1 or > 90)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "sessionDays debe estar entre 1 y 90.");
            if (security.AuditRetentionDays is < 7 or > 3650)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "auditRetentionDays debe estar entre 7 y 3650.");
            if (security.HeartbeatRetentionDays is < 7 or > 3650)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "heartbeatRetentionDays debe estar entre 7 y 3650.");
            if (security.OfflineGraceHours is < 1 or > 720)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "offlineGraceHours debe estar entre 1 y 720.");
            state = state with { Security = security };
        }

        if (licenses is not null)
        {
            if (licenses.DefaultMaxDevices is < 1 or > 10 || licenses.MaxDevicesCeiling is < 1 or > 10)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "Los límites de dispositivos deben estar entre 1 y 10.");
            if (licenses.DefaultMaxDevices > licenses.MaxDevicesCeiling)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "El límite por defecto no puede superar el máximo permitido.");
            state = state with { Licenses = licenses };
        }

        if (notifications is not null)
        {
            if (notifications.DefaultExpiryDays is < 0 or > 365)
                return ServiceResult<SystemState>.Fail(StatusCodes.Status400BadRequest, "INVALID_POLICY", "defaultExpiryDays debe estar entre 0 y 365.");
            state = state with { Notifications = notifications };
        }

        var previous = await GetAsync(ct).ConfigureAwait(false);
        await SaveAsync(state, actor, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.SettingsChanged, actor, "system",
            "Políticas del sistema actualizadas", ip, Category: AuditCategories.Configuration, Role: "owner",
            OldValue: JsonSerializer.Serialize(new { previous.Security, previous.Licenses, previous.Notifications }, JsonOptions),
            NewValue: JsonSerializer.Serialize(new { state.Security, state.Licenses, state.Notifications }, JsonOptions),
            RequestId: requestId), ct).ConfigureAwait(false);
        return ServiceResult<SystemState>.Success(state);
    }

    private Task RecordIncidentAsync(string kind, string severity, string? source, string? userId, string? username, string? deviceId,
        string? ip, string detail, CancellationToken ct) =>
        _content.InsertIncidentAsync(new IncidentRecord(Guid.NewGuid().ToString("D"), kind, severity, source, userId, username,
            deviceId, ip, detail, "open", null, TimeText.FormatUtc(_clock.GetUtcNow()), null, null, null), ct);
}
