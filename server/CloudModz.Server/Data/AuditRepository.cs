using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

public sealed class AuditEntry
{
    public long Id { get; init; }
    public string? Actor { get; init; }
    public string? Role { get; init; }
    public string Category { get; init; } = "system";
    public required string Action { get; init; }
    public string? Target { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public string? Detail { get; init; }
    public string? Ip { get; init; }
    public string? OldValue { get; init; }
    public string? NewValue { get; init; }
    public string? Result { get; init; }
    public string? Reason { get; init; }
    public string? RequestId { get; init; }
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
    public const string OwnerBootstrapped = "OWNER_BOOTSTRAPPED";
    public const string OwnerPasswordChanged = "OWNER_PASSWORD_CHANGED";
    public const string OwnerPasswordRotated = "OWNER_PASSWORD_ROTATED";
    public const string OwnerPasswordReset = "OWNER_PASSWORD_RESET";
    public const string OwnerSessionsRevoked = "OWNER_SESSIONS_REVOKED";
    public const string UpdatePolicyChanged = "UPDATE_POLICY_CHANGED";
    public const string UpdateReported = "UPDATE_REPORTED";
    public const string WhitelistAdded = "GITHUB_WHITELIST_ADDED";
    public const string MaintenanceRun = "MAINTENANCE_RUN";
    public const string BackupCreated = "DATABASE_BACKUP_CREATED";
    public const string BackupRestored = "DATABASE_BACKUP_RESTORED";
    public const string BackupDownloaded = "DATABASE_BACKUP_DOWNLOADED";
    public const string BackupDeleted = "DATABASE_BACKUP_DELETED";
    public const string LicenseExtended = "LICENSE_EXTENDED";
    public const string LicenseNoteChanged = "LICENSE_NOTE_CHANGED";
    public const string LicenseBulkAction = "LICENSE_BULK_ACTION";
    public const string UserSessionsRevoked = "USER_SESSIONS_REVOKED";
    public const string UserPasswordReset = "USER_PASSWORD_RESET";
    public const string UserLicenseUnlinked = "USER_LICENSE_UNLINKED";
    public const string UserSuspended = "USER_SUSPENDED";
    public const string UserReactivated = "USER_REACTIVATED";
    public const string DeviceUnbound = "DEVICE_UNBOUND";
    public const string DeviceSessionsRevoked = "DEVICE_SESSIONS_REVOKED";
    public const string DeviceBindingBlocked = "DEVICE_BINDING_BLOCKED";
    public const string DeviceBindingUnblocked = "DEVICE_BINDING_UNBLOCKED";
    public const string StaffCreated = "STAFF_CREATED";
    public const string StaffUpdated = "STAFF_UPDATED";
    public const string StaffDeleted = "STAFF_DELETED";
    public const string StaffBlocked = "STAFF_BLOCKED";
    public const string StaffUnblocked = "STAFF_UNBLOCKED";
    public const string StaffPasswordReset = "STAFF_PASSWORD_RESET";
    public const string StaffSessionsRevoked = "STAFF_SESSIONS_REVOKED";
    public const string StaffLoginFailed = "STAFF_LOGIN_FAILED";
    public const string StaffLoginSucceeded = "STAFF_LOGIN_SUCCEEDED";
    public const string StaffPermissionDenied = "STAFF_PERMISSION_DENIED";
    public const string EmergencyActivated = "EMERGENCY_KILL_SWITCH_ACTIVATED";
    public const string EmergencyDeactivated = "EMERGENCY_KILL_SWITCH_DEACTIVATED";
    public const string MaintenanceChanged = "MAINTENANCE_MODE_CHANGED";
    public const string ModulesChanged = "MODULES_CHANGED";
    public const string SettingsChanged = "SETTINGS_CHANGED";
    public const string NotificationCreated = "NOTIFICATION_CREATED";
    public const string NotificationUpdated = "NOTIFICATION_UPDATED";
    public const string NotificationDeleted = "NOTIFICATION_DELETED";
    public const string OptimizationCreated = "OPTIMIZATION_CREATED";
    public const string OptimizationUpdated = "OPTIMIZATION_UPDATED";
    public const string OptimizationRetired = "OPTIMIZATION_RETIRED";
    public const string IncidentReviewed = "INCIDENT_REVIEWED";
    public const string IncidentNoteAdded = "INCIDENT_NOTE_ADDED";
    public const string IncidentDetected = "INCIDENT_DETECTED";
    public const string AdminNoteAdded = "ADMIN_NOTE_ADDED";
    public const string TwoFactorEnabled = "TWO_FACTOR_ENABLED";
    public const string TwoFactorDisabled = "TWO_FACTOR_DISABLED";
    public const string LoginDenied = "LOGIN_DENIED";
}

/// <summary>Categorías del registro de auditoría (se derivan de la acción cuando la fila no la guarda).</summary>
public static class AuditCategories
{
    public const string Authentication = "authentication";
    public const string Users = "users";
    public const string Licenses = "licenses";
    public const string Devices = "devices";
    public const string Staff = "staff";
    public const string Security = "security";
    public const string Updates = "updates";
    public const string Optimizations = "optimizations";
    public const string Server = "server";
    public const string Emergency = "emergency";
    public const string Configuration = "configuration";
    public const string Notifications = "notifications";
    public const string Backups = "backups";

