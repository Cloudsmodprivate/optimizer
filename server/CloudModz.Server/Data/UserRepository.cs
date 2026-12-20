using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

/// <summary>Entidad de usuario tal y como vive en la tabla <c>users</c>.</summary>
public sealed class UserRecord
{
    public required string Id { get; init; }
    public required string UserName { get; init; }
    public required string UserNameNorm { get; init; }
    public required byte[] PasswordHash { get; init; }
    public required byte[] PasswordSalt { get; init; }
    public int Iterations { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset? LastSeenUtc { get; init; }
    public bool IsOwner { get; init; }
    public bool IsBlocked { get; init; }
    public bool IsSuspended { get; init; }
    public string? LegacyAccount { get; init; }
    public int FailedAttempts { get; init; }
    public DateTimeOffset? LockoutUntil { get; init; }
    public string? TotpSecret { get; init; }
    public bool TotpEnabled { get; init; }
}

public sealed record UserSummary(
    string Id,
    string UserName,
    bool IsOwner,
    bool IsBlocked,
    bool IsSuspended,
    string? CreatedUtc,
    string? LastSeenUtc,
    int FailedAttempts,
    string? LockoutUntil,
    string? LicenseId,
    string? LicenseKeyMasked,
    string? LicenseStatus,
    string? LicenseExpiresUtc,
    int DeviceCount,
    int MaxDevices,
    IReadOnlyList<UserDeviceSummary> Devices,
    string? LastAppVersion,
    string? LastOsVersion,
    string? LastHeartbeatUtc,
    string? LastDeviceId,
    bool UpToDate);

public sealed record UserDeviceSummary(string DeviceId, string? Label, string Status, string? BoundUtc, string? LastSeenUtc);

/// <summary>Acceso a <c>users</c>. Todas las operaciones abren y cierran su propia conexión.</summary>
public sealed class UserRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public UserRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    private string Now() => ServerClock.Now(_clock);

    private const string Columns =
        "id, username, username_norm, password_hash, password_salt, iterations, created_utc, last_seen_utc, " +
        "is_owner, is_blocked, legacy_account, failed_attempts, lockout_until, is_suspended, totp_secret, totp_enabled";

