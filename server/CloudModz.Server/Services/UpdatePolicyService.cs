using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

public sealed record LoginOutcome(bool Ok, string Code, string Detail, UserRecord? User, TimeSpan? RetryAfter);

/// <summary>
/// Registro, inicio de sesión, bloqueo progresivo y validación de sesión. Los mensajes de error de
/// credenciales son siempre genéricos: nunca se revela si un usuario existe.
/// </summary>
public sealed class UserService
{
    public const string GenericCredentialsError = "Usuario o contraseña incorrectos.";

    private readonly SqliteConnectionFactory _db;
    private readonly UserRepository _users;
    private readonly LicenseService _licenses;
    private readonly PasswordHasher _hasher;
    private readonly AuditRepository _audit;
    private readonly LoginThrottle _throttle;
    private readonly ServerOptions _options;
    private readonly TimeProvider _clock;

    public UserService(
        SqliteConnectionFactory db,
        UserRepository users,
        LicenseService licenses,
        PasswordHasher hasher,
        AuditRepository audit,
        LoginThrottle throttle,
        ServerOptions options)
    {
        _db = db;
        _users = users;
        _licenses = licenses;
        _hasher = hasher;
        _audit = audit;
        _throttle = throttle;
        _options = options;
        _clock = options.TimeProvider;
    }

    /// <summary>Crea la cuenta y liga la key en una transacción única.</summary>
    public async Task<ServiceResult<(UserRecord User, LicenseRecord License, BindingRecord Binding)>> RegisterAsync(
        string? userName, string? password, string canonicalKey, string deviceId, string? deviceLabel, string? ip, CancellationToken ct)
    {
        var nameError = TextRules.ValidateUserName(userName);
        if (nameError is not null) return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.BadRequest("INVALID_USERNAME", nameError);

        var passwordError = TextRules.ValidatePassword(password);
        if (passwordError is not null) return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.BadRequest("INVALID_PASSWORD", passwordError);

        if (string.IsNullOrWhiteSpace(deviceId))
            return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.BadRequest("INVALID_DEVICE", "deviceId es obligatorio.");

        var normalized = TextRules.NormalizeUserName(userName!);
        if (await _users.GetIdByNormalizedNameAsync(normalized, ct).ConfigureAwait(false) is not null)
            return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.Conflict("USERNAME_TAKEN", "Ese usuario ya existe.");

        var prepared = await _licenses.PrepareRegistrationAsync(canonicalKey, deviceId.Trim(), ct).ConfigureAwait(false);
        if (!prepared.Ok)
            return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.Fail(prepared.Status, prepared.Code, prepared.Detail);

        var hash = _hasher.Hash(password!);
        var now = _clock.GetUtcNow();
        var user = new UserRecord
        {
            Id = Guid.NewGuid().ToString("D"),
            UserName = userName!.Trim(),
            UserNameNorm = normalized,
            PasswordHash = hash.Hash,
            PasswordSalt = hash.Salt,
            Iterations = hash.Iterations,
            CreatedUtc = now,
            LastSeenUtc = now,
            IsOwner = false,
            IsBlocked = false
        };

        try
        {
            return await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                await _users.InsertAsync(conn, transaction, user, token).ConfigureAwait(false);
                var binding = await _licenses.BindRegisteredAsync(conn, transaction, prepared.Value.License.Id, user.Id,
                    deviceId.Trim(), deviceLabel, token).ConfigureAwait(false);
                if (!binding.Ok)
                {
                    // Sin Commit la transacción se deshace: la cuenta no queda creada si la key se agotó.
                    return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.Fail(binding.Status, binding.Code, binding.Detail);
                }

                await _audit.WriteAsync(conn, transaction, "USER_REGISTERED", user.Id, user.UserName,
                    $"Alta con equipo {deviceId}", ip, token).ConfigureAwait(false);
                return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.Success((user, binding.License!, binding.Binding!));
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.IsUniqueViolation("username"))
        {
            return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.Conflict("USERNAME_TAKEN", "Ese usuario ya existe.");
        }
        catch (Exception ex) when (ex.IsUniqueViolation("license_bindings"))
        {
            return ServiceResult<(UserRecord, LicenseRecord, BindingRecord)>.Conflict("KEY_IN_USE",
                "La key se ha vinculado a otra cuenta mientras se procesaba el registro.");
        }
    }

