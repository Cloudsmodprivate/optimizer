using System.Collections.Concurrent;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

public sealed record CreatedSession(string Token, SessionRecord Record);

/// <summary>
/// Ciclo de vida de los tokens de sesión: creación (32 bytes aleatorios → base64url), consulta por hash,
/// renovación deslizante al usarse y revocación.
/// </summary>
public sealed class SessionService
{
    private readonly DeviceRepository _devices;
    private readonly ServerOptions _options;
    private readonly SystemStateService _state;
    private readonly TimeProvider _clock;

    public SessionService(DeviceRepository devices, ServerOptions options, SystemStateService state)
    {
        _devices = devices;
        _options = options;
        _state = state;
        _clock = options.TimeProvider;
    }

    /// <summary>Duración efectiva de sesión: la política configurada por el owner manda sobre la de arranque.</summary>
    private async Task<TimeSpan> LifetimeAsync(CancellationToken ct)
    {
        var state = await _state.GetAsync(ct).ConfigureAwait(false);
        var days = state.Security.SessionDays;
        return days is >= 1 and <= 90 ? TimeSpan.FromDays(days) : _options.SessionLifetime;
    }

    public async Task<CreatedSession> CreateAsync(string userId, string? licenseId, string deviceId, CancellationToken ct = default)
    {
        var token = SessionTokens.Create();
        var hash = SessionTokens.Hash(token);
        var now = _clock.GetUtcNow();
        var expires = now + await LifetimeAsync(ct).ConfigureAwait(false);
        await _devices.InsertSessionAsync(hash, userId, licenseId, deviceId, expires, ct).ConfigureAwait(false);
        return new CreatedSession(token, new SessionRecord
        {
            TokenHash = hash,
            UserId = userId,
            LicenseId = licenseId,
            DeviceId = deviceId,
            IssuedUtc = now,
            ExpiresUtc = expires,
            LastSeenUtc = now
        });
    }

    /// <summary>Busca la sesión por hash. Renueva la caducidad si queda menos de la ventana de renovación.</summary>
    public async Task<SessionRecord?> FindAsync(string? token, bool renew, CancellationToken ct = default)
    {
        if (!SessionTokens.LooksValid(token)) return null;
        var record = await _devices.GetSessionAsync(SessionTokens.Hash(token!), ct).ConfigureAwait(false);
        if (record is null || record.Revoked) return null;

        var now = _clock.GetUtcNow();
        if (record.ExpiresUtc <= now) return null;

        if (renew)
        {
            var lifetime = await LifetimeAsync(ct).ConfigureAwait(false);
            if (record.ExpiresUtc - now < lifetime - _options.SessionSlidingRenewal)
            {
                var expires = now + lifetime;
                await _devices.RenewSessionAsync(record.TokenHash, expires, ct).ConfigureAwait(false);
                return record with { ExpiresUtc = expires, LastSeenUtc = now };
            }
        }

        return record;
    }

    public Task RevokeAsync(string token, CancellationToken ct = default) =>
        _devices.RevokeSessionAsync(SessionTokens.Hash(token), ct);

    /// <summary>Sesiones del usuario (para la pantalla de cuenta del owner).</summary>
    public Task<IReadOnlyList<SessionRecord>> ListForUserAsync(string userId, CancellationToken ct = default) =>
        _devices.ListSessionsForUserAsync(userId, ct);

    /// <summary>Revoca todas las sesiones del usuario salvo la actual (identificada por su hash).</summary>
    public Task<int> RevokeOtherSessionsAsync(string keepTokenHash, CancellationToken ct = default) =>
        _devices.RevokeOtherSessionsForUserAsync(keepTokenHash, ct);

    public Task RevokeAllForLicenseAsync(string licenseId, CancellationToken ct = default) =>
        _devices.RevokeSessionsForLicenseAsync(licenseId, ct);

    public Task<int> RevokeAllForUserAsync(string userId, CancellationToken ct = default) =>
        _devices.RevokeSessionsForUserAsync(userId, ct);
}

/// <summary>Autorización del owner: Bearer con una sesión válida de un usuario <c>is_owner = 1</c>.</summary>
public sealed class OwnerAuthService
{
    private readonly SessionService _sessions;
    private readonly UserRepository _users;

