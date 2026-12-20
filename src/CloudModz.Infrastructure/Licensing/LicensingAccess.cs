using CloudModz.Licensing;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>Cómo se ha completado una validación de licencia.</summary>
public enum ValidationOutcome
{
    Valid,
    Invalid,
    Expired,
    Revoked,
    Unreachable,
    NotConfigured,
    AccountBlocked,
    Maintenance,
    EmergencyStop
}

public sealed record ValidationResult(
    ValidationOutcome Outcome,
    string Message,
    PolicySnapshot? Policy = null,
    AccountRecord? Account = null,
    string? Code = null,
    IReadOnlyList<ServerNotification>? Notifications = null)
{
    public bool Succeeded => Outcome == ValidationOutcome.Valid;

    public bool IsOffline => Outcome == ValidationOutcome.Unreachable;
}

/// <summary>
/// Acceso a licencias con el servidor delante y CMZ1 detrás. Orden exacto:
/// <list type="number">
/// <item>Si hay servidor configurado: registro o entrada contra la API y validación inmediata.</item>
/// <item>Si el servidor no responde: modo sin conexión solo con cuentas CMZ1 antiguas dentro de la
/// ventana graciosa, con aviso claro.</item>
/// <item>Sin servidor configurado: comportamiento local de siempre.</item>
/// </list>
/// El token de sesión nunca se escribe en disco y la política de versiones que llega se guarda en
/// <see cref="IPolicyStore"/>.
/// </summary>
public sealed class LicensingClient
{
    private readonly AuthenticationService _local;
    private readonly ILicenseApiClient? _api;
    private readonly LicenseServerOptions _options;
    private readonly IPolicyStore _policy;
    private readonly ISessionTokenStore _tokens;
    private readonly TimeProvider _clock;
    private string? _sessionUserName;

    public LicensingClient(
        AuthenticationService local,
        ILicenseApiClient? api,
        LicenseServerOptions options,
        IPolicyStore policy,
        ISessionTokenStore tokens,
        string machineId,
        TimeProvider? clock = null)
    {
        ArgumentNullException.ThrowIfNull(local);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(policy);
        ArgumentNullException.ThrowIfNull(tokens);

        _local = local;
        _api = api;
        _options = options;
        _policy = policy;
        _tokens = tokens;
        MachineId = machineId;
        _clock = clock ?? TimeProvider.System;
    }

    public LicenseServerOptions Options => _options;

    public bool IsServerConfigured => _api is { IsConfigured: true } && _options.IsConfigured;

    public string? SessionToken => _tokens.Token;

    public string MachineId { get; }

    public TimeSpan GracePeriod => _options.GracePeriod;

    /// <summary>Cuenta con la sesión en curso; null si no hay sesión autenticada.</summary>
    public AccountRecord? SessionAccount => _sessionUserName is null ? null : FindEntry(_sessionUserName);

