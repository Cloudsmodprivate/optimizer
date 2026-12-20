using System.Security.Cryptography;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>
/// Acceso local sobre <c>accounts.json</c>, sin servidor: registro, entrada y renovación con keys
/// CMZ1 verificadas criptográficamente. Es la capa que se mantiene solo para las cuentas antiguas
/// y para el modo sin conexión; <see cref="LicensingClient"/> decide cuándo se usa.
/// </summary>
public sealed class AuthenticationService
{
    private const int PasswordIterations = 210_000;
    private const int SaltBytes = 16;
    private const int HashBytes = 32;
    private const int MinPasswordLength = 8;
    private const int MaxPasswordLength = 128;
    private const int MinUserNameLength = 3;
    private const int MaxUserNameLength = 24;

    private readonly AccountStore _store;
    private readonly LicenseKeyValidator _keys;
    private readonly TimeProvider _clock;
    private readonly object _gate = new();

    public AuthenticationService(
        string accountsPath,
        LicenseKeyValidator? keyValidator = null,
        TimeProvider? clock = null)
    {
        _store = new AccountStore(accountsPath);
        _keys = keyValidator ?? LicenseKeyValidator.Production;
        _clock = clock ?? TimeProvider.System;
    }

    public string AccountsPath => _store.FilePath;

    public AccountStore Store => _store;

    public TimeProvider Clock => _clock;

    public bool TryHasAccounts(out bool hasAccounts, out string error)
    {
        try
        {
            lock (_gate) hasAccounts = _store.Load().Count > 0;
            error = string.Empty;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            hasAccounts = false;
            error = ex.Message;
            return false;
        }
    }

    public AuthResult Register(string userName, string password, string confirmPassword, string key)
    {
        var cleaned = (userName ?? string.Empty).Trim();
        var validation = ValidateUserName(cleaned);
        if (validation is not null) return AuthResult.Fail(AuthOutcome.InvalidInput, validation);

        validation = ValidatePassword(password);
        if (validation is not null) return AuthResult.Fail(AuthOutcome.InvalidInput, validation);

        if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
            return AuthResult.Fail(AuthOutcome.InvalidInput, "Las dos contraseñas no coinciden.");

        var normalizedKey = NormalizeKey(key);
        if (!_keys.TryValidate(normalizedKey, out var payload, out var keyError))
            return AuthResult.Fail(AuthOutcome.KeyInvalid, keyError);

        var now = _clock.GetUtcNow();
        var normalizedUser = NormalizeUserName(cleaned);

        try
        {
            lock (_gate)
            {
                var accounts = _store.Load().ToList();

                if (accounts.Any(a => a.NormalizedUserName == normalizedUser))
                    return AuthResult.Fail(AuthOutcome.InvalidInput, "Ese usuario ya existe. Elige otro o inicia sesión.");

                if (accounts.Any(a => a.KeyId == payload.KeyId || a.KeyHash == AccountSecrets.HashSecret(normalizedKey)))
                    return AuthResult.Fail(AuthOutcome.KeyInUse, "Esta key ya está vinculada a otra cuenta de este equipo.");

                var (salt, hash) = HashPassword(password);
                var account = new AccountRecord
                {
                    Id = Guid.NewGuid(),
                    UserName = cleaned,
                    NormalizedUserName = normalizedUser,
                    PasswordSalt = salt,
                    PasswordHash = hash,
                    PasswordIterations = PasswordIterations,
                    CreatedUtc = now,
                    KeyId = payload.KeyId,
                    KeyHash = AccountSecrets.HashSecret(normalizedKey),
                    Plan = payload.Plan,
                    ActivatedUtc = now,
                    ExpiresUtc = payload.ExpiryFrom(now),
                    LastLoginUtc = now,
                    Source = AccountSource.Offline
                };

                accounts.Add(account);
                _store.Save(accounts);

                return AuthResult.Ok(BuildSession(account)) with { Access = AccessContext.Offline() };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return AuthResult.Fail(AuthOutcome.StorageError, "No se pudo guardar la cuenta: " + ex.Message);
        }
    }

    public AuthResult Login(string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return AuthResult.Fail(AuthOutcome.InvalidInput, "Escribe tu usuario y contraseña.");

        var normalizedUser = NormalizeUserName(userName.Trim());
        var now = _clock.GetUtcNow();

        try
        {
            lock (_gate)
            {
                var accounts = _store.Load().ToList();
                var account = accounts.FirstOrDefault(a => a.NormalizedUserName == normalizedUser);

                // Mismo mensaje para usuario inexistente y contraseña incorrecta.
                if (account is null || !VerifyPassword(account, password))
                    return AuthResult.Fail(AuthOutcome.InvalidCredentials, "Usuario o contraseña incorrectos.");

                if (EffectiveExpiry(account) is { } expires && expires <= now)
                {
                    return AuthResult.Fail(
                        AuthOutcome.Expired,
                        account.Source == AccountSource.Server
                            ? $"Tu acceso caducó el {expires.ToLocalTime():dd/MM/yyyy}. Renueva con una key nueva."
                            : $"Tu acceso semanal caducó el {expires.ToLocalTime():dd/MM/yyyy}. Renueva con una key nueva.");
                }

                account.LastLoginUtc = now;
                TrySave(accounts);

                return AuthResult.Ok(BuildSession(account));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return AuthResult.Fail(AuthOutcome.StorageError, "No se pudo leer el archivo de cuentas: " + ex.Message);
        }
    }

    public AuthResult Renew(string userName, string password, string key)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password))
            return AuthResult.Fail(AuthOutcome.InvalidInput, "Escribe tu usuario y contraseña.");