    public static readonly string[] All =
        [Authentication, Users, Licenses, Devices, Staff, Security, Updates, Optimizations, Server, Emergency, Configuration, Notifications, Backups];

    public static string Of(string action, string? stored = null)
    {
        if (!string.IsNullOrWhiteSpace(stored)) return stored!.Trim().ToLowerInvariant();
        var value = action.ToUpperInvariant();
        if (value.Contains("EMERGENCY", StringComparison.Ordinal)) return Emergency;
        if (value.Contains("BACKUP", StringComparison.Ordinal) || value.Contains("MAINTENANCE", StringComparison.Ordinal)) return Backups;
        if (value.Contains("STAFF", StringComparison.Ordinal)) return Staff;
        if (value.Contains("INCIDENT", StringComparison.Ordinal) || value.Contains("TWO_FACTOR", StringComparison.Ordinal)
            || value.Contains("PERMISSION_DENIED", StringComparison.Ordinal)) return Security;
        if (value.Contains("LOGIN", StringComparison.Ordinal) || value.Contains("LOGOUT", StringComparison.Ordinal)
            || value.Contains("PASSWORD", StringComparison.Ordinal) || value.Contains("OWNER_SEED", StringComparison.Ordinal)
            || value.Contains("OWNER_BOOTSTRAP", StringComparison.Ordinal)) return Authentication;
        if (value.Contains("NOTIFICATION", StringComparison.Ordinal)) return Notifications;
        if (value.Contains("OPTIMIZATION", StringComparison.Ordinal)) return Optimizations;
        if (value.Contains("UPDATE", StringComparison.Ordinal) || value.Contains("WHITELIST", StringComparison.Ordinal)) return Updates;
        if (value.Contains("DEVICE", StringComparison.Ordinal)) return Devices;
        if (value.Contains("LICENSE", StringComparison.Ordinal) || value.Contains("KEY_", StringComparison.Ordinal)) return Licenses;
        if (value.Contains("USER", StringComparison.Ordinal)) return Users;
        if (value.Contains("MODULE", StringComparison.Ordinal) || value.Contains("SETTING", StringComparison.Ordinal)) return Configuration;
        return Server;
    }
}

/// <summary>Entrada enriquecida para el registro de auditoría del Owner Control Center.</summary>
public sealed record AuditWrite(
    string Action,
    string? Actor = null,
    string? Target = null,
    string? Detail = null,
    string? Ip = null,
    string? Category = null,
    string? Role = null,
    string? OldValue = null,
    string? NewValue = null,
    string? Result = null,
    string? Reason = null,
    string? RequestId = null);

public sealed record AuditQuery(
    string? Search = null,
    string? Category = null,
    string? Action = null,
    string? Actor = null,
    string? Result = null,
    DateTimeOffset? FromUtc = null,
    DateTimeOffset? ToUtc = null,
    int Page = 1,
    int PageSize = 50);

/// <summary>Escritura y lectura de <c>audit_log</c>. Nunca se registran tokens ni keys en claro.</summary>
public sealed class AuditRepository
{
    private const string RichColumns =
        "id, actor, action, target, created_utc, detail, ip, category, role, old_value, new_value, result, reason, request_id";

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