    /// <summary>
    /// Inicia sesión con bloqueo progresivo: 5 fallos → 15 minutos de espera. Los errores son genéricos.
    /// </summary>
    public async Task<LoginOutcome> LoginAsync(string? userName, string? password, string? ip, string? deviceId, string? clientVersion, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return new LoginOutcome(false, "INVALID_CREDENTIALS", "Escribe tu usuario y contraseña.", null, null);

        var normalized = TextRules.NormalizeUserName(userName);
        var user = await _users.GetByNormalizedNameAsync(normalized, ct).ConfigureAwait(false);
        var now = _clock.GetUtcNow();

        if (user is null)
        {
            // Mismo coste que una verificación real para no filtrar qué usuarios existen.
            var dummy = _hasher.Dummy;
            _hasher.Verify(password, dummy.Hash, dummy.Salt, dummy.Iterations);
            await _audit.WriteAsync(AuditActions.LoginFailed, normalized.Truncate(120), null, "Usuario desconocido", ip, ct).ConfigureAwait(false);
            return new LoginOutcome(false, "INVALID_CREDENTIALS", GenericCredentialsError, null, null);
        }

        if (_throttle.IsLocked(user, now))
        {
            var retry = user.LockoutUntil!.Value - now;
            return new LoginOutcome(false, "ACCOUNT_LOCKED",
                $"Demasiados intentos fallidos. Vuelve a intentarlo en {Math.Max(1, (int)Math.Ceiling(retry.TotalMinutes))} minuto(s).",
                null, retry);
        }

        if (!_hasher.Verify(password!, user.PasswordHash, user.PasswordSalt, user.Iterations))
        {
            await _throttle.RegisterFailureAsync(user.Id, ct).ConfigureAwait(false);
            await _audit.WriteAsync(AuditActions.LoginFailed, user.Id, user.UserName, "Contraseña incorrecta", ip, ct).ConfigureAwait(false);
            var refreshed = await _users.GetByIdAsync(user.Id, ct: ct).ConfigureAwait(false);
            if (refreshed?.LockoutUntil is { } until && until > now)
            {
                return new LoginOutcome(false, "ACCOUNT_LOCKED",
                    $"Demasiados intentos fallidos. Vuelve a intentarlo en {Math.Max(1, (int)Math.Ceiling((until - now).TotalMinutes))} minuto(s).",
                    null, until - now);
            }

            return new LoginOutcome(false, "INVALID_CREDENTIALS", GenericCredentialsError, null, null);
        }

        if (user.IsBlocked)
            return new LoginOutcome(false, "USER_BLOCKED", "La cuenta está bloqueada por el administrador.", null, null);
        if (user.IsSuspended)
            return new LoginOutcome(false, "USER_SUSPENDED", "La cuenta está suspendida temporalmente por el administrador.", null, null);

        await _throttle.ClearAsync(user.Id, ct).ConfigureAwait(false);
        await _users.TouchSeenAsync(user.Id, ct).ConfigureAwait(false);
        await _audit.WriteAsync(AuditActions.LoginSucceeded, user.Id, user.UserName, null, ip, ct).ConfigureAwait(false);

        if (!string.IsNullOrWhiteSpace(deviceId))
        {
            await _db.ExecuteAsync(async (conn, token) =>
            {
                await using var command = conn.Command(
                    "INSERT INTO devices (device_id, first_seen_utc, last_seen_utc, app_version, last_ip, user_id) " +
                    "VALUES ($id, $now, $now, $app, $ip, $user) ON CONFLICT(device_id) DO UPDATE SET " +
                    "last_seen_utc = excluded.last_seen_utc, app_version = COALESCE(excluded.app_version, devices.app_version), " +
                    "last_ip = COALESCE(excluded.last_ip, devices.last_ip), user_id = COALESCE(excluded.user_id, devices.user_id);")
                    .Add("$id", deviceId.Trim()).Add("$now", ServerClock.Now(_clock)).Add("$app", clientVersion?.Truncate(32))
                    .Add("$ip", ip?.Truncate(64)).Add("$user", user.Id);
                await command.RunAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);
        }

        return new LoginOutcome(true, string.Empty, string.Empty, user, null);
    }

    public Task<UserRecord?> GetUserByIdAsync(string userId, CancellationToken ct) => _users.GetByIdAsync(userId, ct: ct);

    /// <summary>
    /// En el alta con un usuario que ya existe: solo devuelve la cuenta si es el owner activo y la
    /// contraseña coincide. Permite reclamar una key desde la pantalla de registro sin crear duplicados.
    /// </summary>
    public async Task<UserRecord?> VerifyOwnerForRegistrationAsync(string? userName, string? password, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password)) return null;
        var user = await _users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(userName), ct).ConfigureAwait(false);
        if (user is null || !user.IsOwner || user.IsBlocked || user.IsSuspended) return null;
        return _hasher.Verify(password, user.PasswordHash, user.PasswordSalt, user.Iterations) ? user : null;
    }

    /// <summary>
    /// Acceso de prueba para los tests de integración: comprueba que la cuenta es el owner activo sin
    /// consumir intentos. El endpoint solo lo usa en Development y con la prueba configurada.
    /// </summary>
    public async Task<LoginOutcome> VerifyOwnerProofAsync(string userName, string? ip, CancellationToken ct)
    {
        var user = await _users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(userName), ct).ConfigureAwait(false);
        if (user is null || !user.IsOwner)
            return new LoginOutcome(false, "INVALID_CREDENTIALS", GenericCredentialsError, null, null);
        if (user.IsBlocked)
            return new LoginOutcome(false, "USER_BLOCKED", "La cuenta está bloqueada por el administrador.", null, null);
        if (user.IsSuspended)
            return new LoginOutcome(false, "USER_SUSPENDED", "La cuenta está suspendida temporalmente por el administrador.", null, null);

        await _users.TouchSeenAsync(user.Id, ct).ConfigureAwait(false);
        return new LoginOutcome(true, string.Empty, string.Empty, user, null);
    }

    /// <summary>Comprueba credenciales y bloqueo para <c>/auth/activate</c>; no crea sesión.</summary>
    public async Task<LoginOutcome> VerifyCredentialsAsync(string? userName, string? password, string? ip, CancellationToken ct) =>
        await LoginAsync(userName, password, ip, null, null, ct).ConfigureAwait(false);

    /// <summary>Libera el equipo del usuario con <c>/auth/release-device</c>.</summary>
    public async Task<ServiceResult<LicenseView>> ReleaseDeviceAsync(UserRecord user, string? deviceId, string? ip, CancellationToken ct)
    {
        var device = string.IsNullOrWhiteSpace(deviceId) ? string.Empty : deviceId.Trim();
        var pair = await _licenses.FindUserLicenseAsync(user.Id, ct).ConfigureAwait(false);
        if (pair is null)
            return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "El usuario no tiene ninguna licencia vinculada.");

        if (pair.Value.Binding.DeviceId != device)
            return ServiceResult<LicenseView>.Conflict("DEVICE_MISMATCH", "El dispositivo no coincide con el de la sesión.");

        return await _licenses.UnbindAsync(pair.Value.License.Id, device, user.Id, ip, ct).ConfigureAwait(false);
    }
}