    public Task<UserRecord?> GetByIdAsync(string id, CancellationToken ct = default, SqliteConnection? connection = null, SqliteTransaction? transaction = null) =>
        RunAsync(connection, ct, async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {Columns} FROM users WHERE id = $id;", transaction).Add("$id", id);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? Map(reader) : null;
        });

    public Task<UserRecord?> GetByNormalizedNameAsync(string normalized, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {Columns} FROM users WHERE username_norm = $norm;").Add("$norm", normalized);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? Map(reader) : null;
        }, ct);

    public Task<string?> GetIdByNormalizedNameAsync(string normalized, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT id FROM users WHERE username_norm = $norm;").Add("$norm", normalized);
            return await command.ScalarStringAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<bool> AnyOwnerAsync(CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT COUNT(*) FROM users WHERE is_owner = 1;");
            return await command.ScalarLongAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    public async Task<UserRecord> InsertAsync(SqliteConnection conn, SqliteTransaction transaction, UserRecord user, CancellationToken ct)
    {
        await using var command = conn.Command(
            "INSERT INTO users (id, username, username_norm, password_hash, password_salt, iterations, created_utc, " +
            "last_seen_utc, is_owner, is_blocked, legacy_account, updated_at, failed_attempts, lockout_until) VALUES " +
            "($id, $username, $norm, $hash, $salt, $iterations, $created, $lastSeen, $owner, $blocked, $legacy, $updated, 0, NULL);",
            transaction)
            .Add("$id", user.Id)
            .Add("$username", user.UserName)
            .Add("$norm", user.UserNameNorm)
            .Add("$hash", user.PasswordHash)
            .Add("$salt", user.PasswordSalt)
            .Add("$iterations", user.Iterations)
            .Add("$created", TimeText.FormatUtc(user.CreatedUtc))
            .Add("$lastSeen", TimeText.FormatUtc(user.LastSeenUtc ?? user.CreatedUtc))
            .Add("$owner", user.IsOwner ? 1 : 0)
            .Add("$blocked", user.IsBlocked ? 1 : 0)
            .Add("$legacy", user.LegacyAccount)
            .Add("$updated", TimeText.FormatUtc(_clock.GetUtcNow()));
        await command.RunAsync(ct).ConfigureAwait(false);
        return user;
    }

    /// <summary>Inserta un usuario en su propia transacción (arranque inicial y pruebas).</summary>
    public Task InsertAsync(UserRecord user, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            await InsertAsync(conn, transaction, user, token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task UpdatePasswordAsync(string userId, byte[] hash, byte[] salt, int iterations, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET password_hash = $hash, password_salt = $salt, iterations = $iterations, " +
                "failed_attempts = 0, lockout_until = NULL, updated_at = $now WHERE id = $id;")
                .Add("$hash", hash).Add("$salt", salt).Add("$iterations", iterations)
                .Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task TouchSeenAsync(string userId, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET last_seen_utc = $now, updated_at = $now WHERE id = $id;")
                .Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>Registra un intento fallido. Al llegar a <paramref name="maxAttempts"/> fija el bloqueo.</summary>
    public Task<int> RegisterFailureAsync(string userId, int maxAttempts, TimeSpan lockout, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            await using var read = conn.Command("SELECT failed_attempts FROM users WHERE id = $id;", transaction).Add("$id", userId);
            var current = (int)await read.ScalarLongAsync(token).ConfigureAwait(false);
            var next = current + 1;
            var locked = next >= maxAttempts;
            await using var update = conn.Command(
                "UPDATE users SET failed_attempts = $attempts, lockout_until = $until, updated_at = $now WHERE id = $id;", transaction)
                .Add("$attempts", locked ? 0 : next)
                .Add("$until", locked ? TimeText.FormatUtc(_clock.GetUtcNow() + lockout) : null)
                .Add("$now", Now())
                .Add("$id", userId);
            await update.RunAsync(token).ConfigureAwait(false);
            return locked ? next : next;
        }, ct);

    public Task ClearFailuresAsync(string userId, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET failed_attempts = 0, lockout_until = NULL, updated_at = $now WHERE id = $id;")
                .Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task SetOwnerAsync(string userId, bool isOwner, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET is_owner = $owner, updated_at = $now WHERE id = $id;")
                .Add("$owner", isOwner ? 1 : 0).Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateTotpAsync(string userId, string? secret, bool enabled, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET totp_secret = $secret, totp_enabled = $enabled, updated_at = $now WHERE id = $id;")
                .Add("$secret", secret).Add("$enabled", enabled ? 1 : 0).Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task SetSuspendedAsync(string userId, bool suspended, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET is_suspended = $suspended, updated_at = $now WHERE id = $id;")
                .Add("$suspended", suspended ? 1 : 0).Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task SetBlockedAsync(string userId, bool blocked, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE users SET is_blocked = $blocked, updated_at = $now WHERE id = $id;")
                .Add("$blocked", blocked ? 1 : 0).Add("$now", Now()).Add("$id", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>Listado de usuarios con licencia, número de dispositivos, versión y último heartbeat.</summary>
    public async Task<IReadOnlyList<UserSummary>> ListAsync(string? search, bool upToDateOnly, string minimumVersion, CancellationToken ct = default)
    {
        var rows = await _db.QueryAsync(async (conn, token) =>
        {
            var sql = """
                SELECT u.id, u.username, u.is_owner, u.is_blocked, u.created_utc, u.last_seen_utc, u.failed_attempts, u.lockout_until,
                       l.id AS license_id, l.key_masked, l.status AS license_status, l.expires_utc,
                       (SELECT COUNT(*) FROM license_bindings b WHERE b.user_id = u.id AND b.status = 'ACTIVE') AS devices,
                       COALESCE(l.max_devices, 0) AS max_devices,
                       h.app_version, h.os_version, h.created_utc AS heartbeat_utc, h.device_id AS heartbeat_device,
                       u.is_suspended
                FROM users u
                LEFT JOIN license_bindings b ON b.user_id = u.id AND b.status = 'ACTIVE'
                LEFT JOIN licenses l ON l.id = b.license_id
                LEFT JOIN heartbeats h ON h.id = (
                    SELECT hb.id FROM heartbeats hb WHERE hb.user_id = u.id ORDER BY hb.id DESC LIMIT 1)
                WHERE ($search = '' OR u.username LIKE '%' || $search || '%' OR l.key_masked LIKE '%' || $search || '%')
                GROUP BY u.id
                ORDER BY u.created_utc DESC
                LIMIT 500;
                """;
            await using var command = conn.Command(sql).Add("$search", search?.Trim() ?? string.Empty);
            var list = new List<(string Id, string Name, bool Owner, bool Blocked, string Created, string? Seen, int Failed, string? Lockout,
                string? LicenseId, string? Masked, string? Status, string? Expires, int Devices, int MaxDevices,
                string? App, string? Os, string? Heartbeat, string? DeviceId, bool Suspended)>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add((
                    reader.GetString(0), reader.GetString(1), reader.GetInt64(2) == 1, reader.GetInt64(3) == 1,
                    reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5),
                    (int)reader.GetInt64(6), reader.IsDBNull(7) ? null : reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9),
                    reader.IsDBNull(10) ? null : reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetString(11),
                    (int)reader.GetInt64(12), (int)reader.GetInt64(13),
                    reader.IsDBNull(14) ? null : reader.GetString(14), reader.IsDBNull(15) ? null : reader.GetString(15),
                    reader.IsDBNull(16) ? null : reader.GetString(16), reader.IsDBNull(17) ? null : reader.GetString(17),
                    reader.GetInt64(18) == 1));
            }

            return list;
        }, ct).ConfigureAwait(false);

        var bindings = await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT user_id, device_id, device_label, status, bound_utc, last_seen_utc FROM license_bindings ORDER BY bound_utc DESC;");
            var map = new Dictionary<string, List<UserDeviceSummary>>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                var userId = reader.GetString(0);
                if (!map.TryGetValue(userId, out var devices))
                {
                    devices = [];
                    map[userId] = devices;
                }

                devices.Add(new UserDeviceSummary(
                    reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.IsDBNull(5) ? null : reader.GetString(5)));
            }

            return map;
        }, ct).ConfigureAwait(false);

        var summaries = rows.Select(row =>
        {
            var upToDate = row.App is not null && !string.IsNullOrWhiteSpace(minimumVersion) &&
                SemVer.TryParse(row.App, out var actual) && SemVer.TryParse(minimumVersion, out var minimum) &&
                actual.CompareTo(minimum) >= 0;
            return new UserSummary(
                row.Id, row.Name, row.Owner, row.Blocked, row.Suspended, row.Created, row.Seen, row.Failed, row.Lockout,
                row.LicenseId, row.Masked, row.Status, row.Expires, row.Devices, row.MaxDevices,
                bindings.TryGetValue(row.Id, out var devices) ? devices : [],
                row.App, row.Os, row.Heartbeat, row.DeviceId, upToDate);
        }).ToList();

        return upToDateOnly ? summaries.Where(summary => !summary.UpToDate).ToList() : summaries;
    }

    private async Task<T> RunAsync<T>(SqliteConnection? connection, CancellationToken ct,
        Func<SqliteConnection, CancellationToken, Task<T>> work)
    {
        if (connection is not null) return await work(connection, ct).ConfigureAwait(false);
        return await _db.QueryAsync(work, ct).ConfigureAwait(false);
    }

    private static UserRecord Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        UserName = reader.GetString(1),
        UserNameNorm = reader.GetString(2),
        PasswordHash = (byte[])reader.GetValue(3),
        PasswordSalt = (byte[])reader.GetValue(4),
        Iterations = (int)reader.GetInt64(5),
        CreatedUtc = TimeText.Parse(reader.GetString(6)) ?? DateTimeOffset.UnixEpoch,
        LastSeenUtc = reader.IsDBNull(7) ? null : TimeText.Parse(reader.GetString(7)),
        IsOwner = reader.GetInt64(8) == 1,
        IsBlocked = reader.GetInt64(9) == 1,
        LegacyAccount = reader.IsDBNull(10) ? null : reader.GetString(10),
        FailedAttempts = (int)reader.GetInt64(11),
        LockoutUntil = reader.IsDBNull(12) ? null : TimeText.Parse(reader.GetString(12)),
        IsSuspended = reader.GetInt64(13) == 1,
        TotpSecret = reader.IsDBNull(14) ? null : reader.GetString(14),
        TotpEnabled = reader.GetInt64(15) == 1
    };
}
