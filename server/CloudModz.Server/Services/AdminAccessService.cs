using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

/// <summary>Permisos granulares que el owner puede conceder a un administrador secundario.</summary>
public static class AdminPermissions
{
    public const string UsersView = "users.view";
    public const string UsersManage = "users.manage";
    public const string KeysView = "keys.view";
    public const string KeysGenerate = "keys.generate";
    public const string KeysManage = "keys.manage";
    public const string KeysRevoke = "keys.revoke";
    public const string DevicesView = "devices.view";
    public const string DevicesManage = "devices.manage";
    public const string StatsView = "stats.view";
    public const string LogsView = "logs.view";
    public const string NotificationsManage = "notifications.manage";
    public const string UpdatesView = "updates.view";
    public const string UpdatesManage = "updates.manage";
    public const string OptimizationsView = "optimizations.view";
    public const string OptimizationsManage = "optimizations.manage";
    public const string SecurityView = "security.view";

    public static readonly string[] All =
    [
        UsersView, UsersManage, KeysView, KeysGenerate, KeysManage, KeysRevoke, DevicesView, DevicesManage,
        StatsView, LogsView, NotificationsManage, UpdatesView, UpdatesManage, OptimizationsView, OptimizationsManage, SecurityView
    ];

    public static bool IsKnown(string? permission) =>
        !string.IsNullOrWhiteSpace(permission) && All.Contains(permission, StringComparer.Ordinal);
}

/// <summary>Identidad administrativa autenticada: owner (tabla users) o staff (tabla staff).</summary>
public sealed record AdminPrincipal(
    string SubjectType,
    string Id,
    string UserName,
    bool IsOwner,
    IReadOnlyList<string> Permissions,
    string TokenHash)
{
    public bool Has(string permission) => IsOwner || Permissions.Contains(permission, StringComparer.Ordinal);
}

public sealed record StaffView(
    string Id,
    string UserName,
    bool IsActive,
    bool IsBlocked,
    IReadOnlyList<string> Permissions,
    string? CreatedUtc,
    string? CreatedBy,
    string? LastSeenUtc,
    bool TotpEnabled,
    string? LockoutUntil,
    int FailedAttempts);

public sealed record StaffLoginResult(string Token, string ExpiresUtc, StaffView Staff);

public sealed record TwoFactorSetup(string Secret, string OtpAuthUri);

public sealed record TwoFactorActivation(IReadOnlyList<string> RecoveryCodes);

/// <summary>
/// Autorización de administración con RBAC. El owner conserva todos los permisos y las operaciones
/// exclusivas; el staff solo puede lo que su lista de permisos concede, comprobado en cada petición.
/// </summary>
public sealed class AdminAccessService
{
    private readonly SessionService _sessions;
    private readonly UserRepository _users;
    private readonly ControlCenterRepository _staff;
    private readonly PasswordHasher _hasher;
    private readonly TotpService _totp;
    private readonly AuditRepository _audit;
    private readonly SystemStateService _state;
    private readonly ServerOptions _options;
    private readonly TimeProvider _clock;

    public AdminAccessService(SessionService sessions, UserRepository users, ControlCenterRepository staff,
        PasswordHasher hasher, TotpService totp, AuditRepository audit, SystemStateService state, ServerOptions options)
    {
        _sessions = sessions;
        _users = users;
        _staff = staff;
        _hasher = hasher;
        _totp = totp;
        _audit = audit;
        _state = state;
        _options = options;
        _clock = options.TimeProvider;
    }

    public Task<ServiceResult<AdminPrincipal>> AuthorizeOwnerAsync(HttpContext context, CancellationToken ct) =>
        AuthorizeAsync(context, null, ct, ownerOnly: true);

