using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

public static class LicenseStatus
{
    public const string Active = "ACTIVE";
    public const string Suspended = "SUSPENDED";
    public const string Revoked = "REVOKED";
    public const string Expired = "EXPIRED";

    public static bool IsKnown(string? status) =>
        status is Active or Suspended or Revoked or Expired;
}

public static class BindingStatus
{
    public const string Active = "ACTIVE";
    public const string Released = "RELEASED";
    public const string Blocked = "BLOCKED";
}

public sealed record LicenseRecord
{
    public required string Id { get; init; }
    public required string KeyHash { get; init; }
    public required string KeyMasked { get; init; }
    public required string Plan { get; init; }
    public int? DurationDays { get; init; }
    public DateTimeOffset? ExpiresUtc { get; init; }
    public int MaxDevices { get; init; }
    public required string Status { get; init; }
    public required DateTimeOffset IssuedUtc { get; init; }
    public string? IssuedBy { get; init; }
    public string? Note { get; init; }
    public string? LegacyKeyId { get; init; }
    public int BindingRev { get; init; }
    public bool ExpiresNotified { get; init; }

    /// <summary>Estado efectivo: una licencia activa con fecha pasada se considera EXPIRED sin escribir aún.</summary>
    public string EffectiveStatus(DateTimeOffset now) =>
        Status == LicenseStatus.Active && ExpiresUtc is { } expires && expires <= now ? LicenseStatus.Expired : Status;
}

public sealed record BindingRecord
{
    public required string Id { get; init; }
    public required string LicenseId { get; init; }
    public required string UserId { get; init; }
    public required string DeviceId { get; init; }
    public string? DeviceLabel { get; init; }
    public required string Status { get; init; }
    public required DateTimeOffset BoundUtc { get; init; }
    public DateTimeOffset? LastSeenUtc { get; init; }
}

