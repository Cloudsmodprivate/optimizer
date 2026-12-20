using System.Text.Json;
using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

public sealed record StaffRecord
{
    public required string Id { get; init; }
    public required string UserName { get; init; }
    public required string UserNameNorm { get; init; }
    public required byte[] PasswordHash { get; init; }
    public required byte[] PasswordSalt { get; init; }
    public int Iterations { get; init; }
    public IReadOnlyList<string> Permissions { get; init; } = [];
    public bool IsActive { get; init; } = true;
    public bool IsBlocked { get; init; }
    public int FailedAttempts { get; init; }
    public DateTimeOffset? LockoutUntil { get; init; }
    public required DateTimeOffset CreatedUtc { get; init; }
    public string? CreatedBy { get; init; }
    public DateTimeOffset? UpdatedAt { get; init; }
    public DateTimeOffset? LastSeenUtc { get; init; }
    public string? TotpSecret { get; init; }
    public bool TotpEnabled { get; init; }
}

public sealed record StaffSessionRecord
{
    public required string TokenHash { get; init; }
    public required string StaffId { get; init; }
    public required DateTimeOffset IssuedUtc { get; init; }
    public required DateTimeOffset ExpiresUtc { get; init; }
    public DateTimeOffset? LastSeenUtc { get; init; }
    public bool Revoked { get; init; }
}

public sealed record BackupRecord(
    string Id,
    string FileName,
    long SizeBytes,
    string Sha256,
    bool Encrypted,
    string Kind,
    string CreatedUtc,
    string? CreatedBy);