        var normalizedKey = NormalizeKey(key);

        // La renovación admite una key CKU nueva igual que una CMZ1 antigua.
        var isCku = CkuKey.TryParse(normalizedKey, out var cku, out _);
        LicenseKeyPayload payload = null!;
        if (!isCku && !_keys.TryValidate(normalizedKey, out payload, out var keyError))
            return AuthResult.Fail(AuthOutcome.KeyInvalid, keyError);
        if (isCku) normalizedKey = cku.Canonical;

        var keyId = isCku ? cku.KeyIdHex : payload.KeyId;
        var newPlan = isCku ? LicensePlan.Lifetime : payload.Plan;

        var normalizedUser = NormalizeUserName(userName.Trim());
        var now = _clock.GetUtcNow();

        try
        {
            lock (_gate)
            {
                var accounts = _store.Load().ToList();
                var account = accounts.FirstOrDefault(a => a.NormalizedUserName == normalizedUser);

                if (account is null || !VerifyPassword(account, password))
                    return AuthResult.Fail(AuthOutcome.InvalidCredentials, "Usuario o contraseña incorrectos.");

                if (account.Plan == LicensePlan.Lifetime && account.ExpiresUtc is null)
                    return AuthResult.Fail(AuthOutcome.InvalidInput, "Esta cuenta ya tiene acceso lifetime.");

                var keyHash = AccountSecrets.HashSecret(normalizedKey);
                if (account.KeyId == keyId || account.KeyHash == keyHash)
                    return AuthResult.Fail(AuthOutcome.KeyInUse, "Esa key ya está vinculada a esta cuenta. Usa una key nueva.");

                if (accounts.Any(a => a.Id != account.Id && (a.KeyId == keyId || a.KeyHash == keyHash)))
                    return AuthResult.Fail(AuthOutcome.KeyInUse, "Esta key ya está vinculada a otra cuenta de este equipo.");

                var baseDate = account.ExpiresUtc is { } current && current > now ? current : now;
                account.KeyId = keyId;
                account.KeyHash = keyHash;
                account.Plan = newPlan;
                account.ExpiresUtc = newPlan == LicensePlan.Weekly ? baseDate.AddDays(7) : null;
                account.LastLoginUtc = now;

                _store.Save(accounts);
                return AuthResult.Ok(BuildSession(account)) with { Access = AccessContext.Offline() };
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return AuthResult.Fail(AuthOutcome.StorageError, "No se pudo renovar el acceso: " + ex.Message);
        }
    }