public sealed record LicenseListRow(
    LicenseRecord License,
    string? UserId,
    string? UserName,
    string? DeviceId,
    int ActiveDevices);

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>Acceso a <c>licenses</c> y <c>license_bindings</c>.</summary>
public sealed class LicenseRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public LicenseRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    private const string Columns =
        "id, key_hash, key_masked, plan, duration_days, expires_utc, max_devices, status, issued_utc, issued_by, note, " +
        "legacy_key_id, binding_rev, expires_notified";

    public Task<LicenseRecord?> GetByIdAsync(string id, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default) =>
        ReadOneAsync(connection, transaction, "WHERE id = $value", id, ct);

    public Task<LicenseRecord?> GetByKeyHashAsync(string keyHash, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default) =>
        ReadOneAsync(connection, transaction, "WHERE key_hash = $value", keyHash, ct);

    public Task<LicenseRecord?> GetByLegacyKeyIdAsync(string legacyKeyId, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default) =>
        ReadOneAsync(connection, transaction, "WHERE legacy_key_id = $value", legacyKeyId, ct);

    private async Task<LicenseRecord?> ReadOneAsync(SqliteConnection? connection, SqliteTransaction? transaction, string where, string value, CancellationToken ct)
    {
        async Task<LicenseRecord?> Work(SqliteConnection conn, CancellationToken token)
        {
            await using var command = conn.Command($"SELECT {Columns} FROM licenses {where} LIMIT 1;", transaction).Add("$value", value);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? Map(reader) : null;
        }

        return connection is null
            ? await _db.QueryAsync(Work, ct).ConfigureAwait(false)
            : await Work(connection, ct).ConfigureAwait(false);
    }

    public sealed record NewLicense(
        string Id,
        string KeyHash,
        string KeyMasked,
        string Plan,
        int? DurationDays,
        DateTimeOffset? ExpiresUtc,
        int MaxDevices,
        string IssuedBy,
        string? Note,
        string? LegacyKeyId);

    /// <summary>Inserta una licencia dentro de la transacción del llamador.</summary>
    public async Task InsertAsync(SqliteConnection connection, SqliteTransaction transaction, NewLicense license, CancellationToken ct)
    {
        await using var command = connection.Command(
            "INSERT INTO licenses (id, key_hash, key_masked, plan, duration_days, expires_utc, max_devices, status, " +
            "issued_utc, issued_by, note, legacy_key_id, binding_rev, updated_at) VALUES " +
            "($id, $hash, $masked, $plan, $duration, $expires, $max, 'ACTIVE', $issued, $by, $note, $legacy, 0, $issued);",
            transaction)
            .Add("$id", license.Id)
            .Add("$hash", license.KeyHash)
            .Add("$masked", license.KeyMasked)
            .Add("$plan", license.Plan)
            .Add("$duration", license.DurationDays)
            .Add("$expires", TimeText.FormatUtc(license.ExpiresUtc))
            .Add("$max", license.MaxDevices)
            .Add("$issued", ServerClock.Now(_clock))
            .Add("$by", license.IssuedBy)
            .Add("$note", license.Note)
            .Add("$legacy", license.LegacyKeyId);
        await command.RunAsync(ct).ConfigureAwait(false);
    }

    public Task UpdateStatusAsync(string id, string status, CancellationToken ct = default) =>
        UpdateAsync(id, "status = $value, updated_at = $now", status, ct);

    public Task ExtendAsync(string id, DateTimeOffset? expiresUtc, int? durationDays, string? plan, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE licenses SET expires_utc = $expires, duration_days = COALESCE($duration, duration_days), " +
                "plan = COALESCE($plan, plan), expires_notified = 0, updated_at = $now WHERE id = $id;")
                .Add("$expires", TimeText.FormatUtc(expiresUtc))
                .Add("$duration", durationDays)
                .Add("$plan", plan)
                .Add("$now", ServerClock.Now(_clock))
                .Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateNoteAsync(string id, string? note, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE licenses SET note = $note, updated_at = $now WHERE id = $id;")
                .Add("$note", note).Add("$now", ServerClock.Now(_clock)).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task SetMaxDevicesAsync(string id, int maxDevices, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE licenses SET max_devices = $value, updated_at = $now WHERE id = $id;")
                .Add("$value", maxDevices).Add("$now", ServerClock.Now(_clock)).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task MarkExpiresNotifiedAsync(string id, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("UPDATE licenses SET expires_notified = 1 WHERE id = $id;").Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    private Task UpdateAsync(string id, string setClause, string value, CancellationToken ct) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"UPDATE licenses SET {setClause} WHERE id = $id;")
                .Add("$value", value).Add("$now", ServerClock.Now(_clock)).Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>
    /// Caduca en bloque las licencias activas con fecha vencida. Escribe en BD y deja constancia en auditoría.
    /// </summary>
    public async Task<int> ExpireDueAsync(CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var expired = await _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            var due = new List<string>();
            await using (var select = conn.Command(
                "SELECT id FROM licenses WHERE status = 'ACTIVE' AND expires_utc IS NOT NULL AND expires_utc <= $now;", transaction)
                .Add("$now", TimeText.FormatUtc(now)))
            await using (var reader = await select.ExecuteReaderAsync(token).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(token).ConfigureAwait(false)) due.Add(reader.GetString(0));
            }

            foreach (var id in due)
            {
                await using var update = conn.Command(
                    "UPDATE licenses SET status = 'EXPIRED', updated_at = $now WHERE id = $id;", transaction)
                    .Add("$now", TimeText.FormatUtc(now)).Add("$id", id);
                await update.RunAsync(token).ConfigureAwait(false);
            }

            return due;
        }, ct).ConfigureAwait(false);

        return expired.Count;
    }

    /// <summary>Uso del owner: lista con búsqueda por código (hash exacto o máscara) o usuario, paginada.</summary>
    public async Task<PagedResult<LicenseListRow>> ListAsync(string? search, string? status, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var term = search?.Trim() ?? string.Empty;
        var statusFilter = string.IsNullOrWhiteSpace(status) || status.Equals("ALL", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : status.Trim().ToUpperInvariant();

        return await _db.QueryAsync(async (conn, token) =>
        {
            // El filtro de estado usa el estado efectivo: una licencia ACTIVE con fecha vencida se lista
            // como EXPIRED sin esperar al barrido del owner.
            var where = """
                WHERE ($status = ''
                       OR ($status = 'EXPIRED' AND l.status = 'EXPIRED')
                       OR (l.status = $status AND NOT ($status = 'ACTIVE' AND l.expires_utc IS NOT NULL AND l.expires_utc <= $now)))
                  AND ($term = ''
                       OR l.key_masked LIKE '%' || $term || '%'
                       OR l.key_hash = $hash
                       OR EXISTS (SELECT 1 FROM license_bindings b JOIN users u ON u.id = b.user_id
                                  WHERE b.license_id = l.id AND u.username LIKE '%' || $term || '%'))
                """;
            var now = TimeText.FormatUtc(_clock.GetUtcNow());

            var total = (int)await conn.Command($"SELECT COUNT(*) FROM licenses l {where};")
                .Add("$status", statusFilter).Add("$term", term).Add("$hash", NormalizeHashSearch(term)).Add("$now", now)
                .ScalarLongAsync(token).ConfigureAwait(false);

            var rows = new List<LicenseListRow>();
            await using (var command = conn.Command($"""
                SELECT l.{Columns.Replace(", ", ", l.").Replace("l.id,", "id,")},
                       b.user_id, u.username, b.device_id,
                       (SELECT COUNT(*) FROM license_bindings ab WHERE ab.license_id = l.id AND ab.status = 'ACTIVE') AS active_devices
                FROM licenses l
                LEFT JOIN license_bindings b ON b.license_id = l.id AND b.status = 'ACTIVE'
                LEFT JOIN users u ON u.id = b.user_id
                {where}
                ORDER BY l.issued_utc DESC
                LIMIT $limit OFFSET $offset;
                """)
                .Add("$status", statusFilter).Add("$term", term).Add("$hash", NormalizeHashSearch(term)).Add("$now", now)
                .Add("$limit", pageSize).Add("$offset", (page - 1) * pageSize))
            await using (var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false))
            {
                while (await reader.ReadAsync(token).ConfigureAwait(false))
                {
                    rows.Add(new LicenseListRow(
                        Map(reader),
                        reader.IsDBNull(14) ? null : reader.GetString(14),
                        reader.IsDBNull(15) ? null : reader.GetString(15),
                        reader.IsDBNull(16) ? null : reader.GetString(16),
                        (int)reader.GetInt64(17)));
                }
            }

            return new PagedResult<LicenseListRow>(rows, page, pageSize, total);
        }, ct).ConfigureAwait(false);
    }

    /// <summary>Hashes de un lote para detectar duplicados antes de insertar.</summary>
    public async Task<HashSet<string>> ExistingHashesAsync(IReadOnlyCollection<string> hashes, CancellationToken ct = default)
    {
        var result = new HashSet<string>(StringComparer.Ordinal);
        if (hashes.Count == 0) return result;

        await _db.QueryAsync(async (conn, token) =>
        {
            var parameters = new List<string>();
            await using var command = conn.Command(string.Empty);
            var index = 0;
            foreach (var hash in hashes)
            {
                var name = "$h" + index.ToString(System.Globalization.CultureInfo.InvariantCulture);
                parameters.Add(name);
                command.Add(name, hash);
                index++;
            }

            command.CommandText = $"SELECT key_hash FROM licenses WHERE key_hash IN ({string.Join(',', parameters)});";
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) result.Add(reader.GetString(0));
            return 0;
        }, ct).ConfigureAwait(false);

        return result;
    }

    internal static string NormalizeHashSearch(string term) =>
        term.Length == 64 && term.All(char.IsAsciiHexDigit) ? term.ToUpperInvariant() : "\u0000";

    // --- Bindings -------------------------------------------------------------------------------

    public async Task<IReadOnlyList<BindingRecord>> GetBindingsAsync(string licenseId, bool onlyActive = false, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default)
    {
        async Task<IReadOnlyList<BindingRecord>> Work(SqliteConnection conn, CancellationToken token)
        {
            await using var command = conn.Command(
                "SELECT id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc FROM license_bindings " +
                "WHERE license_id = $id " + (onlyActive ? "AND status = 'ACTIVE' " : string.Empty) + "ORDER BY bound_utc DESC;",
                transaction).Add("$id", licenseId);
            var list = new List<BindingRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapBinding(reader));
            return list;
        }

        return connection is null
            ? await _db.QueryAsync(Work, ct).ConfigureAwait(false)
            : await Work(connection, ct).ConfigureAwait(false);
    }

    /// <summary>Binding activo de una licencia con un dispositivo concreto (incluye bloqueados).</summary>
    public async Task<BindingRecord?> GetBindingAsync(string licenseId, string deviceId, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default)
    {
        async Task<BindingRecord?> Work(SqliteConnection conn, CancellationToken token)
        {
            await using var command = conn.Command(
                "SELECT id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc FROM license_bindings " +
                "WHERE license_id = $license AND device_id = $device LIMIT 1;", transaction)
                .Add("$license", licenseId).Add("$device", deviceId);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapBinding(reader) : null;
        }

        return connection is null
            ? await _db.QueryAsync(Work, ct).ConfigureAwait(false)
            : await Work(connection, ct).ConfigureAwait(false);
    }

    public async Task<BindingRecord?> GetActiveBindingForUserAsync(string licenseId, string userId, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default)
    {
        async Task<BindingRecord?> Work(SqliteConnection conn, CancellationToken token)
        {
            await using var command = conn.Command(
                "SELECT id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc FROM license_bindings " +
                "WHERE license_id = $license AND user_id = $user AND status = 'ACTIVE' LIMIT 1;", transaction)
                .Add("$license", licenseId).Add("$user", userId);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapBinding(reader) : null;
        }

        return connection is null
            ? await _db.QueryAsync(Work, ct).ConfigureAwait(false)
            : await Work(connection, ct).ConfigureAwait(false);
    }

    /// <summary>Binding activo del dispositivo contra cualquier licencia (para no duplicar licencias por equipo).</summary>
    public async Task<IReadOnlyList<BindingRecord>> GetActiveBindingsForUserAsync(string userId, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT b.id, b.license_id, b.user_id, b.device_id, b.device_label, b.status, b.bound_utc, b.last_seen_utc " +
                "FROM license_bindings b JOIN licenses l ON l.id = b.license_id " +
                "WHERE b.user_id = $user AND b.status = 'ACTIVE' ORDER BY l.issued_utc DESC;").Add("$user", userId);
            var list = new List<BindingRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapBinding(reader));
            return (IReadOnlyList<BindingRecord>)list;
        }, ct).ConfigureAwait(false);

    public async Task<IReadOnlyList<BindingRecord>> GetActiveBindingsForDeviceAsync(string deviceId, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc FROM license_bindings " +
                "WHERE device_id = $device AND status = 'ACTIVE';").Add("$device", deviceId);
            var list = new List<BindingRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapBinding(reader));
            return (IReadOnlyList<BindingRecord>)list;
        }, ct).ConfigureAwait(false);

    public async Task<int> CountActiveDevicesAsync(string licenseId, SqliteConnection? connection = null, SqliteTransaction? transaction = null, CancellationToken ct = default)
    {
        async Task<int> Work(SqliteConnection conn, CancellationToken token)
        {
            await using var command = conn.Command(
                "SELECT COUNT(*) FROM license_bindings WHERE license_id = $id AND status = 'ACTIVE';", transaction)
                .Add("$id", licenseId);
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }

        return connection is null
            ? await _db.QueryAsync(Work, ct).ConfigureAwait(false)
            : await Work(connection, ct).ConfigureAwait(false);
    }

    public async Task InsertBindingAsync(SqliteConnection connection, SqliteTransaction transaction, BindingRecord binding, CancellationToken ct)
    {
        await using var command = connection.Command(
            "INSERT INTO license_bindings (id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc) " +
            "VALUES ($id, $license, $user, $device, $label, $status, $bound, $seen);", transaction)
            .Add("$id", binding.Id)
            .Add("$license", binding.LicenseId)
            .Add("$user", binding.UserId)
            .Add("$device", binding.DeviceId)
            .Add("$label", binding.DeviceLabel)
            .Add("$status", binding.Status)
            .Add("$bound", TimeText.FormatUtc(binding.BoundUtc))
            .Add("$seen", TimeText.FormatUtc(binding.LastSeenUtc ?? binding.BoundUtc));
        await command.RunAsync(ct).ConfigureAwait(false);
    }

    /// <summary>Reactiva un binding liberado y sube la revisión de la licencia (invalida sesiones de ese equipo).</summary>
    public async Task RebindAsync(SqliteConnection connection, SqliteTransaction transaction, BindingRecord existing, string userId, string? label, CancellationToken ct)
    {
        var now = TimeText.FormatUtc(_clock.GetUtcNow());
        await using var command = connection.Command(
            "UPDATE license_bindings SET status = 'ACTIVE', user_id = $user, device_label = $label, bound_utc = $now, last_seen_utc = $now " +
            "WHERE id = $id;", transaction)
            .Add("$user", userId).Add("$label", label).Add("$now", now).Add("$id", existing.Id);
        await command.RunAsync(ct).ConfigureAwait(false);
        await BumpRevisionAsync(connection, transaction, existing.LicenseId, ct).ConfigureAwait(false);
    }

    /// <summary>Reasigna un vínculo manual del owner (<c>owner:xxxx</c>) al equipo real que reclama la key.</summary>
    public async Task ChangeBindingDeviceAsync(SqliteConnection connection, SqliteTransaction transaction,
        BindingRecord existing, string deviceId, string? label, CancellationToken ct)
    {
        var now = TimeText.FormatUtc(_clock.GetUtcNow());
        await using var command = connection.Command(
            "UPDATE license_bindings SET device_id = $device, device_label = COALESCE($label, device_label), " +
            "status = 'ACTIVE', bound_utc = $now, last_seen_utc = $now WHERE id = $id;", transaction)
            .Add("$device", deviceId).Add("$label", label).Add("$now", now).Add("$id", existing.Id);
        await command.RunAsync(ct).ConfigureAwait(false);
        await BumpRevisionAsync(connection, transaction, existing.LicenseId, ct).ConfigureAwait(false);
    }

    public async Task TouchBindingAsync(SqliteConnection connection, SqliteTransaction? transaction, string bindingId, CancellationToken ct)
    {
        await using var command = connection.Command(
            "UPDATE license_bindings SET last_seen_utc = $now WHERE id = $id;" + string.Empty, transaction)
            .Add("$now", ServerClock.Now(_clock)).Add("$id", bindingId);
        await command.RunAsync(ct).ConfigureAwait(false);
    }

    public Task ReleaseAsync(string licenseId, string userId, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            var now = ServerClock.Now(_clock);
            await using (var update = conn.Command(
                "UPDATE license_bindings SET status = 'RELEASED' WHERE license_id = $license AND user_id = $user AND status = 'ACTIVE';", transaction)
                .Add("$license", licenseId).Add("$user", userId))
            {
                await update.RunAsync(token).ConfigureAwait(false);
            }

            await RevokeSessionsAsync(conn, transaction, licenseId, userId, token).ConfigureAwait(false);
            await BumpRevisionAsync(conn, transaction, licenseId, token).ConfigureAwait(false);
            _ = now;
            return true;
        }, ct);

    public Task ReleaseByDeviceAsync(string licenseId, string deviceId, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            await using (var update = conn.Command(
                "UPDATE license_bindings SET status = 'RELEASED' WHERE license_id = $license AND device_id = $device AND status = 'ACTIVE';", transaction)
                .Add("$license", licenseId).Add("$device", deviceId))
            {
                await update.RunAsync(token).ConfigureAwait(false);
            }

            await using (var revoke = conn.Command(
                "UPDATE sessions SET revoked = 1 WHERE license_id = $license AND device_id = $device;", transaction)
                .Add("$license", licenseId).Add("$device", deviceId))
            {
                await revoke.RunAsync(token).ConfigureAwait(false);
            }

            await BumpRevisionAsync(conn, transaction, licenseId, token).ConfigureAwait(false);
            return true;
        }, ct);

    /// <summary>Libera todos los bindings de una licencia (owner: «desvincular»).</summary>
    public Task<int> ReleaseAllAsync(string licenseId, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            int released;
            await using (var update = conn.Command(
                "UPDATE license_bindings SET status = 'RELEASED' WHERE license_id = $license AND status = 'ACTIVE';", transaction)
                .Add("$license", licenseId))
            {
                released = await update.RunAsync(token).ConfigureAwait(false);
            }

            await using (var revoke = conn.Command("UPDATE sessions SET revoked = 1 WHERE license_id = $license;", transaction)
                .Add("$license", licenseId))
            {
                await revoke.RunAsync(token).ConfigureAwait(false);
            }

            await BumpRevisionAsync(conn, transaction, licenseId, token).ConfigureAwait(false);
            return released;
        }, ct);

    private static async Task RevokeSessionsAsync(SqliteConnection conn, SqliteTransaction transaction, string licenseId, string userId, CancellationToken ct)
    {
        await using var revoke = conn.Command(
            "UPDATE sessions SET revoked = 1 WHERE license_id = $license AND user_id = $user;", transaction)
            .Add("$license", licenseId).Add("$user", userId);
        await revoke.RunAsync(ct).ConfigureAwait(false);
    }

    private async Task BumpRevisionAsync(SqliteConnection conn, SqliteTransaction transaction, string licenseId, CancellationToken ct)
    {
        await using var command = conn.Command(
            "UPDATE licenses SET binding_rev = binding_rev + 1, updated_at = $now WHERE id = $id;", transaction)
            .Add("$now", ServerClock.Now(_clock)).Add("$id", licenseId);
        await command.RunAsync(ct).ConfigureAwait(false);
    }

    // --- Sesiones (viven aquí para mantener un único repo de licencias) --------------------------

    public Task<int> CountSessionsAsync(string licenseId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT COUNT(*) FROM sessions WHERE license_id = $license;").Add("$license", licenseId);
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct);

    public async Task InvalidateSessionsAsync(string licenseId, string? userId, CancellationToken ct = default) =>
        await _db.ExecuteAsync(async (conn, token) =>
        {
            var sql = userId is null
                ? "UPDATE sessions SET revoked = 1 WHERE license_id = $license;"
                : "UPDATE sessions SET revoked = 1 WHERE license_id = $license AND user_id = $user;";
            await using var command = conn.Command(sql).Add("$license", licenseId).Add("$user", userId);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

    internal static LicenseRecord Map(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        KeyHash = reader.GetString(1),
        KeyMasked = reader.GetString(2),
        Plan = reader.GetString(3),
        DurationDays = reader.IsDBNull(4) ? null : (int)reader.GetInt64(4),
        ExpiresUtc = reader.IsDBNull(5) ? null : TimeText.Parse(reader.GetString(5)),
        MaxDevices = (int)reader.GetInt64(6),
        Status = reader.GetString(7),
        IssuedUtc = TimeText.Parse(reader.GetString(8)) ?? DateTimeOffset.UnixEpoch,
        IssuedBy = reader.IsDBNull(9) ? null : reader.GetString(9),
        Note = reader.IsDBNull(10) ? null : reader.GetString(10),
        LegacyKeyId = reader.IsDBNull(11) ? null : reader.GetString(11),
        BindingRev = (int)reader.GetInt64(12),
        ExpiresNotified = !reader.IsDBNull(13) && reader.GetInt64(13) == 1
    };

    private static BindingRecord MapBinding(SqliteDataReader reader) => new()
    {
        Id = reader.GetString(0),
        LicenseId = reader.GetString(1),
        UserId = reader.GetString(2),
        DeviceId = reader.GetString(3),
        DeviceLabel = reader.IsDBNull(4) ? null : reader.GetString(4),
        Status = reader.GetString(5),
        BoundUtc = TimeText.Parse(reader.GetString(6)) ?? DateTimeOffset.UnixEpoch,
        LastSeenUtc = reader.IsDBNull(7) ? null : TimeText.Parse(reader.GetString(7))
    };
}