    public OwnerAuthService(SessionService sessions, UserRepository users)
    {
        _sessions = sessions;
        _users = users;
    }

    public async Task<ServiceResult<UserRecord>> AuthorizeAsync(HttpContext context, CancellationToken ct)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (string.IsNullOrWhiteSpace(header))
            return ServiceResult<UserRecord>.Unauthorized("AUTH_REQUIRED", "Falta la cabecera Authorization: Bearer <token>.");

        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
            return ServiceResult<UserRecord>.Unauthorized("TOKEN_INVALID", "El token no es válido.");

        var token = header["Bearer ".Length..].Trim();
        var session = await _sessions.FindAsync(token, renew: false, ct).ConfigureAwait(false);
        if (session is null)
            return ServiceResult<UserRecord>.Unauthorized("TOKEN_INVALID", "La sesión no existe, ha caducado o se ha revocado.");

        var user = await _users.GetByIdAsync(session.UserId, ct: ct).ConfigureAwait(false);
        if (user is null)
            return ServiceResult<UserRecord>.Unauthorized("TOKEN_INVALID", "La sesión no es válida.");

        if (user.IsBlocked)
            return ServiceResult<UserRecord>.Forbidden("USER_BLOCKED", "La cuenta está bloqueada.");

        if (!user.IsOwner)
            return ServiceResult<UserRecord>.Forbidden("FORBIDDEN", "Esta operación requiere permisos de owner.");

        return ServiceResult<UserRecord>.Success(user);
    }
}

/// <summary>Control de intentos fallidos: ventana de bloqueo progresivo por cuenta.</summary>
public sealed class LoginThrottle
{
    private readonly UserRepository _users;
    private readonly ServerOptions _options;
    private readonly SystemStateService _state;
    private readonly TimeProvider _clock;

    public LoginThrottle(UserRepository users, ServerOptions options, SystemStateService state)
    {
        _users = users;
        _options = options;
        _state = state;
        _clock = options.TimeProvider;
    }

    public bool IsLocked(UserRecord user, DateTimeOffset now) => user.LockoutUntil is { } until && until > now;

    public async Task<int> RegisterFailureAsync(string userId, CancellationToken ct)
    {
        var state = await _state.GetAsync(ct).ConfigureAwait(false);
        var maxAttempts = state.Security.MaxFailedAttempts is >= 3 and <= 10 ? state.Security.MaxFailedAttempts : _options.MaxFailedAttempts;
        var lockout = state.Security.LockoutMinutes is >= 1 and <= 120
            ? TimeSpan.FromMinutes(state.Security.LockoutMinutes)
            : _options.LockoutDuration;
        return await _users.RegisterFailureAsync(userId, maxAttempts, lockout, ct).ConfigureAwait(false);
    }

    public Task ClearAsync(string userId, CancellationToken ct) => _users.ClearFailuresAsync(userId, ct);
}

/// <summary>Vista pública del usuario (nunca incluye hash ni salt).</summary>
public sealed record UserView(string Id, string UserName, bool IsOwner, bool IsBlocked, string? CreatedUtc, string? LastSeenUtc);

/// <summary>Caché de licencias recién emitidas con su texto en claro, válida solo en memoria y durante minutos.</summary>
public sealed class IssuedKeyCache
{
    private static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(30);
    private readonly ConcurrentDictionary<string, Entry> _entries = new(StringComparer.Ordinal);

    public void Remember(string licenseId, string key)
    {
        Prune();
        _entries[licenseId] = new Entry(key, DateTimeOffset.UtcNow + Lifetime);
    }

    public IReadOnlyDictionary<string, string> Snapshot()
    {
        Prune();
        return _entries.ToDictionary(entry => entry.Key, entry => entry.Value.Key, StringComparer.Ordinal);
    }

    /// <summary>Vacía la caché de keys recién emitidas (mantenimiento). Devuelve cuántas había.</summary>
    public int Clear()
    {
        var count = _entries.Count;
        _entries.Clear();
        return count;
    }

    private void Prune()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var entry in _entries)
        {
            if (entry.Value.ExpiresUtc <= now) _entries.TryRemove(entry.Key, out _);
        }
    }

    private sealed record Entry(string Key, DateTimeOffset ExpiresUtc);
}