    /// <summary>Registro enriquecido con rol, categoría, valores anterior/nuevo, resultado, motivo y solicitud.</summary>
    public async Task WriteRichAsync(SqliteConnection? connection, SqliteTransaction? transaction, AuditWrite entry, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var sql =
            "INSERT INTO audit_log (actor, action, target, created_utc, detail, ip, category, role, old_value, new_value, result, reason, request_id) " +
            "VALUES ($actor, $action, $target, $now, $detail, $ip, $category, $role, $old, $new, $result, $reason, $request);";

        if (connection is not null)
        {
            await using var command = connection.Command(sql, transaction);
            BindRich(command, entry);
            await command.RunAsync(ct).ConfigureAwait(false);
            return;
        }

        await _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(sql);
            BindRich(command, entry);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);
    }

    public Task WriteRichAsync(AuditWrite entry, CancellationToken ct = default) =>
        WriteRichAsync(null, null, entry, ct);

    private void Bind(SqliteCommand command, string action, string? actor, string? target, string? detail, string? ip) =>
        command
            .Add("$actor", actor?.Truncate(120))
            .Add("$action", action)
            .Add("$target", target?.Truncate(200))
            .Add("$now", ServerClock.Now(_clock))
            .Add("$detail", detail?.Truncate(2000))
            .Add("$ip", ip?.Truncate(64));

    private void BindRich(SqliteCommand command, AuditWrite entry)
    {
        Bind(command, entry.Action, entry.Actor, entry.Target, entry.Detail, entry.Ip);
        command
            .Add("$category", AuditCategories.Of(entry.Action, entry.Category))
            .Add("$role", entry.Role?.Truncate(40))
            .Add("$old", entry.OldValue?.Truncate(500))
            .Add("$new", entry.NewValue?.Truncate(500))
            .Add("$result", (entry.Result ?? "success").Truncate(40))
            .Add("$reason", entry.Reason?.Truncate(500))
            .Add("$request", entry.RequestId?.Truncate(80));
    }