    public async Task<AuthResult> RegisterAsync(string userName, string password, string confirmPassword, string key, CancellationToken cancellationToken)
    {
        var cleaned = (userName ?? string.Empty).Trim();
        if (AuthenticationService.ValidateUserName(cleaned) is { } userError)
            return AuthResult.Fail(AuthOutcome.InvalidInput, userError);

        if (AuthenticationService.ValidatePassword(password) is { } passwordError)
            return AuthResult.Fail(AuthOutcome.InvalidInput, passwordError);

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            return AuthResult.Fail(AuthOutcome.InvalidInput, "Las dos contraseñas no coinciden.");

        var normalizedKey = NormalizeKey(key);
        var isCku = CkuKey.TryParse(normalizedKey, out var cku, out var ckuError);
        if (!isCku && !LicenseKeyCodec.TryValidate(normalizedKey, LicenseKeyValidator.ProductionPublicKeyBytes, _clock.GetUtcNow(),
                out _, out var cmzError))
        {
            return AuthResult.Fail(AuthOutcome.KeyInvalid, CkuKey.IsCkuKey(normalizedKey) ? CkuKey.DescribeError(ckuError) : cmzError);
        }

        if (isCku) normalizedKey = cku.Canonical;

        if (IsServerConfigured)
        {
            var remote = await _api!.RegisterAsync(cleaned, password, normalizedKey, MachineId, cancellationToken).ConfigureAwait(false);
            if (remote.Success && remote.Session is not null)
            {
                var activated = await _api.ActivateAsync(remote.Session.Token, normalizedKey, MachineId, cancellationToken).ConfigureAwait(false);
                if (!activated.Success)
                {
                    // Una key revocada, caducada o ajena no abre sesión aunque el alta haya existido.
                    return AuthResult.Fail(LicensingOutcomeMapper.FromActivation(activated.Failure), activated.Message);
                }

                var license = activated.License;
                var account = SaveServerAccount(cleaned, password, normalizedKey, isCku ? cku : null,
                    license?.Plan ?? ServerLicensePlan.Unknown, license?.ActivatedUtc, license?.ExpiresUtc, remote.Session.User.Id);

                if (account is null) return AuthResult.Fail(AuthOutcome.StorageError, "El servidor creó la cuenta, pero no se pudo guardar en este equipo.");

                _tokens.Set(remote.Session.Token);
                _sessionUserName = account.UserName;
                return AuthResult.Ok(ToSession(account)) with
                {
                    Access = AccessContext.Server("Cuenta creada en el servidor."),
                    SessionToken = remote.Session.Token
                };
            }

            if (!IsUnreachable(remote.ErrorCode))
            {
                var outcome = LicensingOutcomeMapper.ResolveOutcome(remote.ErrorCode, credentials: false, hasSession: false);
                return AuthResult.Fail(outcome, remote.Message);
            }

            if (isCku)
            {
                return AuthResult.Fail(AuthOutcome.ServerUnavailable,
                    "El servidor de licencias no responde. Las keys CKU se activan en línea; inténtalo de nuevo en unos minutos.");
            }
        }

        var offline = _local.Register(cleaned, password, confirmPassword, normalizedKey);
        if (!offline.Success) return offline;

        _sessionUserName = offline.Session?.UserName;
        return offline with
        {
            Access = AccessContext.Offline(IsServerConfigured
                ? "Cuenta local con key CMZ1. El servidor no respondió: se migrará cuando vuelva la conexión."
                : "Cuenta local con key CMZ1."),
            NextAction = IsServerConfigured ? "migrate" : null
        };
    }

    public async Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return AuthResult.Fail(AuthOutcome.InvalidInput, "Escribe tu usuario y contraseña.");

        var entry = FindEntry(userName);

        if (IsServerConfigured)
        {
            var remote = await _api!.LoginAsync(userName.Trim(), password, MachineId, cancellationToken).ConfigureAwait(false);
            if (remote.Success && remote.Session is not null)
            {
                var validated = await _api.ValidateAsync(remote.Session.Token, MachineId, cancellationToken).ConfigureAwait(false);
                ApplyPolicy(validated.Policy);

                if (!validated.Valid)
                {
                    var outcome = LicensingOutcomeMapper.FromValidation(MapValidationFailure(validated.Code, validated.Valid).Outcome);
                    return AuthResult.Fail(outcome, validated.Reason ?? "El servidor ha rechazado esta licencia.");
                }

                var account = entry is null
                    ? SaveServerAccount(userName.Trim(), password, string.Empty, null, ServerLicensePlan.Unknown, null, null, remote.Session.User.Id)
                    : SaveServerLicense(entry, ServerLicensePlan.Unknown, null, null, remote.Session.User.Id);

                if (account is null) return AuthResult.Fail(AuthOutcome.StorageError, "No se pudo guardar la cuenta en este equipo.");

                _tokens.Set(remote.Session.Token);
                _sessionUserName = account.UserName;
                return AuthResult.Ok(ToSession(account)) with
                {
                    Access = AccessContext.Server(),
                    SessionToken = remote.Session.Token
                };
            }

            if (!IsUnreachable(remote.ErrorCode))
            {
                var outcome = LicensingOutcomeMapper.ResolveOutcome(remote.ErrorCode, credentials: true, hasSession: false);
                return AuthResult.Fail(outcome, remote.Message);
            }

            return OfflineLogin(userName, password, entry, remote.Message);
        }