    /// <summary>True si el usuario y la contraseña coinciden con una cuenta guardada.</summary>
    public bool VerifyCredentials(string userName, string password)
    {
        if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrEmpty(password)) return false;

        try
        {
            lock (_gate)
            {
                var normalized = NormalizeUserName(userName.Trim());
                var account = _store.Load().FirstOrDefault(a => a.NormalizedUserName == normalized);
                return account is not null && VerifyPassword(account, password);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    public AccountRecord? FindAccount(string userName)
    {
        if (string.IsNullOrWhiteSpace(userName)) return null;

        try
        {
            lock (_gate)
            {
                var normalized = NormalizeUserName(userName.Trim());
                return _store.Load().FirstOrDefault(a => a.NormalizedUserName == normalized);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return null;
        }
    }

    /// <summary>Actualiza los datos de servidor de una cuenta existente (validación, login remoto o migración).</summary>
    public bool UpdateAccount(Func<AccountRecord, bool> predicate, Action<AccountRecord> update)
    {
        try
        {
            lock (_gate)
            {
                var accounts = _store.Load().ToList();
                var account = accounts.FirstOrDefault(predicate);
                if (account is null) return false;

                update(account);
                _store.Save(accounts);
                return true;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return false;
        }
    }

    public static string? ValidateUserName(string userName)
    {
        if (userName.Length is < MinUserNameLength or > MaxUserNameLength)
            return $"El usuario debe tener entre {MinUserNameLength} y {MaxUserNameLength} caracteres.";

        if (userName.Any(c => !char.IsLetterOrDigit(c) && c is not '.' and not '_' and not '-'))
            return "El usuario solo puede contener letras, números, punto, guion o guion bajo.";

        return null;
    }

    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password)) return "Escribe una contraseña.";
        if (password.Length < MinPasswordLength) return $"La contraseña debe tener al menos {MinPasswordLength} caracteres.";
        if (password.Length > MaxPasswordLength) return $"La contraseña no puede superar {MaxPasswordLength} caracteres.";
        return null;
    }

    public static string NormalizeUserName(string userName) => userName.Trim().ToUpperInvariant();

    /// <summary>El plan y la caducidad del servidor prevalecen sobre los valores locales.</summary>
    public static DateTimeOffset? EffectiveExpiry(AccountRecord account)
        => account.ServerExpiresUtc ?? account.ExpiresUtc;

    public static LicensePlan EffectivePlan(AccountRecord account, LicensePlan fallback)
    {
        var server = (account.ServerPlan ?? string.Empty).Trim().ToUpperInvariant();
        return server switch
        {
            "LIFETIME" => LicensePlan.Lifetime,
            "WEEKLY" => LicensePlan.Weekly,
            _ => fallback
        };
    }

    private static string NormalizeKey(string? key) =>
        new string((key ?? string.Empty).Where(c => !char.IsWhiteSpace(c)).ToArray());

    private static (string Salt, string Hash) HashPassword(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, PasswordIterations, HashAlgorithmName.SHA256, HashBytes);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    private static bool VerifyPassword(AccountRecord account, string password)
    {
        if (account.PasswordIterations is < 10_000 or > 1_000_000) return false;

        try
        {
            var salt = Convert.FromBase64String(account.PasswordSalt);
            var expected = Convert.FromBase64String(account.PasswordHash);
            if (salt.Length < 8 || expected.Length < 16) return false;

            var actual = Rfc2898DeriveBytes.Pbkdf2(
                password, salt, account.PasswordIterations, HashAlgorithmName.SHA256, expected.Length);

            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    private void TrySave(List<AccountRecord> accounts)
    {
        try { _store.Save(accounts); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    private AuthSession BuildSession(AccountRecord account)
    {
        var plan = EffectivePlan(account, account.Plan);
        var activated = account.ServerActivatedUtc ?? account.ActivatedUtc;
        return new AuthSession(account.Id, account.UserName, plan, activated, EffectiveExpiry(account));
    }
}
