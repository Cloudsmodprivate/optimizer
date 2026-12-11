using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

public sealed record SessionRecord
{
    public required string TokenHash { get; init; }
    public required string UserId { get; init; }
    public string? LicenseId { get; init; }
    public required string DeviceId { get; init; }
    public required DateTimeOffset IssuedUtc { get; init; }
    public required DateTimeOffset ExpiresUtc { get; init; }
    public DateTimeOffset? LastSeenUtc { get; init; }
    public bool Revoked { get; init; }
}

public sealed record HeartbeatRow(long Id, string? UserId, string? DeviceId, string? AppVersion, string? OsVersion, string? CreatedUtc, string? UserName);

public sealed record UserVersionRow(
    string UserId,
    string UserName,
    string? AppVersion,
    string? OsVersion,
    string? LastHeartbeatUtc,
    string? DeviceId,
    string? LastIp,
    string? FirstSeenUtc);

/// <summary>Acceso a <c>sessions</c>, <c>heartbeats</c> y <c>devices</c>.</summary>
public sealed class DeviceRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public DeviceRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // --- Sesiones -------------------------------------------------------------------------------

    public Task InsertSessionAsync(string tokenHash, string userId, string? licenseId, string deviceId, DateTimeOffset expiresUtc, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            var now = ServerClock.Now(_clock);
            await using var command = conn.Command(
                "INSERT INTO sessions (token_hash, user_id, license_id, device_id, issued_utc, expires_utc, last_seen_utc, revoked) " +
                "VALUES ($hash, $user, $license, $device, $now, $expires, $now, 0);")
                .Add("$hash", tokenHash).Add("$user", userId).Add("$license", licenseId).Add("$device", deviceId)
                .Add("$now", now).Add("$expires", TimeText.FormatUtc(expiresUtc));
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<SessionRecord?> GetSessionAsync(string tokenHash, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT token_hash, user_id, license_id, device_id, issued_utc, expires_utc, last_seen_utc, revoked " +
                "FROM sessions WHERE token_hash = $hash;").Add("$hash", tokenHash);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return new SessionRecord
            {
                TokenHash = reader.GetString(0),
                UserId = reader.GetString(1),
                LicenseId = reader.IsDBNull(2) ? null : reader.GetString(2),
                DeviceId = reader.GetString(3),
                IssuedUtc = TimeText.Parse(reader.GetString(4)) ?? DateTimeOffset.UnixEpoch,
                ExpiresUtc = TimeText.Parse(reader.GetString(5)) ?? DateTimeOffset.UnixEpoch,
                LastSeenUtc = reader.IsDBNull(6) ? null : TimeText.Parse(reader.GetString(6)),
                Revoked = reader.GetInt64(7) == 1
            };
        }, ct);

    public Task RenewSessionAsync(string tokenHash, DateTimeOffset expiresUtc, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE sessions SET expires_utc = $expires, last_seen_utc = $now WHERE token_hash = $hash;")
                .Add("$expires", TimeText.FormatUtc(expiresUtc)).Add("$now", ServerClock.Now(_clock)).Add("$hash", tokenHash);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task RevokeSessionAsync(string tokenHash, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE sessions SET revoked = 1 WHERE token_hash = $hash;").Add("$hash", tokenHash);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task RevokeSessionsForLicenseAsync(string licenseId, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE sessions SET revoked = 1 WHERE license_id = $license;").Add("$license", licenseId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task RevokeSessionsForUserAsync(string userId, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE sessions SET revoked = 1 WHERE user_id = $user;").Add("$user", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<int> ActiveSessionCountAsync(string licenseId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT COUNT(*) FROM sessions WHERE license_id = $license AND revoked = 0 AND expires_utc > $now;")
                .Add("$license", licenseId).Add("$now", ServerClock.Now(_clock));
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct);

    // --- Dispositivos ---------------------------------------------------------------------------

    public Task UpsertDeviceAsync(string deviceId, string? appVersion, string? osVersion, string? ip, string? userId, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("""
                INSERT INTO devices (device_id, first_seen_utc, last_seen_utc, os_version, app_version, last_ip, user_id)
                VALUES ($id, $now, $now, $os, $app, $ip, $user)
                ON CONFLICT(device_id) DO UPDATE SET
                    last_seen_utc = excluded.last_seen_utc,
                    os_version = COALESCE(excluded.os_version, devices.os_version),
                    app_version = COALESCE(excluded.app_version, devices.app_version),
                    last_ip = COALESCE(excluded.last_ip, devices.last_ip),
                    user_id = COALESCE(excluded.user_id, devices.user_id);
                """)
                .Add("$id", deviceId).Add("$now", ServerClock.Now(_clock)).Add("$os", osVersion?.Truncate(64))
                .Add("$app", appVersion?.Truncate(32)).Add("$ip", ip?.Truncate(64)).Add("$user", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    // --- Heartbeats -----------------------------------------------------------------------------

    public Task RecordHeartbeatAsync(string? userId, string deviceId, string? appVersion, string? osVersion, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO heartbeats (user_id, device_id, app_version, os_version, created_utc) VALUES ($user, $device, $app, $os, $now);")
                .Add("$user", userId).Add("$device", deviceId).Add("$app", appVersion?.Truncate(32))
                .Add("$os", osVersion?.Truncate(64)).Add("$now", ServerClock.Now(_clock));
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<HeartbeatRow?> GetLastHeartbeatAsync(string userId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT h.id, h.user_id, h.device_id, h.app_version, h.os_version, h.created_utc, u.username " +
                "FROM heartbeats h LEFT JOIN users u ON u.id = h.user_id WHERE h.user_id = $user ORDER BY h.id DESC LIMIT 1;")
                .Add("$user", userId);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return MapHeartbeat(reader);
        }, ct);

    public Task<IReadOnlyList<HeartbeatRow>> ListHeartbeatsAsync(int limit, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT h.id, h.user_id, h.device_id, h.app_version, h.os_version, h.created_utc, u.username " +
                "FROM heartbeats h LEFT JOIN users u ON u.id = h.user_id ORDER BY h.id DESC LIMIT $limit;")
                .Add("$limit", Math.Clamp(limit, 1, 2000));
            var list = new List<HeartbeatRow>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapHeartbeat(reader));
            return (IReadOnlyList<HeartbeatRow>)list;
        }, ct);

    /// <summary>Versión del heartbeat anterior del equipo (para detectar actualizaciones reales).</summary>
    public Task<string?> GetPreviousAppVersionAsync(string deviceId, long currentId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT app_version FROM heartbeats WHERE device_id = $device AND id < $id AND app_version IS NOT NULL " +
                "ORDER BY id DESC LIMIT 1;").Add("$device", deviceId).Add("$id", currentId);
            return await command.ScalarStringAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>Usuario, versión y equipo según el último heartbeat de cada usuario.</summary>
    public Task<IReadOnlyList<UserVersionRow>> ListUserVersionsAsync(CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("""
                SELECT u.id, u.username, h.app_version, h.os_version, h.created_utc, h.device_id,
                       d.last_ip, d.first_seen_utc
                FROM users u
                LEFT JOIN heartbeats h ON h.id = (SELECT hb.id FROM heartbeats hb WHERE hb.user_id = u.id ORDER BY hb.id DESC LIMIT 1)
                LEFT JOIN devices d ON d.device_id = h.device_id
                WHERE u.is_owner = 0
                ORDER BY u.username COLLATE NOCASE;
                """);
            var list = new List<UserVersionRow>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new UserVersionRow(
                    reader.GetString(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.IsDBNull(6) ? null : reader.GetString(6),
                    reader.IsDBNull(7) ? null : reader.GetString(7)));
            }

            return (IReadOnlyList<UserVersionRow>)list;
        }, ct);

    private static HeartbeatRow MapHeartbeat(SqliteDataReader reader) => new(
        reader.GetInt64(0),
        reader.IsDBNull(1) ? null : reader.GetString(1),
        reader.IsDBNull(2) ? null : reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3),
        reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5),
        reader.IsDBNull(6) ? null : reader.GetString(6));
}
