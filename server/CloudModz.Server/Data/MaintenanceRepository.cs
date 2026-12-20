using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

/// <summary>Conteos agregados del sistema para el panel del owner (solo lectura).</summary>
public sealed record ServerStatsRecord(
    int Users,
    int Owners,
    int BlockedUsers,
    int SuspendedUsers,
    int Licenses,
    int LicensesActive,
    int LicensesSuspended,
    int LicensesRevoked,
    int LicensesExpired,
    int ActiveBindings,
    int Devices,
    int ActiveSessions,
    int AuditEntries,
    int Heartbeats,
    int UpdateHistory,
    int GitHubWhitelist);

/// <summary>
/// Operaciones de mantenimiento general sobre la base SQLite: estadísticas, limpieza de datos vencidos,
/// optimización y copia de seguridad consistente con <c>VACUUM INTO</c>. Todo lo ejecuta el owner.
/// </summary>
public sealed class MaintenanceRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public MaintenanceRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public string DatabasePath => _db.DatabasePath;

    /// <summary>Tamaño real en disco de la base, incluyendo WAL y SHM.</summary>
    public long DatabaseBytes()
    {
        long total = 0;
        foreach (var suffix in new[] { string.Empty, "-wal", "-shm" })
        {
            var info = new FileInfo(_db.DatabasePath + suffix);
            if (info.Exists) total += info.Length;
        }

        return total;
    }

    public async Task<ServerStatsRecord> GetStatsAsync(CancellationToken ct = default)
    {
        var nowText = TimeText.FormatUtc(_clock.GetUtcNow());
        return await _db.QueryAsync(async (conn, token) =>
        {
            async Task<int> CountAsync(string sql)
            {
                await using var command = conn.Command(sql).Add("$now", nowText);
                return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
            }

            var users = await CountAsync("SELECT COUNT(*) FROM users;").ConfigureAwait(false);
            var owners = await CountAsync("SELECT COUNT(*) FROM users WHERE is_owner = 1;").ConfigureAwait(false);
            var blocked = await CountAsync("SELECT COUNT(*) FROM users WHERE is_blocked = 1;").ConfigureAwait(false);
            var suspended = await CountAsync("SELECT COUNT(*) FROM users WHERE is_suspended = 1;").ConfigureAwait(false);
            var licenses = await CountAsync("SELECT COUNT(*) FROM licenses;").ConfigureAwait(false);
            var active = await CountAsync(
                "SELECT COUNT(*) FROM licenses WHERE status = 'ACTIVE' AND (expires_utc IS NULL OR expires_utc > $now);").ConfigureAwait(false);
            var suspendedLicenses = await CountAsync("SELECT COUNT(*) FROM licenses WHERE status = 'SUSPENDED';").ConfigureAwait(false);
            var revoked = await CountAsync("SELECT COUNT(*) FROM licenses WHERE status = 'REVOKED';").ConfigureAwait(false);
            var expired = await CountAsync(
                "SELECT COUNT(*) FROM licenses WHERE status = 'EXPIRED' OR (status = 'ACTIVE' AND expires_utc IS NOT NULL AND expires_utc <= $now);")
                .ConfigureAwait(false);
            var bindings = await CountAsync("SELECT COUNT(*) FROM license_bindings WHERE status = 'ACTIVE';").ConfigureAwait(false);
            var devices = await CountAsync("SELECT COUNT(*) FROM devices;").ConfigureAwait(false);
            var sessions = await CountAsync("SELECT COUNT(*) FROM sessions WHERE revoked = 0 AND expires_utc > $now;").ConfigureAwait(false);
            var audit = await CountAsync("SELECT COUNT(*) FROM audit_log;").ConfigureAwait(false);
            var heartbeats = await CountAsync("SELECT COUNT(*) FROM heartbeats;").ConfigureAwait(false);
            var history = await CountAsync("SELECT COUNT(*) FROM update_history;").ConfigureAwait(false);
            var whitelist = await CountAsync("SELECT COUNT(*) FROM github_whitelist;").ConfigureAwait(false);

            return new ServerStatsRecord(users, owners, blocked, suspended, licenses, active, suspendedLicenses, revoked, expired,
                bindings, devices, sessions, audit, heartbeats, history, whitelist);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Borra sesiones caducadas o revocadas; nunca toca una sesión activa.</summary>
    public async Task<int> PurgeSessionsAsync(CancellationToken ct = default)
    {
        var nowText = TimeText.FormatUtc(_clock.GetUtcNow());
        return await ExecuteAsync("DELETE FROM sessions WHERE expires_utc <= $now OR revoked = 1;",
            command => command.Add("$now", nowText), ct).ConfigureAwait(false);
    }

    public Task<int> PurgeHeartbeatsAsync(DateTimeOffset cutoff, CancellationToken ct = default) =>
        ExecuteAsync("DELETE FROM heartbeats WHERE created_utc < $cutoff;",
            command => command.Add("$cutoff", TimeText.FormatUtc(cutoff)), ct);

    public Task<int> PurgeUpdateHistoryAsync(DateTimeOffset cutoff, CancellationToken ct = default) =>
        ExecuteAsync("DELETE FROM update_history WHERE created_utc < $cutoff;",
            command => command.Add("$cutoff", TimeText.FormatUtc(cutoff)), ct);

    /// <summary>
    /// Purga auditoría antigua. Los cambios de contraseña del owner nunca se borran: son la marca que
    /// distingue una contraseña elegida por el owner de la contraseña inicial integrada.
    /// </summary>
    public Task<int> PurgeAuditAsync(DateTimeOffset cutoff, CancellationToken ct = default) =>
        ExecuteAsync("DELETE FROM audit_log WHERE created_utc < $cutoff AND action <> $keep;",
            command => command.Add("$cutoff", TimeText.FormatUtc(cutoff)).Add("$keep", AuditActions.OwnerPasswordChanged), ct);

    public async Task OptimizeAsync(CancellationToken ct = default)
    {
        await _db.ExecuteAsync(async (conn, token) =>
        {
            await using (var optimize = conn.Command("PRAGMA optimize;"))
            {
                await optimize.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }

            await using (var vacuum = conn.Command("VACUUM;"))
            {
                await vacuum.ExecuteNonQueryAsync(token).ConfigureAwait(false);
            }
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Copia consistente de la base en <paramref name="path"/> (debe no existir).</summary>
    public Task BackupToAsync(string path, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Ruta de copia vacía.", nameof(path));
        var escaped = Path.GetFullPath(path).Replace("'", "''");
        return _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"VACUUM INTO '{escaped}';");
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
    }

    private Task<int> ExecuteAsync(string sql, Action<SqliteCommand> bind, CancellationToken ct) =>
        _db.QueryAsync<int>(async (conn, token) =>
        {
            await using var command = conn.Command(sql);
            bind(command);
            return await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
}