/// <summary>
/// Acceso a las tablas del Owner Control Center: estado del sistema, staff, sesiones de staff, códigos de
/// recuperación 2FA y metadatos de backups. SQL parametrizado en todas las consultas.
/// </summary>
public sealed class ControlCenterRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public ControlCenterRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    private string Now() => ServerClock.Now(_clock);

    // --- Estado del sistema ---------------------------------------------------------------------

    public Task<string?> GetSettingAsync(string key, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT value FROM system_settings WHERE key = $key;").Add("$key", key);
            return await command.ScalarStringAsync(token).ConfigureAwait(false);
        }, ct);

    public Task SetSettingAsync(string key, string value, string? actor, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO system_settings (key, value, updated_utc, updated_by) VALUES ($key, $value, $now, $actor) " +
                "ON CONFLICT(key) DO UPDATE SET value = excluded.value, updated_utc = excluded.updated_utc, updated_by = excluded.updated_by;")
                .Add("$key", key).Add("$value", value).Add("$now", Now()).Add("$actor", actor);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    // --- Staff ----------------------------------------------------------------------------------

    private const string StaffColumns =
        "id, username, username_norm, password_hash, password_salt, iterations, permissions, is_active, is_blocked, " +
        "failed_attempts, lockout_until, created_utc, created_by, updated_at, last_seen_utc, totp_secret, totp_enabled";

    private static StaffRecord MapStaff(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        UserName = reader.GetString(1),
        UserNameNorm = reader.GetString(2),
        PasswordHash = (byte[])reader.GetValue(3),
        PasswordSalt = (byte[])reader.GetValue(4),
        Iterations = (int)reader.GetInt64(5),
        Permissions = ParsePermissions(reader.IsDBNull(6) ? "[]" : reader.GetString(6)),
        IsActive = reader.GetInt64(7) == 1,
        IsBlocked = reader.GetInt64(8) == 1,
        FailedAttempts = (int)reader.GetInt64(9),
        LockoutUntil = reader.IsDBNull(10) ? null : TimeText.Parse(reader.GetString(10)),
        CreatedUtc = TimeText.Parse(reader.GetString(11)) ?? DateTimeOffset.UnixEpoch,
        CreatedBy = reader.IsDBNull(12) ? null : reader.GetString(12),
        UpdatedAt = reader.IsDBNull(13) ? null : TimeText.Parse(reader.GetString(13)),
        LastSeenUtc = reader.IsDBNull(14) ? null : TimeText.Parse(reader.GetString(14)),
        TotpSecret = reader.IsDBNull(15) ? null : reader.GetString(15),
        TotpEnabled = reader.GetInt64(16) == 1
    };

    public static IReadOnlyList<string> ParsePermissions(string json)
    {
        try
        {
            return JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return [];
        }
    }

    public static string SerializePermissions(IEnumerable<string> permissions) =>
        JsonSerializer.Serialize(permissions.Distinct(StringComparer.Ordinal).OrderBy(value => value, StringComparer.Ordinal).ToArray());

    public async Task<IReadOnlyList<StaffRecord>> ListStaffAsync(CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {StaffColumns} FROM staff ORDER BY created_utc DESC;");
            var list = new List<StaffRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapStaff(reader));
            return (IReadOnlyList<StaffRecord>)list;
        }, ct).ConfigureAwait(false);

    public Task<StaffRecord?> GetStaffByIdAsync(string id, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {StaffColumns} FROM staff WHERE id = $id;").Add("$id", id);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapStaff(reader) : null;
        }, ct);

    public Task<StaffRecord?> GetStaffByNormalizedNameAsync(string normalized, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {StaffColumns} FROM staff WHERE username_norm = $norm;").Add("$norm", normalized);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapStaff(reader) : null;
        }, ct);

    public Task InsertStaffAsync(StaffRecord staff, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO staff (id, username, username_norm, password_hash, password_salt, iterations, permissions, " +
                "is_active, is_blocked, failed_attempts, lockout_until, created_utc, created_by, updated_at, last_seen_utc, totp_secret, totp_enabled) " +
                "VALUES ($id, $username, $norm, $hash, $salt, $iterations, $permissions, $active, $blocked, 0, NULL, $created, $createdBy, $created, NULL, NULL, 0);")
                .Add("$id", staff.Id).Add("$username", staff.UserName).Add("$norm", staff.UserNameNorm)
                .Add("$hash", staff.PasswordHash).Add("$salt", staff.PasswordSalt).Add("$iterations", staff.Iterations)
                .Add("$permissions", SerializePermissions(staff.Permissions))
                .Add("$active", staff.IsActive ? 1 : 0).Add("$blocked", staff.IsBlocked ? 1 : 0)
                .Add("$created", TimeText.FormatUtc(staff.CreatedUtc)).Add("$createdBy", staff.CreatedBy);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateStaffSecurityAsync(string id, IReadOnlyList<string> permissions, bool isActive, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE staff SET permissions = $permissions, is_active = $active, updated_at = $now WHERE id = $id;")
                .Add("$permissions", SerializePermissions(permissions)).Add("$active", isActive ? 1 : 0)
                .Add("$now", Now()).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task SetStaffBlockedAsync(string id, bool blocked, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE staff SET is_blocked = $blocked, failed_attempts = 0, lockout_until = NULL, updated_at = $now WHERE id = $id;")
                .Add("$blocked", blocked ? 1 : 0).Add("$now", Now()).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task DeleteStaffAsync(string id, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            await using (var sessions = conn.Command("DELETE FROM staff_sessions WHERE staff_id = $id;", transaction).Add("$id", id))
                await sessions.RunAsync(token).ConfigureAwait(false);
            await using (var recovery = conn.Command(
                "DELETE FROM totp_recovery_codes WHERE subject_type = 'staff' AND subject_id = $id;", transaction).Add("$id", id))
                await recovery.RunAsync(token).ConfigureAwait(false);
            await using (var delete = conn.Command("DELETE FROM staff WHERE id = $id;", transaction).Add("$id", id))
                await delete.RunAsync(token).ConfigureAwait(false);
            return true;
        }, ct);

    public Task UpdateStaffPasswordAsync(string id, byte[] hash, byte[] salt, int iterations, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE staff SET password_hash = $hash, password_salt = $salt, iterations = $iterations, failed_attempts = 0, " +
                "lockout_until = NULL, updated_at = $now WHERE id = $id;")
                .Add("$hash", hash).Add("$salt", salt).Add("$iterations", iterations).Add("$now", Now()).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateStaffTotpAsync(string id, string? secret, bool enabled, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE staff SET totp_secret = $secret, totp_enabled = $enabled, updated_at = $now WHERE id = $id;")
                .Add("$secret", secret).Add("$enabled", enabled ? 1 : 0).Add("$now", Now()).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public async Task<int> RegisterStaffFailureAsync(string id, int maxAttempts, TimeSpan lockout, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        return await _db.QueryAsync(async (conn, token) =>
        {
            await using var read = conn.Command("SELECT failed_attempts FROM staff WHERE id = $id;").Add("$id", id);
            var current = (int)await read.ScalarLongAsync(token).ConfigureAwait(false);
            var next = current + 1;
            var locked = next >= maxAttempts;
            await using var update = conn.Command(
                "UPDATE staff SET failed_attempts = $attempts, lockout_until = $until, updated_at = $now WHERE id = $id;")
                .Add("$attempts", locked ? 0 : next).Add("$until", locked ? TimeText.FormatUtc(now + lockout) : null)
                .Add("$now", Now()).Add("$id", id);
            await update.RunAsync(token).ConfigureAwait(false);
            return next;
        }, ct).ConfigureAwait(false);
    }

    public Task ClearStaffFailuresAsync(string id, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE staff SET failed_attempts = 0, lockout_until = NULL, updated_at = $now WHERE id = $id;")
                .Add("$now", Now()).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task TouchStaffSeenAsync(string id, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE staff SET last_seen_utc = $now WHERE id = $id;")
                .Add("$now", Now()).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    // --- Sesiones de staff ----------------------------------------------------------------------

    public Task InsertStaffSessionAsync(string tokenHash, string staffId, DateTimeOffset expiresUtc, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            var now = Now();
            await using var command = conn.Command(
                "INSERT INTO staff_sessions (token_hash, staff_id, issued_utc, expires_utc, last_seen_utc, revoked) " +
                "VALUES ($hash, $staff, $now, $expires, $now, 0);")
                .Add("$hash", tokenHash).Add("$staff", staffId).Add("$now", now).Add("$expires", TimeText.FormatUtc(expiresUtc));
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<StaffSessionRecord?> GetStaffSessionAsync(string tokenHash, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT token_hash, staff_id, issued_utc, expires_utc, last_seen_utc, revoked FROM staff_sessions WHERE token_hash = $hash;")
                .Add("$hash", tokenHash);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return new StaffSessionRecord
            {
                TokenHash = reader.GetString(0),
                StaffId = reader.GetString(1),
                IssuedUtc = TimeText.Parse(reader.GetString(2)) ?? DateTimeOffset.UnixEpoch,
                ExpiresUtc = TimeText.Parse(reader.GetString(3)) ?? DateTimeOffset.UnixEpoch,
                LastSeenUtc = reader.IsDBNull(4) ? null : TimeText.Parse(reader.GetString(4)),
                Revoked = reader.GetInt64(5) == 1
            };
        }, ct);

    public Task RevokeStaffSessionAsync(string tokenHash, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE staff_sessions SET revoked = 1 WHERE token_hash = $hash;").Add("$hash", tokenHash);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task RevokeStaffSessionsAsync(string staffId, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE staff_sessions SET revoked = 1 WHERE staff_id = $staff;").Add("$staff", staffId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<int> RevokeStaffSessionsExceptAsync(string staffId, string keepTokenHash, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE staff_sessions SET revoked = 1 WHERE staff_id = $staff AND token_hash <> $keep AND revoked = 0;")
                .Add("$staff", staffId).Add("$keep", keepTokenHash);
            return await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<IReadOnlyList<StaffSessionRecord>> ListStaffSessionsAsync(string staffId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT token_hash, staff_id, issued_utc, expires_utc, last_seen_utc, revoked FROM staff_sessions " +
                "WHERE staff_id = $staff ORDER BY issued_utc DESC LIMIT 100;").Add("$staff", staffId);
            var list = new List<StaffSessionRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new StaffSessionRecord
                {
                    TokenHash = reader.GetString(0),
                    StaffId = reader.GetString(1),
                    IssuedUtc = TimeText.Parse(reader.GetString(2)) ?? DateTimeOffset.UnixEpoch,
                    ExpiresUtc = TimeText.Parse(reader.GetString(3)) ?? DateTimeOffset.UnixEpoch,
                    LastSeenUtc = reader.IsDBNull(4) ? null : TimeText.Parse(reader.GetString(4)),
                    Revoked = reader.GetInt64(5) == 1
                });
            }

            return (IReadOnlyList<StaffSessionRecord>)list;
        }, ct);

    // --- Códigos de recuperación 2FA -----------------------------------------------------------

    public Task ReplaceRecoveryCodesAsync(string subjectType, string subjectId, IReadOnlyCollection<string> codeHashes, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            await using (var delete = conn.Command(
                "DELETE FROM totp_recovery_codes WHERE subject_type = $type AND subject_id = $subject;", transaction)
                .Add("$type", subjectType).Add("$subject", subjectId))
                await delete.RunAsync(token).ConfigureAwait(false);

            var now = Now();
            foreach (var hash in codeHashes)
            {
                await using var insert = conn.Command(
                    "INSERT INTO totp_recovery_codes (id, subject_type, subject_id, code_hash, used_utc, created_utc) " +
                    "VALUES ($id, $type, $subject, $hash, NULL, $now);", transaction)
                    .Add("$id", Guid.NewGuid().ToString("D")).Add("$type", subjectType).Add("$subject", subjectId)
                    .Add("$hash", hash).Add("$now", now);
                await insert.RunAsync(token).ConfigureAwait(false);
            }

            return true;
        }, ct);

    public Task<bool> ConsumeRecoveryCodeAsync(string subjectType, string subjectId, string codeHash, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE totp_recovery_codes SET used_utc = $now WHERE subject_type = $type AND subject_id = $subject " +
                "AND code_hash = $hash AND used_utc IS NULL;")
                .Add("$now", Now()).Add("$type", subjectType).Add("$subject", subjectId).Add("$hash", codeHash);
            return await command.RunAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    public Task<int> CountUnusedRecoveryCodesAsync(string subjectType, string subjectId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT COUNT(*) FROM totp_recovery_codes WHERE subject_type = $type AND subject_id = $subject AND used_utc IS NULL;")
                .Add("$type", subjectType).Add("$subject", subjectId);
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct);

    // --- Backups --------------------------------------------------------------------------------

    public Task<IReadOnlyList<BackupRecord>> ListBackupsAsync(CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id, filename, size_bytes, sha256, encrypted, kind, created_utc, created_by FROM backups ORDER BY created_utc DESC LIMIT 200;");
            var list = new List<BackupRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new BackupRecord(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3),
                    reader.GetInt64(4) == 1, reader.GetString(5), reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7)));
            }

            return (IReadOnlyList<BackupRecord>)list;
        }, ct);

    public Task<BackupRecord?> GetBackupAsync(string id, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id, filename, size_bytes, sha256, encrypted, kind, created_utc, created_by FROM backups WHERE id = $id;")
                .Add("$id", id);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false)) return null;
            return new BackupRecord(reader.GetString(0), reader.GetString(1), reader.GetInt64(2), reader.GetString(3),
                reader.GetInt64(4) == 1, reader.GetString(5), reader.GetString(6), reader.IsDBNull(7) ? null : reader.GetString(7));
        }, ct);

    public Task InsertBackupAsync(BackupRecord backup, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO backups (id, filename, size_bytes, sha256, encrypted, kind, created_utc, created_by) " +
                "VALUES ($id, $file, $size, $sha, $encrypted, $kind, $created, $by);")
                .Add("$id", backup.Id).Add("$file", backup.FileName).Add("$size", backup.SizeBytes).Add("$sha", backup.Sha256)
                .Add("$encrypted", backup.Encrypted ? 1 : 0).Add("$kind", backup.Kind).Add("$created", backup.CreatedUtc).Add("$by", backup.CreatedBy);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task DeleteBackupAsync(string id, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("DELETE FROM backups WHERE id = $id;").Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
}
