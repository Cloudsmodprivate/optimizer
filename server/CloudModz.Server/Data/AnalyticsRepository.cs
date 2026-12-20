using CloudModz.Server.Hosting;

namespace CloudModz.Server.Data;

/// <summary>Consultas agregadas por franja temporal sobre datos reales (sin telemetría externa).</summary>
public sealed class AnalyticsRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public AnalyticsRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>Agrupa por día (10) u hora (13) según la granularidad pedida.</summary>
    private async Task<Dictionary<string, int>> GroupAsync(string selectAndFrom, DateTimeOffset from, DateTimeOffset to,
        int bucketChars, CancellationToken ct)
    {
        var sql = selectAndFrom.Replace("{bucket}", $"substr(created_utc, 1, {bucketChars})");
        return await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(sql)
                .Add("$from", TimeText.FormatUtc(from)).Add("$to", TimeText.FormatUtc(to));
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                map[reader.GetString(0)] = (int)reader.GetInt64(1);
            return map;
        }, ct).ConfigureAwait(false);
    }

    public Task<Dictionary<string, int>> UsersCreatedAsync(DateTimeOffset from, DateTimeOffset to, int bucketChars, CancellationToken ct) =>
        GroupAsync("SELECT {bucket}, COUNT(*) FROM users WHERE created_utc >= $from AND created_utc <= $to GROUP BY 1;",
            from, to, bucketChars, ct);

    public Task<Dictionary<string, int>> LoginsAsync(DateTimeOffset from, DateTimeOffset to, int bucketChars, CancellationToken ct) =>
        GroupAsync("SELECT {bucket}, COUNT(*) FROM audit_log WHERE action = 'LOGIN_SUCCEEDED' " +
                   "AND created_utc >= $from AND created_utc <= $to GROUP BY 1;", from, to, bucketChars, ct);

    public Task<Dictionary<string, int>> FailedLoginsAsync(DateTimeOffset from, DateTimeOffset to, int bucketChars, CancellationToken ct) =>
        GroupAsync("SELECT {bucket}, COUNT(*) FROM audit_log WHERE action IN ('LOGIN_FAILED', 'STAFF_LOGIN_FAILED') " +
                   "AND created_utc >= $from AND created_utc <= $to GROUP BY 1;", from, to, bucketChars, ct);

    public Task<Dictionary<string, int>> ActiveDevicesAsync(DateTimeOffset from, DateTimeOffset to, int bucketChars, CancellationToken ct) =>
        GroupAsync("SELECT {bucket}, COUNT(DISTINCT COALESCE(user_id, device_id)) FROM heartbeats " +
                   "WHERE created_utc >= $from AND created_utc <= $to GROUP BY 1;", from, to, bucketChars, ct);

    public async Task<Dictionary<string, int>> LicensesIssuedAsync(DateTimeOffset from, DateTimeOffset to, int bucketChars, CancellationToken ct)
    {
        var sql = "SELECT substr(issued_utc, 1, " + bucketChars + "), COUNT(*) FROM licenses WHERE issued_utc >= $from AND issued_utc <= $to GROUP BY 1;";
        return await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(sql)
                .Add("$from", TimeText.FormatUtc(from)).Add("$to", TimeText.FormatUtc(to));
            var map = new Dictionary<string, int>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) map[reader.GetString(0)] = (int)reader.GetInt64(1);
            return map;
        }, ct).ConfigureAwait(false);
    }

    public Task<Dictionary<string, int>> EventsByActionAsync(string action, DateTimeOffset from, DateTimeOffset to, int bucketChars, CancellationToken ct) =>
        GroupAsync("SELECT {bucket}, COUNT(*) FROM audit_log WHERE action = '" + action.Replace("'", "''") + "' " +
                   "AND created_utc >= $from AND created_utc <= $to GROUP BY 1;", from, to, bucketChars, ct);

    public Task<Dictionary<string, int>> UpdateStatusCountsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        GroupAsync("SELECT status, COUNT(*) FROM update_history WHERE created_utc >= $from AND created_utc <= $to GROUP BY status;",
            from, to, 10, ct);

    public async Task<List<(string Name, int Value)>> VersionDistributionAsync(CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT COALESCE(NULLIF(app_version, ''), 'desconocida'), COUNT(*) FROM devices GROUP BY 1 ORDER BY COUNT(*) DESC;");
            var list = new List<(string, int)>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add((reader.GetString(0), (int)reader.GetInt64(1)));
            return list;
        }, ct).ConfigureAwait(false);

    public async Task<List<(string Name, int Value)>> IncidentSeverityCountsAsync(CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT lower(severity), COUNT(*) FROM security_incidents GROUP BY 1 ORDER BY COUNT(*) DESC;");
            var list = new List<(string, int)>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add((reader.GetString(0), (int)reader.GetInt64(1)));
            return list;
        }, ct).ConfigureAwait(false);

    public async Task<List<(string Action, int Count)>> TopActionsAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT action, COUNT(*) FROM audit_log WHERE created_utc >= $from AND created_utc <= $to GROUP BY action ORDER BY COUNT(*) DESC LIMIT 12;")
                .Add("$from", TimeText.FormatUtc(from)).Add("$to", TimeText.FormatUtc(to));
            var list = new List<(string, int)>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add((reader.GetString(0), (int)reader.GetInt64(1)));
            return list;
        }, ct).ConfigureAwait(false);

    public async Task<(int Registrations, int NewUsers, int KeysActivated)> RangeCountersAsync(DateTimeOffset from, DateTimeOffset to, CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            var fromText = TimeText.FormatUtc(from);
            var toText = TimeText.FormatUtc(to);
            async Task<int> CountAsync(string sql)
            {
                await using var command = conn.Command(sql).Add("$from", fromText).Add("$to", toText);
                return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
            }

            var registrations = await CountAsync(
                "SELECT COUNT(*) FROM audit_log WHERE action = 'USER_REGISTERED' AND created_utc >= $from AND created_utc <= $to;").ConfigureAwait(false);
            var newUsers = await CountAsync(
                "SELECT COUNT(*) FROM users WHERE created_utc >= $from AND created_utc <= $to;").ConfigureAwait(false);
            var activated = await CountAsync(
                "SELECT COUNT(DISTINCT license_id) FROM license_bindings WHERE bound_utc >= $from AND bound_utc <= $to;").ConfigureAwait(false);
            return (registrations, newUsers, activated);
        }, ct).ConfigureAwait(false);

    public async Task<double> AverageLicenseDurationDaysAsync(CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT COALESCE(AVG(julianday(expires_utc) - julianday(issued_utc)), 0) FROM licenses " +
                "WHERE expires_utc IS NOT NULL AND status <> 'REVOKED';");
            var value = await command.ExecuteScalarAsync(token).ConfigureAwait(false);
            return value is null or DBNull ? 0 : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }, ct).ConfigureAwait(false);

    public async Task<double> AverageDevicesPerLicenseAsync(CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT COALESCE(AVG(cnt), 0) FROM (SELECT COUNT(*) AS cnt FROM license_bindings WHERE status = 'ACTIVE' GROUP BY license_id);");
            var value = await command.ExecuteScalarAsync(token).ConfigureAwait(false);
            return value is null or DBNull ? 0 : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
        }, ct).ConfigureAwait(false);

    public async Task<int> LockedAccountsAsync(CancellationToken ct)
    {
        var now = TimeText.FormatUtc(_clock.GetUtcNow());
        return await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT COUNT(*) FROM users WHERE lockout_until IS NOT NULL AND lockout_until > $now;").Add("$now", now);
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public async Task<int> ActiveStaffAsync(CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT COUNT(*) FROM staff WHERE is_active = 1 AND is_blocked = 0;");
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

    public async Task<int> AvailableLicensesAsync(CancellationToken ct) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT COUNT(*) FROM licenses l WHERE l.status = 'ACTIVE' AND (l.expires_utc IS NULL OR l.expires_utc > $now) " +
                "AND NOT EXISTS (SELECT 1 FROM license_bindings b WHERE b.license_id = l.id AND b.status = 'ACTIVE');")
                .Add("$now", TimeText.FormatUtc(_clock.GetUtcNow()));
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
}