    /// <summary>Autoriza owner o staff. <paramref name="requiredPermission"/> null solo lo usa el owner.</summary>
    public async Task<ServiceResult<AdminPrincipal>> AuthorizeAsync(HttpContext context, string? requiredPermission,
        CancellationToken ct, bool ownerOnly = false)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header))
            return ServiceResult<AdminPrincipal>.Unauthorized("AUTH_REQUIRED", "Falta la cabecera Authorization: Bearer <token>.");
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return ServiceResult<AdminPrincipal>.Unauthorized("TOKEN_INVALID", "El token no es válido.");

        var token = header["Bearer ".Length..].Trim();
        var state = await _state.GetAsync(ct).ConfigureAwait(false);

        // 1) Sesión del owner (tabla sessions, usuarios con is_owner = 1).
        var ownerSession = await _sessions.FindAsync(token, renew: false, ct).ConfigureAwait(false);
        if (ownerSession is not null)
        {
            var user = await _users.GetByIdAsync(ownerSession.UserId, ct: ct).ConfigureAwait(false);
            if (user is null) return ServiceResult<AdminPrincipal>.Unauthorized("TOKEN_INVALID", "La sesión no es válida.");
            if (user.IsBlocked) return ServiceResult<AdminPrincipal>.Forbidden("USER_BLOCKED", "La cuenta está bloqueada.");
            if (!user.IsOwner)
                return ServiceResult<AdminPrincipal>.Forbidden("FORBIDDEN", "Esta operación requiere permisos de administración.");
            return ServiceResult<AdminPrincipal>.Success(new AdminPrincipal("owner", user.Id, user.UserName, true,
                AdminPermissions.All, SessionTokens.Hash(token)));
        }

        // 2) Sesión de staff (tabla staff_sessions).
        if (!SessionTokens.LooksValid(token))
            return ServiceResult<AdminPrincipal>.Unauthorized("TOKEN_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var tokenHash = SessionTokens.Hash(token);
        var staffSession = await _staff.GetStaffSessionAsync(tokenHash, ct).ConfigureAwait(false);
        if (staffSession is null || staffSession.Revoked || staffSession.ExpiresUtc <= _clock.GetUtcNow())
            return ServiceResult<AdminPrincipal>.Unauthorized("TOKEN_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var staff = await _staff.GetStaffByIdAsync(staffSession.StaffId, ct).ConfigureAwait(false);
        if (staff is null) return ServiceResult<AdminPrincipal>.Unauthorized("TOKEN_INVALID", "La sesión no es válida.");
        if (staff.IsBlocked || !staff.IsActive)
            return ServiceResult<AdminPrincipal>.Forbidden("STAFF_DISABLED", "La cuenta de administrador está desactivada.");
        if (state.Emergency.Active)
            return ServiceResult<AdminPrincipal>.Fail(StatusCodes.Status423Locked, "EMERGENCY_STOP",
                "Las operaciones administrativas secundarias están suspendidas por el kill switch.");

        if (ownerOnly)
            return ServiceResult<AdminPrincipal>.Forbidden("OWNER_ONLY", "Esta operación está reservada al propietario.");

        if (requiredPermission is not null && !staff.Permissions.Contains(requiredPermission, StringComparer.Ordinal))
        {
            await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffPermissionDenied, staff.UserName, requiredPermission,
                $"Permiso denegado: {requiredPermission}", TextRules.ClientIp(context), Category: AuditCategories.Security,
                Role: "staff", Result: "denied", RequestId: context.TraceIdentifier), ct).ConfigureAwait(false);
            return ServiceResult<AdminPrincipal>.Forbidden("PERMISSION_DENIED", "No tienes permiso para esta operación.");
        }

        return ServiceResult<AdminPrincipal>.Success(new AdminPrincipal("staff", staff.Id, staff.UserName, false,
            staff.Permissions, tokenHash));
    }

    public static StaffView ToView(StaffRecord staff) => new(
        staff.Id, staff.UserName, staff.IsActive, staff.IsBlocked, staff.Permissions,
        TimeText.FormatUtc(staff.CreatedUtc), staff.CreatedBy, TimeText.FormatUtc(staff.LastSeenUtc),
        staff.TotpEnabled, TimeText.FormatUtc(staff.LockoutUntil), staff.FailedAttempts);

    // --- Acceso del staff -----------------------------------------------------------------------

    public async Task<ServiceResult<StaffLoginResult>> StaffLoginAsync(string? userName, string? password, string? totpCode,
        string? ip, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return ServiceResult<StaffLoginResult>.BadRequest("INVALID_CREDENTIALS", "Escribe tu usuario y contraseña.");

        var state = await _state.GetAsync(ct).ConfigureAwait(false);
        if (state.Emergency.Active)
            return ServiceResult<StaffLoginResult>.Fail(StatusCodes.Status423Locked, "EMERGENCY_STOP",
                "El acceso de administradores secundarios está suspendido por el kill switch.");

        var normalized = TextRules.NormalizeUserName(userName);
        var staff = await _staff.GetStaffByNormalizedNameAsync(normalized, ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow();

        if (staff is null)
        {
            var dummy = _hasher.Dummy;
            _hasher.Verify(password, dummy.Hash, dummy.Salt, dummy.Iterations);
            await _audit.WriteAsync(AuditActions.StaffLoginFailed, normalized.Truncate(120), "staff", "Staff desconocido", ip, ct).ConfigureAwait(false);
            return ServiceResult<StaffLoginResult>.Unauthorized("INVALID_CREDENTIALS", "Usuario o contraseña incorrectos.");
        }

        if (staff.LockoutUntil is { } lockout && lockout > now)
        {
            var retry = lockout - now;
            return ServiceResult<StaffLoginResult>.Fail(StatusCodes.Status429TooManyRequests, "ACCOUNT_LOCKED",
                $"Demasiados intentos fallidos. Vuelve a intentarlo en {Math.Max(1, (int)Math.Ceiling(retry.TotalMinutes))} minuto(s).");
        }

        if (!_hasher.Verify(password, staff.PasswordHash, staff.PasswordSalt, staff.Iterations))
        {
            await _staff.RegisterStaffFailureAsync(staff.Id, state.Security.MaxFailedAttempts, TimeSpan.FromMinutes(state.Security.LockoutMinutes), ct)
                .ConfigureAwait(false);
            await _audit.WriteAsync(AuditActions.StaffLoginFailed, staff.UserName, "staff", "Contraseña incorrecta", ip, ct).ConfigureAwait(false);
            return ServiceResult<StaffLoginResult>.Unauthorized("INVALID_CREDENTIALS", "Usuario o contraseña incorrectos.");
        }

        if (staff.IsBlocked || !staff.IsActive)
            return ServiceResult<StaffLoginResult>.Forbidden("STAFF_DISABLED", "La cuenta de administrador está desactivada.");

        if (staff.TotpEnabled)
        {
            if (string.IsNullOrWhiteSpace(totpCode))
                return ServiceResult<StaffLoginResult>.Unauthorized("TOTP_REQUIRED", "Escribe el código de 6 dígitos de tu app de autenticación.");
            var valid = _totp.Verify(staff.TotpSecret, totpCode, now)
                        || await _staff.ConsumeRecoveryCodeAsync("staff", staff.Id, TotpService.HashRecoveryCode(totpCode), ct).ConfigureAwait(false);
            if (!valid)
                return ServiceResult<StaffLoginResult>.Unauthorized("INVALID_TOTP", "El código de verificación no es válido.");
        }

        await _staff.ClearStaffFailuresAsync(staff.Id, ct).ConfigureAwait(false);
        await _staff.TouchStaffSeenAsync(staff.Id, ct).ConfigureAwait(false);

        var days = state.Security.SessionDays is >= 1 and <= 90 ? state.Security.SessionDays : (int)_options.SessionLifetime.TotalDays;
        var token = SessionTokens.Create();
        var expires = now.AddDays(Math.Clamp(days, 1, 90));
        await _staff.InsertStaffSessionAsync(SessionTokens.Hash(token), staff.Id, expires, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffLoginSucceeded, staff.UserName, staff.Id,
            "Acceso al panel de administración", ip, Category: AuditCategories.Staff, Role: "staff"), ct).ConfigureAwait(false);

        return ServiceResult<StaffLoginResult>.Success(new StaffLoginResult(token, TimeText.FormatUtc(expires), ToView(staff)));
    }

    // --- Gestión de staff (solo owner) ----------------------------------------------------------

    public async Task<ServiceResult<StaffView>> CreateStaffAsync(string actor, string? userName, string? password,
        IReadOnlyList<string>? permissions, string? ip, CancellationToken ct)
    {
        var nameError = TextRules.ValidateUserName(userName);
        if (nameError is not null) return ServiceResult<StaffView>.BadRequest("INVALID_USERNAME", nameError);
        var passwordError = TextRules.ValidatePassword(password);
        if (passwordError is not null) return ServiceResult<StaffView>.BadRequest("INVALID_PASSWORD", passwordError);

        var cleaned = permissions?.Where(AdminPermissions.IsKnown).Distinct(StringComparer.Ordinal).OrderBy(value => value).ToArray() ?? [];
        if (cleaned.Length == 0)
            return ServiceResult<StaffView>.BadRequest("INVALID_PERMISSIONS", "Selecciona al menos un permiso para el administrador.");

        var normalized = TextRules.NormalizeUserName(userName!);
        if (await _staff.GetStaffByNormalizedNameAsync(normalized, ct).ConfigureAwait(false) is not null)
            return ServiceResult<StaffView>.Conflict("USERNAME_TAKEN", "Ya existe un administrador con ese usuario.");
        if (await _users.GetIdByNormalizedNameAsync(normalized, ct).ConfigureAwait(false) is not null)
            return ServiceResult<StaffView>.Conflict("USERNAME_TAKEN", "Ese usuario ya está en uso por una cuenta de licencia.");

        var hash = _hasher.Hash(password!);
        var now = _clock.GetUtcNow();
        var record = new StaffRecord
        {
            Id = Guid.NewGuid().ToString("D"),
            UserName = userName!.Trim(),
            UserNameNorm = normalized,
            PasswordHash = hash.Hash,
            PasswordSalt = hash.Salt,
            Iterations = hash.Iterations,
            Permissions = cleaned,
            IsActive = true,
            IsBlocked = false,
            CreatedUtc = now,
            CreatedBy = actor
        };
        await _staff.InsertStaffAsync(record, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffCreated, actor, record.Id,
            $"Administrador {record.UserName} creado con permisos: {string.Join(", ", cleaned)}", ip,
            Category: AuditCategories.Staff, Role: "owner", NewValue: string.Join(",", cleaned), RequestId: null), ct).ConfigureAwait(false);
        return ServiceResult<StaffView>.Success(ToView(record));
    }

    public async Task<ServiceResult<StaffView>> UpdateStaffAsync(string actor, string id, IReadOnlyList<string>? permissions,
        bool? isActive, string? ip, string? requestId, CancellationToken ct)
    {
        var staff = await _staff.GetStaffByIdAsync(id, ct).ConfigureAwait(false);
        if (staff is null) return ServiceResult<StaffView>.NotFound("STAFF_NOT_FOUND", "El administrador no existe.");

        var cleaned = permissions is null
            ? staff.Permissions
            : permissions.Where(AdminPermissions.IsKnown).Distinct(StringComparer.Ordinal).OrderBy(value => value).ToArray();
        if (permissions is not null && cleaned.Count == 0)
            return ServiceResult<StaffView>.BadRequest("INVALID_PERMISSIONS", "Selecciona al menos un permiso para el administrador.");

        var active = isActive ?? staff.IsActive;
        await _staff.UpdateStaffSecurityAsync(id, cleaned, active, ct).ConfigureAwait(false);
        if (!active)
            await _staff.RevokeStaffSessionsAsync(id, ct).ConfigureAwait(false);

        await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffUpdated, actor, id,
            $"Administrador {staff.UserName} actualizado", ip, Category: AuditCategories.Staff, Role: "owner",
            OldValue: string.Join(",", staff.Permissions) + (staff.IsActive ? "" : " (inactivo)"),
            NewValue: string.Join(",", cleaned) + (active ? "" : " (inactivo)"), RequestId: requestId), ct).ConfigureAwait(false);

        var updated = staff with { Permissions = cleaned, IsActive = active };
        return ServiceResult<StaffView>.Success(ToView(updated));
    }

    public async Task<ServiceResult<StaffView>> SetStaffBlockedAsync(string actor, string id, bool blocked, string? ip,
        string? requestId, CancellationToken ct)
    {
        var staff = await _staff.GetStaffByIdAsync(id, ct).ConfigureAwait(false);
        if (staff is null) return ServiceResult<StaffView>.NotFound("STAFF_NOT_FOUND", "El administrador no existe.");
        await _staff.SetStaffBlockedAsync(id, blocked, ct).ConfigureAwait(false);
        if (blocked) await _staff.RevokeStaffSessionsAsync(id, ct).ConfigureAwait(false);

        await _audit.WriteRichAsync(new AuditWrite(blocked ? AuditActions.StaffBlocked : AuditActions.StaffUnblocked, actor, id,
            $"Administrador {staff.UserName} " + (blocked ? "bloqueado" : "desbloqueado"), ip, Category: AuditCategories.Staff,
            Role: "owner", OldValue: staff.IsBlocked ? "blocked" : "active", NewValue: blocked ? "blocked" : "active",
            RequestId: requestId), ct).ConfigureAwait(false);
        return ServiceResult<StaffView>.Success(ToView(staff with { IsBlocked = blocked }));
    }

    public async Task<ServiceResult<bool>> DeleteStaffAsync(string actor, string id, string? ip, string? requestId, CancellationToken ct)
    {
        var staff = await _staff.GetStaffByIdAsync(id, ct).ConfigureAwait(false);
        if (staff is null) return ServiceResult<bool>.NotFound("STAFF_NOT_FOUND", "El administrador no existe.");
        await _staff.DeleteStaffAsync(id, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffDeleted, actor, id, $"Administrador {staff.UserName} eliminado",
            ip, Category: AuditCategories.Staff, Role: "owner", OldValue: staff.UserName, RequestId: requestId), ct).ConfigureAwait(false);
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<bool>> ResetStaffPasswordAsync(string actor, string id, string? newPassword, string? ip,
        string? requestId, CancellationToken ct)
    {
        var staff = await _staff.GetStaffByIdAsync(id, ct).ConfigureAwait(false);
        if (staff is null) return ServiceResult<bool>.NotFound("STAFF_NOT_FOUND", "El administrador no existe.");
        var error = TextRules.ValidatePassword(newPassword);
        if (error is not null) return ServiceResult<bool>.BadRequest("INVALID_PASSWORD", error);

        var hash = _hasher.Hash(newPassword!);
        await _staff.UpdateStaffPasswordAsync(id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
        await _staff.RevokeStaffSessionsAsync(id, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffPasswordReset, actor, id,
            $"Contraseña restablecida a {staff.UserName}", ip, Category: AuditCategories.Staff, Role: "owner", RequestId: requestId), ct).ConfigureAwait(false);
        return ServiceResult<bool>.Success(true);
    }

    public async Task<ServiceResult<bool>> RevokeStaffSessionsAsync(string actor, string id, string? ip, string? requestId, CancellationToken ct)
    {
        var staff = await _staff.GetStaffByIdAsync(id, ct).ConfigureAwait(false);
        if (staff is null) return ServiceResult<bool>.NotFound("STAFF_NOT_FOUND", "El administrador no existe.");
        await _staff.RevokeStaffSessionsAsync(id, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffSessionsRevoked, actor, id,
            $"Sesiones de {staff.UserName} revocadas", ip, Category: AuditCategories.Staff, Role: "owner", RequestId: requestId), ct).ConfigureAwait(false);
        return ServiceResult<bool>.Success(true);
    }

    // --- Cuenta propia: contraseña y 2FA --------------------------------------------------------

    public async Task<ServiceResult<bool>> ChangeOwnPasswordAsync(AdminPrincipal principal, string? currentPassword, string? newPassword,
        string? ip, CancellationToken ct)
    {
        var error = TextRules.ValidatePassword(newPassword);
        if (error is not null) return ServiceResult<bool>.BadRequest("INVALID_PASSWORD", error);
        if (string.IsNullOrEmpty(currentPassword))
            return ServiceResult<bool>.BadRequest("CURRENT_PASSWORD_REQUIRED", "Escribe tu contraseña actual.");
        if (string.Equals(currentPassword, newPassword, StringComparison.Ordinal))
            return ServiceResult<bool>.BadRequest("SAME_PASSWORD", "La contraseña nueva debe ser distinta de la actual.");

        if (principal.IsOwner)
        {
            var owner = await _users.GetByIdAsync(principal.Id, ct: ct).ConfigureAwait(false);
            if (owner is null) return ServiceResult<bool>.NotFound("ACCOUNT_NOT_FOUND", "La cuenta no existe.");
            if (!_hasher.Verify(currentPassword, owner.PasswordHash, owner.PasswordSalt, owner.Iterations))
                return ServiceResult<bool>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "La contraseña actual no es correcta.");

            var hash = _hasher.Hash(newPassword!);
            await _users.UpdatePasswordAsync(owner.Id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
            var devices = await _sessions.RevokeOtherSessionsAsync(principal.TokenHash, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite(AuditActions.OwnerPasswordChanged, owner.UserName, owner.Id,
                $"Contraseña del owner cambiada; {devices} sesión(es) adicionales cerradas", ip, Category: AuditCategories.Authentication,
                Role: "owner", RequestId: null), ct).ConfigureAwait(false);
            return ServiceResult<bool>.Success(true);
        }
        else
        {
            var staff = await _staff.GetStaffByIdAsync(principal.Id, ct).ConfigureAwait(false);
            if (staff is null) return ServiceResult<bool>.NotFound("ACCOUNT_NOT_FOUND", "La cuenta no existe.");
            if (!_hasher.Verify(currentPassword, staff.PasswordHash, staff.PasswordSalt, staff.Iterations))
                return ServiceResult<bool>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "La contraseña actual no es correcta.");

            var hash = _hasher.Hash(newPassword!);
            await _staff.UpdateStaffPasswordAsync(staff.Id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
            await _staff.RevokeStaffSessionsExceptAsync(staff.Id, principal.TokenHash, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite(AuditActions.StaffPasswordReset, staff.UserName, staff.Id,
                "Contraseña propia cambiada", ip, Category: AuditCategories.Staff, Role: "staff", RequestId: null), ct).ConfigureAwait(false);
            return ServiceResult<bool>.Success(true);
        }
    }

    public async Task<ServiceResult<TwoFactorSetup>> BeginTwoFactorAsync(AdminPrincipal principal, CancellationToken ct)
    {
        var secret = _totp.GenerateSecret();
        if (principal.IsOwner)
        {
            var owner = await _users.GetByIdAsync(principal.Id, ct: ct).ConfigureAwait(false);
            if (owner is null) return ServiceResult<TwoFactorSetup>.NotFound("ACCOUNT_NOT_FOUND", "La cuenta no existe.");
            if (owner.TotpEnabled)
                return ServiceResult<TwoFactorSetup>.Conflict("TOTP_ALREADY_ENABLED", "El 2FA ya está activado. Desactívalo antes de configurar otro.");
            await _users.UpdateTotpAsync(owner.Id, secret, enabled: false, ct).ConfigureAwait(false);
        }
        else
        {
            var staff = await _staff.GetStaffByIdAsync(principal.Id, ct).ConfigureAwait(false);
            if (staff is null) return ServiceResult<TwoFactorSetup>.NotFound("ACCOUNT_NOT_FOUND", "La cuenta no existe.");
            if (staff.TotpEnabled)
                return ServiceResult<TwoFactorSetup>.Conflict("TOTP_ALREADY_ENABLED", "El 2FA ya está activado. Desactívalo antes de configurar otro.");
            await _staff.UpdateStaffTotpAsync(staff.Id, secret, enabled: false, ct).ConfigureAwait(false);
        }

        var uri = _totp.BuildOtpAuthUri("Cloud Modz Owner", principal.UserName, secret);
        return ServiceResult<TwoFactorSetup>.Success(new TwoFactorSetup(secret, uri));
    }

    public async Task<ServiceResult<TwoFactorActivation>> ConfirmTwoFactorAsync(AdminPrincipal principal, string? code, string? ip, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        string? secret;
        if (principal.IsOwner)
        {
            var owner = await _users.GetByIdAsync(principal.Id, ct: ct).ConfigureAwait(false);
            if (owner is null || owner.TotpEnabled) return ServiceResult<TwoFactorActivation>.Conflict("TOTP_STATE", "El 2FA no está pendiente de activación.");
            secret = owner.TotpSecret;
        }
        else
        {
            var staff = await _staff.GetStaffByIdAsync(principal.Id, ct).ConfigureAwait(false);
            if (staff is null || staff.TotpEnabled) return ServiceResult<TwoFactorActivation>.Conflict("TOTP_STATE", "El 2FA no está pendiente de activación.");
            secret = staff.TotpSecret;
        }

        if (string.IsNullOrWhiteSpace(secret) || !_totp.Verify(secret, code, now))
            return ServiceResult<TwoFactorActivation>.BadRequest("INVALID_TOTP", "El código de 6 dígitos no es válido.");

        var codes = _totp.GenerateRecoveryCodes();
        var subjectType = principal.IsOwner ? "owner" : "staff";
        if (principal.IsOwner) await _users.UpdateTotpAsync(principal.Id, secret, enabled: true, ct).ConfigureAwait(false);
        else await _staff.UpdateStaffTotpAsync(principal.Id, secret, enabled: true, ct).ConfigureAwait(false);
        await _staff.ReplaceRecoveryCodesAsync(subjectType, principal.Id, codes.Select(item => item.Hash).ToArray(), ct).ConfigureAwait(false);

        await _audit.WriteRichAsync(new AuditWrite(AuditActions.TwoFactorEnabled, principal.UserName, principal.Id,
            "2FA activado con TOTP", ip, Category: AuditCategories.Security, Role: principal.SubjectType, RequestId: null), ct).ConfigureAwait(false);
        return ServiceResult<TwoFactorActivation>.Success(new TwoFactorActivation(codes.Select(item => item.Plain).ToArray()));
    }

    public async Task<ServiceResult<bool>> DisableTwoFactorAsync(AdminPrincipal principal, string? password, string? code,
        string? ip, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        if (principal.IsOwner)
        {
            var owner = await _users.GetByIdAsync(principal.Id, ct: ct).ConfigureAwait(false);
            if (owner is null) return ServiceResult<bool>.NotFound("ACCOUNT_NOT_FOUND", "La cuenta no existe.");
            if (!owner.TotpEnabled) return ServiceResult<bool>.Conflict("TOTP_NOT_ENABLED", "El 2FA no está activado.");
            if (string.IsNullOrEmpty(password) || !_hasher.Verify(password, owner.PasswordHash, owner.PasswordSalt, owner.Iterations))
                return ServiceResult<bool>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "La contraseña no es correcta.");
            var valid = _totp.Verify(owner.TotpSecret, code, now)
                        || await _staff.ConsumeRecoveryCodeAsync("owner", owner.Id, TotpService.HashRecoveryCode(code ?? string.Empty), ct).ConfigureAwait(false);
            if (!valid) return ServiceResult<bool>.BadRequest("INVALID_TOTP", "El código de verificación no es válido.");
            await _users.UpdateTotpAsync(owner.Id, null, enabled: false, ct).ConfigureAwait(false);
        }
        else
        {
            var staff = await _staff.GetStaffByIdAsync(principal.Id, ct).ConfigureAwait(false);
            if (staff is null) return ServiceResult<bool>.NotFound("ACCOUNT_NOT_FOUND", "La cuenta no existe.");
            if (!staff.TotpEnabled) return ServiceResult<bool>.Conflict("TOTP_NOT_ENABLED", "El 2FA no está activado.");
            if (string.IsNullOrEmpty(password) || !_hasher.Verify(password, staff.PasswordHash, staff.PasswordSalt, staff.Iterations))
                return ServiceResult<bool>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "La contraseña no es correcta.");
            var valid = _totp.Verify(staff.TotpSecret, code, now)
                        || await _staff.ConsumeRecoveryCodeAsync("staff", staff.Id, TotpService.HashRecoveryCode(code ?? string.Empty), ct).ConfigureAwait(false);
            if (!valid) return ServiceResult<bool>.BadRequest("INVALID_TOTP", "El código de verificación no es válido.");
            await _staff.UpdateStaffTotpAsync(staff.Id, null, enabled: false, ct).ConfigureAwait(false);
        }

        await _staff.ReplaceRecoveryCodesAsync(principal.IsOwner ? "owner" : "staff", principal.Id, [], ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.TwoFactorDisabled, principal.UserName, principal.Id,
            "2FA desactivado", ip, Category: AuditCategories.Security, Role: principal.SubjectType), ct).ConfigureAwait(false);
        return ServiceResult<bool>.Success(true);
    }

    // --- Sesiones de la cuenta propia -----------------------------------------------------------

    public async Task<IReadOnlyList<object>> ListOwnSessionsAsync(AdminPrincipal principal, CancellationToken ct)
    {
        var now = _clock.GetUtcNow();
        var rows = new List<object>();
        if (principal.IsOwner)
        {
            var sessions = await _sessions.ListForUserAsync(principal.Id, ct).ConfigureAwait(false);
            foreach (var session in sessions)
            {
                rows.Add(new
                {
                    id = session.TokenHash[..12],
                    deviceId = session.DeviceId,
                    issuedUtc = TimeText.FormatUtc(session.IssuedUtc),
                    expiresUtc = TimeText.FormatUtc(session.ExpiresUtc),
                    lastSeenUtc = TimeText.FormatUtc(session.LastSeenUtc),
                    revoked = session.Revoked,
                    active = !session.Revoked && session.ExpiresUtc > now,
                    current = session.TokenHash == principal.TokenHash
                });
            }
        }
        else
        {
            var sessions = await _staff.ListStaffSessionsAsync(principal.Id, ct).ConfigureAwait(false);
            foreach (var session in sessions)
            {
                rows.Add(new
                {
                    id = session.TokenHash[..12],
                    deviceId = "admin-panel",
                    issuedUtc = TimeText.FormatUtc(session.IssuedUtc),
                    expiresUtc = TimeText.FormatUtc(session.ExpiresUtc),
                    lastSeenUtc = TimeText.FormatUtc(session.LastSeenUtc),
                    revoked = session.Revoked,
                    active = !session.Revoked && session.ExpiresUtc > now,
                    current = session.TokenHash == principal.TokenHash
                });
            }
        }

        return rows;
    }

    public async Task<int> RevokeOtherOwnSessionsAsync(AdminPrincipal principal, string? ip, CancellationToken ct)
    {
        var count = principal.IsOwner
            ? await _sessions.RevokeOtherSessionsAsync(principal.TokenHash, ct).ConfigureAwait(false)
            : await _staff.RevokeStaffSessionsExceptAsync(principal.Id, principal.TokenHash, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(
            principal.IsOwner ? AuditActions.OwnerSessionsRevoked : AuditActions.StaffSessionsRevoked,
            principal.UserName, principal.Id, $"{count} sesión(es) adicionales revocadas", ip,
            Category: AuditCategories.Security, Role: principal.SubjectType), ct).ConfigureAwait(false);
        return count;
    }
}