        var local = _local.Login(userName, password);
        if (local.Success) _sessionUserName = local.Session?.UserName;
        return local with { Access = AccessContext.Offline() };
    }

    /// <summary>
    /// Revalida con el servidor. Si no responde, una cuenta CMZ1 dentro de la ventana sigue válida en
    /// modo sin conexión y se informa de la fecha límite.
    /// </summary>
    public async Task<ValidationResult> ValidateAsync(CancellationToken cancellationToken)
    {
        if (!IsServerConfigured) return new ValidationResult(ValidationOutcome.NotConfigured, "Sin servidor configurado.");

        var token = _tokens.Token;
        if (string.IsNullOrWhiteSpace(token)) return new ValidationResult(ValidationOutcome.Invalid, "No hay sesión del servidor.");

        var result = await _api!.ValidateAsync(token, MachineId, cancellationToken).ConfigureAwait(false);
        ApplyPolicy(result.Policy);

        var account = SessionAccount;
        if (result.Valid)
        {
            var updated = account is null ? null : SaveServerLicense(account, ServerLicensePlan.Unknown, null, null, null);
            return new ValidationResult(ValidationOutcome.Valid, "Licencia validada con el servidor.", result.Policy, updated,
                null, result.Notifications);
        }

        if (IsUnreachable(result.Code)) return OfflineValidation(account, result.Reason);

        var (outcome, message) = MapValidationFailure(result.Code, valid: false);
        var effectiveMessage = string.IsNullOrWhiteSpace(result.Reason) ? message : result.Reason!;
        return new ValidationResult(outcome, effectiveMessage, result.Policy, account, result.Code, result.Notifications);
    }

    /// <summary>
    /// Migra una cuenta CMZ1 al servidor pidiendo de nuevo la key (nunca se guarda en claro). Si el
    /// usuario ya existe en el servidor con esa contraseña, se completa el registro con la key.
    /// </summary>
    public async Task<AuthResult> MigrateAsync(string userName, string password, string key, CancellationToken cancellationToken)
    {
        if (!IsServerConfigured)
            return AuthResult.Fail(AuthOutcome.ServerUnavailable, "No hay servidor configurado; la cuenta sigue en modo local.");

        var normalizedKey = NormalizeKey(key);
        var isCku = CkuKey.TryParse(normalizedKey, out var cku, out var ckuError);
        if (!isCku && !LicenseKeyCodec.TryValidate(normalizedKey, LicenseKeyValidator.ProductionPublicKeyBytes, _clock.GetUtcNow(),
                out _, out var cmzError))
        {
            return AuthResult.Fail(AuthOutcome.KeyInvalid, CkuKey.IsCkuKey(normalizedKey) ? CkuKey.DescribeError(ckuError) : cmzError);
        }

        if (isCku) normalizedKey = cku.Canonical;

        if (!_local.VerifyCredentials(userName, password))
            return AuthResult.Fail(AuthOutcome.InvalidCredentials, "Usuario o contraseña incorrectos.");

        var session = await AcquireSessionAsync(userName.Trim(), password, normalizedKey, cancellationToken).ConfigureAwait(false);
        if (!session.Success || session.Session is null)
            return AuthResult.Fail(LicensingOutcomeMapper.ResolveOutcome(session.ErrorCode, credentials: false, hasSession: false), session.Message);

        var activation = await _api!.ActivateAsync(session.Session.Token, normalizedKey, MachineId, cancellationToken).ConfigureAwait(false);
        if (!activation.Success && activation.Failure is not (ActivationFailure.AlreadyRedeemed or ActivationFailure.ServerError))
            return AuthResult.Fail(LicensingOutcomeMapper.FromActivation(activation.Failure), activation.Message);

        var account = SaveServerAccount(userName.Trim(), password, normalizedKey, isCku ? cku : null,
            activation.License?.Plan ?? ServerLicensePlan.Unknown, activation.License?.ActivatedUtc, activation.License?.ExpiresUtc,
            session.Session.User.Id);

        if (account is null) return AuthResult.Fail(AuthOutcome.StorageError, "No se pudo guardar la migración.");

        _tokens.Set(session.Session.Token);
        _sessionUserName = account.UserName;
        return AuthResult.Ok(ToSession(account)) with
        {
            Access = AccessContext.Server("Cuenta migrada al servidor."),
            SessionToken = session.Session.Token
        };
    }

    public async Task<bool> LogoutAsync(CancellationToken cancellationToken)
    {
        var token = _tokens.Token;
        _tokens.Set(null);
        _sessionUserName = null;
        if (token is null || !IsServerConfigured) return true;

        var result = await _api!.LogoutAsync(token, MachineId, cancellationToken).ConfigureAwait(false);
        return result.Success;
    }

    public async Task<ClientOptimizationPolicy> GetOptimizationsAsync(CancellationToken cancellationToken)
    {
        if (!IsServerConfigured || string.IsNullOrWhiteSpace(_tokens.Token)) return ClientOptimizationPolicy.Empty;
        return await _api!.GetOptimizationsAsync(_tokens.Token, cancellationToken).ConfigureAwait(false);
    }

    public async Task<bool> ReportOptimizationUsageAsync(string id, string outcome, CancellationToken cancellationToken)
    {
        if (!IsServerConfigured || string.IsNullOrWhiteSpace(_tokens.Token)) return false;
        return await _api!.ReportOptimizationUsageAsync(_tokens.Token, id, outcome, cancellationToken).ConfigureAwait(false);
    }

    private async Task<AuthResponse> AcquireSessionAsync(string userName, string password, string licenseKey, CancellationToken cancellationToken)
    {
        var register = await _api!.RegisterAsync(userName, password, licenseKey, MachineId, cancellationToken).ConfigureAwait(false);
        if (register.Success) return register;
        if (IsUnreachable(register.ErrorCode) || !IsUserExists(register.ErrorCode)) return register;

        return await _api.LoginAsync(userName, password, MachineId, cancellationToken).ConfigureAwait(false);
    }

    private AuthResult OfflineLogin(string userName, string password, AccountRecord? known, string serverMessage)
    {
        var local = _local.Login(userName, password);
        if (!local.Success) return local;

        if (known is null) return local with { Access = AccessContext.Offline() };

        _sessionUserName = known.UserName;
        var now = _clock.GetUtcNow();
        var ends = GraceWindow.EndsAt(known, _options.GracePeriod);

        if (!GraceWindow.IsOpen(known, now, _options.GracePeriod))
        {
            return AuthResult.Fail(AuthOutcome.Expired,
                "El servidor no está disponible y esta cuenta ya no puede entrar sin conexión. " +
                "Conecta el equipo a Internet para validar tu licencia. " + DescribeGrace(known, ends, serverMessage));
        }

        return local with { Access = AccessContext.Grace(ends ?? now, DescribeGrace(known, ends, serverMessage)) };
    }

    private ValidationResult OfflineValidation(AccountRecord? account, string? reason)
    {
        if (account is null)
            return new ValidationResult(ValidationOutcome.Invalid, "No se pudo localizar la cuenta de la sesión.");

        var now = _clock.GetUtcNow();
        var ends = GraceWindow.EndsAt(account, _options.GracePeriod);
        var message = DescribeGrace(account, ends, reason ?? "el servidor no responde.");

        return GraceWindow.IsOpen(account, now, _options.GracePeriod)
            ? new ValidationResult(ValidationOutcome.Unreachable, message, null, account)
            : new ValidationResult(ValidationOutcome.Invalid, message, null, account);
    }

    private static string DescribeGrace(AccountRecord account, DateTimeOffset? ends, string serverMessage)
    {
        var validated = account.LastValidationUtc is { } value
            ? $"Última validación: {value.ToLocalTime():dd/MM/yyyy HH:mm}. "
            : "Esta licencia todavía no se ha validado con el servidor. ";
        var limit = ends is { } end ? $"Modo sin conexión válido hasta {end.ToLocalTime():dd/MM/yyyy HH:mm}. " : string.Empty;
        return "Modo sin conexión. " + validated + limit + serverMessage;
    }

    private AccountRecord? FindEntry(string? userName)
    {
        if (string.IsNullOrWhiteSpace(userName)) return null;

        try
        {
            var normalized = AuthenticationService.NormalizeUserName(userName);
            return _local.Store.Load().FirstOrDefault(a => a.NormalizedUserName == normalized);
        }
        catch (InvalidDataException)
        {
            return null;
        }
    }

    private AccountRecord? SaveServerAccount(
        string userName, string password, string key, CkuKeyPayload? cku, ServerLicensePlan plan,
        DateTimeOffset? activatedUtc, DateTimeOffset? expiresUtc, string? serverUserId)
    {
        var now = _clock.GetUtcNow();
        var normalizedUser = AuthenticationService.NormalizeUserName(userName);
        var updated = _local.UpdateAccount(a => a.NormalizedUserName == normalizedUser, a =>
        {
            a.Source = AccountSource.Server;
            a.LastOnlineUtc = now;
            a.LastValidationUtc = now;
            a.ServerUserId = serverUserId ?? a.ServerUserId;
            ApplyServerLicense(a, plan, activatedUtc, expiresUtc);
            if (key.Length > 0)
            {
                a.KeyHash = AccountSecrets.HashSecret(key);
                if (cku is not null) a.KeyId = cku.KeyIdHex;
            }
        });

        if (!updated)
        {
            var (salt, hash) = AccountSecrets.HashPassword(password);
            var record = new AccountRecord
            {
                UserName = userName,
                NormalizedUserName = normalizedUser,
                PasswordSalt = salt,
                PasswordHash = hash,
                PasswordIterations = AccountSecrets.PasswordIterations,
                CreatedUtc = now,
                LastOnlineUtc = now,
                LastValidationUtc = now,
                ServerUserId = serverUserId,
                Source = AccountSource.Server,
                KeyHash = key.Length > 0 ? AccountSecrets.HashSecret(key) : string.Empty,
                KeyId = cku?.KeyIdHex ?? string.Empty
            };
            ApplyServerLicense(record, plan, activatedUtc, expiresUtc);

            try
            {
                _local.Store.Save([.. _local.Store.Load(), record]);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                return null;
            }
        }

        return FindEntry(userName);
    }

    private AccountRecord? SaveServerLicense(AccountRecord entry, ServerLicensePlan plan, DateTimeOffset? activated, DateTimeOffset? expires, string? serverUserId)
    {
        var now = _clock.GetUtcNow();
        _local.UpdateAccount(a => a.Id == entry.Id, a =>
        {
            a.Source = AccountSource.Server;
            a.LastOnlineUtc = now;
            a.LastValidationUtc = now;
            a.ServerUserId = serverUserId ?? a.ServerUserId;
            ApplyServerLicense(a, plan, activated, expires);
        });

        return FindEntry(entry.UserName);
    }

    private static void ApplyServerLicense(AccountRecord account, ServerLicensePlan plan, DateTimeOffset? activated, DateTimeOffset? expires)
    {
        switch (plan)
        {
            case ServerLicensePlan.Lifetime:
                account.ServerPlan = "LIFETIME";
                account.ServerExpiresUtc = null;
                break;
            case ServerLicensePlan.Weekly:
                account.ServerPlan = "WEEKLY";
                if (expires is not null) account.ServerExpiresUtc = expires;
                break;
            default:
                if (expires is not null) account.ServerExpiresUtc = expires;
                break;
        }

        if (activated is { } value) account.ServerActivatedUtc = value;
    }

    private void ApplyPolicy(PolicySnapshot? policy)
    {
        if (policy is null) return;

        _policy.Apply(new PolicyState
        {
            MinimumVersion = policy.MinimumVersion,
            LatestVersion = policy.LatestVersion,
            UpdateRequired = policy.UpdateRequired,
            BetaAllowed = policy.BetaAllowed,
            Message = policy.Message,
            ReceivedUtc = _clock.GetUtcNow()
        });
    }

    private static (ValidationOutcome Outcome, string Message) MapValidationFailure(string? code, bool valid)
    {
        var effective = (code ?? string.Empty).Trim().ToUpperInvariant();
        if (valid || effective.Length == 0 || effective == "VERSION_BLOCKED") return (ValidationOutcome.Valid, string.Empty);

        return effective switch
        {
            "LICENSE_REVOKED" or "KEY_REVOKED" or "REVOKED" => (ValidationOutcome.Revoked, "El servidor ha revocado esta licencia."),
            "LICENSE_EXPIRED" or "KEY_EXPIRED" or "EXPIRED" => (ValidationOutcome.Expired, "La licencia ha caducado. Renueva con una key nueva."),
            "EMERGENCY_STOP" => (ValidationOutcome.EmergencyStop, "El servicio está detenido por una parada de emergencia del administrador."),
            "MAINTENANCE" => (ValidationOutcome.Maintenance, "El servicio está en mantenimiento. Inténtalo de nuevo más tarde."),
            "USER_SUSPENDED" or "USER_BLOCKED" or "ACCOUNT_LOCKED" or "DEVICE_BLOCKED" or "DEVICE_MISMATCH"
                or "SESSION_INVALID" or "MODULE_DISABLED" => (ValidationOutcome.AccountBlocked, "El servidor ha bloqueado el acceso de esta cuenta o equipo."),
            _ => (ValidationOutcome.Invalid, "El servidor ha rechazado esta licencia (" + effective + ").")
        };
    }

    private static bool IsUnreachable(string? code)
        => string.Equals(code, LicenseApiResult<object>.Unreachable, StringComparison.OrdinalIgnoreCase);

    private static bool IsUserExists(string? code)
        => (code ?? string.Empty).ToUpperInvariant() is "USER_EXISTS" or "USERNAME_TAKEN" or "DUPLICATE_USER" or "USER_ALREADY_EXISTS";

    private static string NormalizeKey(string? key) =>
        new string((key ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static AuthSession ToSession(AccountRecord account)
    {
        var plan = AuthenticationService.EffectivePlan(account, account.Plan);
        return new AuthSession(account.Id, account.UserName, plan,
            account.ServerActivatedUtc ?? account.ActivatedUtc,
            AuthenticationService.EffectiveExpiry(account));
    }
}