public sealed record PolicyView(
    string? MinVersion,
    IReadOnlyList<string> BlockedVersions,
    bool UpdatesEnabled,
    bool Mandatory,
    string? Notice,
    string? UpdatedUtc,
    string? UpdatedBy);

public sealed record VersionPolicyView(
    string? MinVersion,
    IReadOnlyList<string> BlockedVersions,
    bool UpdateRequired,
    bool UpdatesEnabled,
    bool Mandatory,
    string Notice,
    string? CurrentVersion,
    string? LatestKnownVersion,
    int Severity);

/// <summary>Política de versiones: mínima, bloqueadas y avisos para el cliente.</summary>
public sealed class UpdatePolicyService
{
    private readonly UpdateRepository _updates;
    private readonly AuditRepository _audit;
    private readonly ServerOptions _options;

    public UpdatePolicyService(UpdateRepository updates, AuditRepository audit, ServerOptions options)
    {
        _updates = updates;
        _audit = audit;
        _options = options;
    }

    public async Task<PolicyView> GetAsync(CancellationToken ct)
    {
        var policy = await _updates.GetPolicyAsync(ct).ConfigureAwait(false);
        return ToView(policy);
    }

    public static PolicyView ToView(UpdatePolicy policy) => new(
        policy.MinVersion,
        policy.BlockedVersions,
        policy.UpdatesEnabled,
        policy.Mandatory,
        policy.Notice,
        TimeText.FormatUtc(policy.UpdatedUtc),
        policy.UpdatedBy);

