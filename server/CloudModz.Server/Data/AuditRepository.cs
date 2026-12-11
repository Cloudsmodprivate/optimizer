using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

public sealed class AuditEntry
{
    public long Id { get; init; }
    public string? Actor { get; init; }
    public required string Action { get; init; }
    public string? Target { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public string? Detail { get; init; }
    public string? Ip { get; init; }
}

/// <summary>Acciones auditadas. Se usan como <c>action</c> en <c>audit_log</c> y en el historial de licencias.</summary>
public static class AuditActions
{
    public const string LicenseIssued = "LICENSE_ISSUED";
    public const string LicenseBatchIssued = "LICENSE_BATCH_ISSUED";
    public const string LicenseImportedLegacy = "LICENSE_IMPORTED_LEGACY";
    public const string LicenseSuspended = "LICENSE_SUSPENDED";
    public const string LicenseActivated = "LICENSE_ACTIVATED";
    public const string LicenseRevoked = "LICENSE_REVOKED";
    public const string LicenseExpired = "LICENSE_EXPIRED";
    public const string LicenseRegistered = "LICENSE_REGISTERED";
    public const string LicenseBound = "LICENSE_BOUND";
    public const string LicenseUnbound = "LICENSE_UNBOUND";
    public const string LicenseReleasedByDevice = "LICENSE_DEVICE_RELEASED";
    public const string LicenseRenewed = "LICENSE_RENEWED";
    public const string LicenseMaxDevicesChanged = "LICENSE_MAX_DEVICES_CHANGED";
    public const string DeviceBlocked = "DEVICE_BLOCKED";
    public const string UserBlocked = "USER_BLOCKED";
    public const string UserUnblocked = "USER_UNBLOCKED";
    public const string UserLockoutCleared = "USER_LOCKOUT_CLEARED";
    public const string LoginFailed = "LOGIN_FAILED";
    public const string LoginSucceeded = "LOGIN_SUCCEEDED";
    public const string Logout = "LOGOUT";
    public const string OwnerSeed = "OWNER_SEEDED";
    public const string UpdatePolicyChanged = "UPDATE_POLICY_CHANGED";
    public const string UpdateReported = "UPDATE_REPORTED";
    public const string WhitelistAdded = "GITHUB_WHITELIST_ADDED";
}

/// <summary>Escritura y lectura de <c>audit_log</c>. Nunca se registran tokens ni keys en claro.</summary>
public sealed class AuditRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public AuditRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    public Task WriteAsync(string action, string? actor, string? target, string? detail, string? ip, CancellationToken ct = default) =>
        WriteAsync(null, null, action, actor, target, detail, ip, ct);

    public async Task WriteAsync(SqliteConnection? connection, SqliteTransaction? transaction, string action, string? actor,
        string? target, string? detail, string? ip, CancellationToken ct = default)
    {
        var sql = "INSERT INTO audit_log (actor, action, target, created_utc, detail, ip) VALUES ($actor, $action, $target, $now, $detail, $ip);";

        if (connection is not null)
        {
            await using var command = connection.Command(sql, transaction);
            Bind(command, action, actor, target, detail, ip);
            await command.RunAsync(ct).ConfigureAwait(false);
            return;
        }

        await _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(sql);
            Bind(command, action, actor, target, detail, ip);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    private void Bind(SqliteCommand command, string action, string? actor, string? target, string? detail, string? ip) =>
        command
            .Add("$actor", actor?.Truncate(120))
            .Add("$action", action)
            .Add("$target", target?.Truncate(200))
            .Add("$now", ServerClock.Now(_clock))
            .Add("$detail", detail?.Truncate(2000))
            .Add("$ip", ip?.Truncate(64));

    public async Task<IReadOnlyList<AuditEntry>> GetForTargetAsync(string target, int limit, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id, actor, action, target, created_utc, detail, ip FROM audit_log WHERE target = $target ORDER BY id DESC LIMIT $limit;")
                .Add("$target", target).Add("$limit", limit);
            return await ReadListAsync(command, token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<AuditEntry>> ListAsync(int limit, string? action, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id, actor, action, target, created_utc, detail, ip FROM audit_log " +
                "WHERE ($action = '' OR action = $action) ORDER BY id DESC LIMIT $limit;")
                .Add("$action", action?.Trim().ToUpperInvariant() ?? string.Empty)
                .Add("$limit", Math.Clamp(limit, 1, 1000));
            return await ReadListAsync(command, token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

    private static async Task<IReadOnlyList<AuditEntry>> ReadListAsync(SqliteCommand command, CancellationToken ct)
    {
        var list = new List<AuditEntry>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            list.Add(new AuditEntry
            {
                Id = reader.GetInt64(0),
                Actor = reader.IsDBNull(1) ? null : reader.GetString(1),
                Action = reader.GetString(2),
                Target = reader.IsDBNull(3) ? null : reader.GetString(3),
                CreatedUtc = TimeText.Parse(reader.GetString(4)) ?? DateTimeOffset.UnixEpoch,
                Detail = reader.IsDBNull(5) ? null : reader.GetString(5),
                Ip = reader.IsDBNull(6) ? null : reader.GetString(6)
            });
        }

        return list;
    }
}