    public async Task<IReadOnlyList<AuditEntry>> GetForTargetAsync(string target, int limit, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                $"SELECT {RichColumns} FROM audit_log WHERE target = $target ORDER BY id DESC LIMIT $limit;")
                .Add("$target", target).Add("$limit", limit);
            return await ReadListAsync(command, token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

    /// <summary>True si existe algún registro con esa acción para el objetivo indicado.</summary>
    public Task<bool> HasActionForTargetAsync(string action, string target, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT EXISTS(SELECT 1 FROM audit_log WHERE action = $action AND target = $target);")
                .Add("$action", action).Add("$target", target);
            return await command.ScalarLongAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    public async Task<IReadOnlyList<AuditEntry>> ListAsync(int limit, string? action, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                $"SELECT {RichColumns} FROM audit_log " +
                "WHERE ($action = '' OR action = $action) ORDER BY id DESC LIMIT $limit;")
                .Add("$action", action?.Trim().ToUpperInvariant() ?? string.Empty)
                .Add("$limit", Math.Clamp(limit, 1, 1000));
            return await ReadListAsync(command, token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

    /// <summary>Búsqueda paginada con filtros para Logs &amp; Audit del Owner Control Center.</summary>
    public async Task<(IReadOnlyList<AuditEntry> Items, int Total)> SearchAsync(AuditQuery query, CancellationToken ct = default)
    {
        var page = Math.Max(1, query.Page);
        var pageSize = Math.Clamp(query.PageSize, 1, 200);
        var search = query.Search?.Trim() ?? string.Empty;
        var action = query.Action?.Trim().ToUpperInvariant() ?? string.Empty;
        var category = query.Category?.Trim().ToLowerInvariant() ?? string.Empty;
        var actor = query.Actor?.Trim() ?? string.Empty;
        var result = query.Result?.Trim().ToLowerInvariant() ?? string.Empty;
        var from = query.FromUtc is null ? string.Empty : TimeText.FormatUtc(query.FromUtc.Value);
        var to = query.ToUtc is null ? string.Empty : TimeText.FormatUtc(query.ToUtc.Value);

        return await _db.QueryAsync(async (conn, token) =>
        {
            const string where = """
                WHERE ($action = '' OR action = $action)
                  AND ($actor = '' OR actor LIKE '%' || $actor || '%')
                  AND ($result = '' OR COALESCE(result, 'success') = $result)
                  AND ($from = '' OR created_utc >= $from)
                  AND ($to = '' OR created_utc <= $to)
                  AND ($search = '' OR actor LIKE '%' || $search || '%' OR action LIKE '%' || $search || '%'
                       OR target LIKE '%' || $search || '%' OR detail LIKE '%' || $search || '%'
                       OR reason LIKE '%' || $search || '%' OR request_id LIKE '%' || $search || '%')
                """;

            if (category.Length > 0)
            {
                // Filtro por categoría derivada: se leen las filas filtradas por el resto y se pagina en memoria.
                await using var command = conn.Command($"SELECT {RichColumns} FROM audit_log {where} ORDER BY id DESC LIMIT 5000;");
                command.Add("$action", action).Add("$actor", actor).Add("$result", result)
                    .Add("$from", from).Add("$to", to).Add("$search", search);
                var all = await ReadListAsync(command, token).ConfigureAwait(false);
                var filtered = all.Where(entry => entry.Category == category).ToList();
                return ((IReadOnlyList<AuditEntry>)filtered.Skip((page - 1) * pageSize).Take(pageSize).ToList(), filtered.Count);
            }

            var totalSql = $"SELECT COUNT(*) FROM audit_log {where}";
            var count = (int)await conn.Command(totalSql)
                .Add("$action", action).Add("$actor", actor).Add("$result", result)
                .Add("$from", from).Add("$to", to).Add("$search", search)
                .ScalarLongAsync(token).ConfigureAwait(false);

            await using var select = conn.Command($"SELECT {RichColumns} FROM audit_log {where} ORDER BY id DESC LIMIT $limit OFFSET $offset;");
            select.Add("$action", action).Add("$actor", actor).Add("$result", result)
                .Add("$from", from).Add("$to", to).Add("$search", search)
                .Add("$limit", pageSize).Add("$offset", (page - 1) * pageSize);
            var items = await ReadListAsync(select, token).ConfigureAwait(false);
            return ((IReadOnlyList<AuditEntry>)items, count);
        }, ct).ConfigureAwait(false);
    }

    private static async Task<IReadOnlyList<AuditEntry>> ReadListAsync(SqliteCommand command, CancellationToken ct)
    {
        var list = new List<AuditEntry>();
        await using var reader = await command.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var action = reader.GetString(2);
            var storedCategory = reader.IsDBNull(7) ? null : reader.GetString(7);
            list.Add(new AuditEntry
            {
                Id = reader.GetInt64(0),
                Actor = reader.IsDBNull(1) ? null : reader.GetString(1),
                Action = action,
                Target = reader.IsDBNull(3) ? null : reader.GetString(3),
                CreatedUtc = TimeText.Parse(reader.GetString(4)) ?? DateTimeOffset.UnixEpoch,
                Detail = reader.IsDBNull(5) ? null : reader.GetString(5),
                Ip = reader.IsDBNull(6) ? null : reader.GetString(6),
                Category = AuditCategories.Of(action, storedCategory),
                Role = reader.IsDBNull(8) ? null : reader.GetString(8),
                OldValue = reader.IsDBNull(9) ? null : reader.GetString(9),
                NewValue = reader.IsDBNull(10) ? null : reader.GetString(10),
                Result = reader.IsDBNull(11) ? null : reader.GetString(11),
                Reason = reader.IsDBNull(12) ? null : reader.GetString(12),
                RequestId = reader.IsDBNull(13) ? null : reader.GetString(13)
            });
        }

        return list;
    }
}