    public async Task<ServiceResult<PolicyView>> UpdateAsync(
        string? minVersion, IReadOnlyList<string>? blockedVersions, bool updatesEnabled, bool mandatory, string? notice,
        string actor, string? ip, CancellationToken ct)
    {
        string? min = null;
        if (!string.IsNullOrWhiteSpace(minVersion))
        {
            if (!SemVer.TryParse(minVersion, out var parsed))
                return ServiceResult<PolicyView>.BadRequest("INVALID_VERSION", $"minVersion no es SemVer válido: '{minVersion}'.");
            min = parsed.ToString();
        }

        var blocked = new List<string>();
        foreach (var value in blockedVersions ?? [])
        {
            if (string.IsNullOrWhiteSpace(value)) continue;
            if (!SemVer.TryParse(value, out var parsed))
                return ServiceResult<PolicyView>.BadRequest("INVALID_VERSION", $"Versión bloqueada no válida: '{value}'.");
            blocked.Add(parsed.ToString());
        }

        if (notice is { Length: > 1000 })
            return ServiceResult<PolicyView>.BadRequest("INVALID_NOTICE", "El aviso no puede superar 1000 caracteres.");

        var policy = new UpdatePolicy
        {
            MinVersion = min,
            BlockedVersions = blocked.Distinct(StringComparer.OrdinalIgnoreCase).ToArray(),
            UpdatesEnabled = updatesEnabled,
            Mandatory = mandatory,
            Notice = string.IsNullOrWhiteSpace(notice) ? null : notice.Trim(),
            UpdatedUtc = _options.TimeProvider.GetUtcNow(),
            UpdatedBy = actor
        };

        await _updates.SavePolicyAsync(policy, actor, ct).ConfigureAwait(false);
        await _updates.SetVersionFlagsAsync(policy.BlockedVersions, policy.MinVersion, ct).ConfigureAwait(false);
        await _audit.WriteAsync(AuditActions.UpdatePolicyChanged, actor, "update_policy",
            $"min={policy.MinVersion ?? "-"}; bloqueadas={string.Join(',', policy.BlockedVersions)}; activas={updatesEnabled}; obligatoria={mandatory}",
            ip, ct).ConfigureAwait(false);

        return ServiceResult<PolicyView>.Success(ToView(policy));
    }

    /// <summary>
    /// Evalúa una versión de cliente. <c>UpdateRequired</c> es cierto si la versión es bloqueada o inferior a
    /// la mínima. Si las actualizaciones están desactivadas solo se bloquean las versiones explícitamente
    /// bloqueadas (y se marca obligatoria la vuelta a una versión válida).
    /// </summary>
    public VersionPolicyView Evaluate(UpdatePolicy policy, string? appVersion)
    {
        var version = string.IsNullOrWhiteSpace(appVersion) ? null : appVersion.Trim();
        var isBlocked = version is not null && policy.BlockedVersions.Any(item => item.Equals(version, StringComparison.OrdinalIgnoreCase));
        var belowMinimum = !policy.UpdatesEnabled
            ? false
            : policy.MinVersion is not null && SemVer.CompareStrings(version, policy.MinVersion) < 0;
        var required = isBlocked || belowMinimum;

        var notice = policy.Notice ?? string.Empty;
        if (required)
        {
            notice = isBlocked
                ? $"La versión {version} está bloqueada por el equipo de Cloud Modz. Actualiza a la última versión para continuar."
                : $"Tu versión {version ?? "desconocida"} ya no es compatible. La versión mínima es {policy.MinVersion}.";
        }

        var severity = isBlocked ? 2 : belowMinimum ? 1 : 0;

        return new VersionPolicyView(
            policy.MinVersion,
            policy.BlockedVersions,
            required,
            policy.UpdatesEnabled,
            policy.Mandatory || belowMinimum,
            notice,
            version,
            null,
            severity);
    }

    public Task<UpdatePolicy> LoadPolicyAsync(CancellationToken ct) => _updates.GetPolicyAsync(ct);
}
