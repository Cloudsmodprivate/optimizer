using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

public sealed record NotificationRecord(
    string Id,
    string Title,
    string Body,
    string Priority,
    string Audience,
    string? TargetUserId,
    string Status,
    string CreatedUtc,
    string? CreatedBy,
    string? UpdatedAt,
    string? PublishUtc,
    string? ExpiresUtc);

public sealed record OptimizationRecord(
    string Id,
    string Name,
    string Description,
    string Category,
    string Compatibility,
    string Risk,
    string Status,
    string Version,
    string? Requirements,
    string? ApplyMethod,
    string? RestoreMethod,
    string CreatedUtc,
    string? UpdatedAt,
    string? UpdatedBy,
    int UsageCount,
    int SuccessCount,
    int RollbackCount,
    int ErrorCount);

public sealed record IncidentRecord(
    string Id,
    string Kind,
    string Severity,
    string? Source,
    string? UserId,
    string? Username,
    string? DeviceId,
    string? Ip,
    string Detail,
    string Status,
    string? Notes,
    string CreatedUtc,
    string? UpdatedAt,
    string? ReviewedBy,
    string? ReviewedUtc);

public sealed record AdminNoteRecord(string Id, string TargetType, string TargetId, string Note, string? CreatedBy, string CreatedUtc);

/// <summary>Notificaciones, optimizaciones, incidentes de seguridad y notas administrativas.</summary>
public sealed class ContentRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public ContentRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    private string Now() => ServerClock.Now(_clock);

    // --- Notificaciones -------------------------------------------------------------------------

    private const string NotificationColumns =
        "id, title, body, priority, audience, target_user_id, status, created_utc, created_by, updated_at, publish_utc, expires_utc";

    private static NotificationRecord MapNotification(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5), reader.GetString(6), reader.GetString(7),
        reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.IsDBNull(10) ? null : reader.GetString(10), reader.IsDBNull(11) ? null : reader.GetString(11));

    public Task<IReadOnlyList<NotificationRecord>> ListNotificationsAsync(string? search, string? status, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                $"SELECT {NotificationColumns} FROM notifications " +
                "WHERE ($status = '' OR status = $status) " +
                "AND ($search = '' OR title LIKE '%' || $search || '%' OR body LIKE '%' || $search || '%') " +
                "ORDER BY created_utc DESC LIMIT 500;")
                .Add("$status", status?.Trim().ToLowerInvariant() ?? string.Empty)
                .Add("$search", search?.Trim() ?? string.Empty);
            var list = new List<NotificationRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapNotification(reader));
            return (IReadOnlyList<NotificationRecord>)list;
        }, ct);

    public Task<NotificationRecord?> GetNotificationAsync(string id, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {NotificationColumns} FROM notifications WHERE id = $id;").Add("$id", id);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapNotification(reader) : null;
        }, ct);

    public Task InsertNotificationAsync(NotificationRecord item, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO notifications (id, title, body, priority, audience, target_user_id, status, created_utc, created_by, updated_at, publish_utc, expires_utc) " +
                "VALUES ($id, $title, $body, $priority, $audience, $target, $status, $created, $by, $updated, $publish, $expires);")
                .Add("$id", item.Id).Add("$title", item.Title).Add("$body", item.Body).Add("$priority", item.Priority)
                .Add("$audience", item.Audience).Add("$target", item.TargetUserId).Add("$status", item.Status)
                .Add("$created", item.CreatedUtc).Add("$by", item.CreatedBy).Add("$updated", item.UpdatedAt)
                .Add("$publish", item.PublishUtc).Add("$expires", item.ExpiresUtc);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateNotificationAsync(NotificationRecord item, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE notifications SET title = $title, body = $body, priority = $priority, audience = $audience, " +
                "target_user_id = $target, status = $status, updated_at = $updated, publish_utc = $publish, expires_utc = $expires WHERE id = $id;")
                .Add("$id", item.Id).Add("$title", item.Title).Add("$body", item.Body).Add("$priority", item.Priority)
                .Add("$audience", item.Audience).Add("$target", item.TargetUserId).Add("$status", item.Status)
                .Add("$updated", item.UpdatedAt).Add("$publish", item.PublishUtc).Add("$expires", item.ExpiresUtc);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task DeleteNotificationAsync(string id, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("DELETE FROM notifications WHERE id = $id;").Add("$id", id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>Notificaciones activas y vigentes para el cliente (todas o dirigidas al usuario).</summary>
    public Task<IReadOnlyList<NotificationRecord>> ListActiveForUserAsync(string userId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            var now = Now();
            await using var command = conn.Command(
                $"SELECT {NotificationColumns} FROM notifications WHERE status = 'active' " +
                "AND (publish_utc IS NULL OR publish_utc <= $now) AND (expires_utc IS NULL OR expires_utc > $now) " +
                "AND (audience = 'all' OR (audience = 'user' AND target_user_id = $user)) " +
                "ORDER BY CASE priority WHEN 'critical' THEN 0 WHEN 'warning' THEN 1 ELSE 2 END, created_utc DESC LIMIT 20;")
                .Add("$now", now).Add("$user", userId);
            var list = new List<NotificationRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapNotification(reader));
            return (IReadOnlyList<NotificationRecord>)list;
        }, ct);

    /// <summary>Pasa a ACTIVE las programadas cuya hora llegó y a EXPIRED las vencidas.</summary>
    public async Task<(int Published, int Expired)> SweepNotificationsAsync(CancellationToken ct = default)
    {
        var now = Now();
        return await _db.QueryAsync(async (conn, token) =>
        {
            var published = await conn.Command(
                "UPDATE notifications SET status = 'active' WHERE status = 'scheduled' AND publish_utc IS NOT NULL AND publish_utc <= $now;")
                .Add("$now", now).RunAsync(token).ConfigureAwait(false);
            var expired = await conn.Command(
                "UPDATE notifications SET status = 'expired' WHERE status IN ('active', 'scheduled') AND expires_utc IS NOT NULL AND expires_utc <= $now;")
                .Add("$now", now).RunAsync(token).ConfigureAwait(false);
            return (published, expired);
        }, ct).ConfigureAwait(false);
    }

    // --- Optimizaciones -------------------------------------------------------------------------

    private const string OptimizationColumns =
        "id, name, description, category, compatibility, risk, status, version, requirements, apply_method, restore_method, " +
        "created_utc, updated_utc, updated_by, usage_count, success_count, rollback_count, error_count";

    private static OptimizationRecord MapOptimization(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3), reader.GetString(4),
        reader.GetString(5), reader.GetString(6), reader.GetString(7),
        reader.IsDBNull(8) ? null : reader.GetString(8), reader.IsDBNull(9) ? null : reader.GetString(9),
        reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetString(11),
        reader.IsDBNull(12) ? null : reader.GetString(12), reader.IsDBNull(13) ? null : reader.GetString(13),
        (int)reader.GetInt64(14), (int)reader.GetInt64(15), (int)reader.GetInt64(16), (int)reader.GetInt64(17));

    public async Task<(IReadOnlyList<OptimizationRecord> Items, int Total)> ListOptimizationsAsync(
        string? search, string? status, string? category, string? risk, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 500);
        var term = search?.Trim() ?? string.Empty;
        var statusFilter = status?.Trim().ToLowerInvariant() ?? string.Empty;
        var categoryFilter = category?.Trim() ?? string.Empty;
        var riskFilter = risk?.Trim() ?? string.Empty;

        return await _db.QueryAsync(async (conn, token) =>
        {
            const string where = """
                WHERE ($search = '' OR id LIKE '%' || $search || '%' OR name LIKE '%' || $search || '%'
                       OR description LIKE '%' || $search || '%' OR category LIKE '%' || $search || '%')
                  AND ($status = '' OR lower(status) = $status)
                  AND ($category = '' OR category = $category)
                  AND ($risk = '' OR risk = $risk)
                """;
            var total = (int)await conn.Command($"SELECT COUNT(*) FROM optimizations {where};")
                .Add("$search", term).Add("$status", statusFilter).Add("$category", categoryFilter).Add("$risk", riskFilter)
                .ScalarLongAsync(token).ConfigureAwait(false);

            await using var command = conn.Command(
                $"SELECT {OptimizationColumns} FROM optimizations {where} ORDER BY category, name LIMIT $limit OFFSET $offset;");
            command.Add("$search", term).Add("$status", statusFilter).Add("$category", categoryFilter).Add("$risk", riskFilter)
                .Add("$limit", pageSize).Add("$offset", (page - 1) * pageSize);
            var list = new List<OptimizationRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapOptimization(reader));
            return ((IReadOnlyList<OptimizationRecord>)list, total);
        }, ct).ConfigureAwait(false);
    }

    public Task<OptimizationRecord?> GetOptimizationAsync(string id, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {OptimizationColumns} FROM optimizations WHERE id = $id;").Add("$id", id);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapOptimization(reader) : null;
        }, ct);

    public Task InsertOptimizationAsync(OptimizationRecord item, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO optimizations (id, name, description, category, compatibility, risk, status, version, requirements, " +
                "apply_method, restore_method, created_utc, updated_utc, updated_by) " +
                "VALUES ($id, $name, $description, $category, $compatibility, $risk, $status, $version, $requirements, $apply, $restore, $created, $updated, $by);")
                .Add("$id", item.Id).Add("$name", item.Name).Add("$description", item.Description).Add("$category", item.Category)
                .Add("$compatibility", item.Compatibility).Add("$risk", item.Risk).Add("$status", item.Status)
                .Add("$version", item.Version).Add("$requirements", item.Requirements).Add("$apply", item.ApplyMethod)
                .Add("$restore", item.RestoreMethod).Add("$created", item.CreatedUtc).Add("$updated", item.UpdatedAt).Add("$by", item.UpdatedBy);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateOptimizationAsync(OptimizationRecord item, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE optimizations SET name = $name, description = $description, category = $category, compatibility = $compatibility, " +
                "risk = $risk, status = $status, version = $version, requirements = $requirements, apply_method = $apply, " +
                "restore_method = $restore, updated_utc = $updated, updated_by = $by WHERE id = $id;")
                .Add("$id", item.Id).Add("$name", item.Name).Add("$description", item.Description).Add("$category", item.Category)
                .Add("$compatibility", item.Compatibility).Add("$risk", item.Risk).Add("$status", item.Status)
                .Add("$version", item.Version).Add("$requirements", item.Requirements).Add("$apply", item.ApplyMethod)
                .Add("$restore", item.RestoreMethod).Add("$updated", item.UpdatedAt).Add("$by", item.UpdatedBy);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task<int> SetOptimizationStatusAsync(string id, string status, string? actor, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE optimizations SET status = $status, updated_utc = $now, updated_by = $by WHERE id = $id;")
                .Add("$status", status).Add("$now", Now()).Add("$by", actor).Add("$id", id);
            return await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    /// <summary>Suma uso y resultado real reportado por el cliente (success | error | rollback).</summary>
    public Task<bool> RecordOptimizationUsageAsync(string id, string outcome, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            var normalized = outcome.Trim().ToLowerInvariant();
            var column = normalized switch
            {
                "success" => "success_count = success_count + 1",
                "rollback" => "rollback_count = rollback_count + 1",
                "error" => "error_count = error_count + 1",
                _ => string.Empty
            };
            if (column.Length == 0) return false;

            await using var command = conn.Command(
                $"UPDATE optimizations SET usage_count = usage_count + 1, {column} WHERE id = $id;").Add("$id", id);
            return await command.RunAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    /// <summary>Inserta el catálogo base sin pisar cambios que el owner ya haya hecho.</summary>
    public Task<int> SeedOptimizationsAsync(IEnumerable<(string Id, string Name, string Description, string Category, string Compatibility, string Risk)> items, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            var inserted = 0;
            var now = Now();
            foreach (var item in items)
            {
                await using var command = conn.Command(
                    "INSERT OR IGNORE INTO optimizations (id, name, description, category, compatibility, risk, status, version, created_utc, updated_by) " +
                    "VALUES ($id, $name, $description, $category, $compatibility, $risk, 'active', '1.0', $created, 'catalogo');", transaction)
                    .Add("$id", item.Id).Add("$name", item.Name).Add("$description", item.Description).Add("$category", item.Category)
                    .Add("$compatibility", item.Compatibility).Add("$risk", item.Risk).Add("$created", now);
                inserted += await command.RunAsync(token).ConfigureAwait(false);
            }

            return inserted;
        }, ct);

    public Task<IReadOnlyList<string>> ListDisabledOptimizationIdsAsync(CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT id FROM optimizations WHERE status <> 'active' ORDER BY id;");
            var list = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(reader.GetString(0));
            return (IReadOnlyList<string>)list;
        }, ct);

    public Task<IReadOnlyList<string>> ListOptimizationCategoriesAsync(CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT DISTINCT category FROM optimizations ORDER BY category;");
            var list = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(reader.GetString(0));
            return (IReadOnlyList<string>)list;
        }, ct);

    // --- Incidentes de seguridad ----------------------------------------------------------------

    private const string IncidentColumns =
        "id, kind, severity, source, user_id, username, device_id, ip, detail, status, notes, created_utc, updated_utc, reviewed_by, reviewed_utc";

    private static IncidentRecord MapIncident(SqliteDataReader reader) => new(
        reader.GetString(0), reader.GetString(1), reader.GetString(2),
        reader.IsDBNull(3) ? null : reader.GetString(3), reader.IsDBNull(4) ? null : reader.GetString(4),
        reader.IsDBNull(5) ? null : reader.GetString(5), reader.IsDBNull(6) ? null : reader.GetString(6),
        reader.IsDBNull(7) ? null : reader.GetString(7), reader.GetString(8), reader.GetString(9),
        reader.IsDBNull(10) ? null : reader.GetString(10), reader.GetString(11),
        reader.IsDBNull(12) ? null : reader.GetString(12), reader.IsDBNull(13) ? null : reader.GetString(13),
        reader.IsDBNull(14) ? null : reader.GetString(14));

    public async Task<(IReadOnlyList<IncidentRecord> Items, int Total)> ListIncidentsAsync(
        string? severity, string? status, string? search, int page, int pageSize, CancellationToken ct = default)
    {
        page = Math.Max(1, page);
        pageSize = Math.Clamp(pageSize, 1, 200);
        var severityFilter = severity?.Trim().ToLowerInvariant() ?? string.Empty;
        var statusFilter = status?.Trim().ToLowerInvariant() ?? string.Empty;
        var term = search?.Trim() ?? string.Empty;

        return await _db.QueryAsync(async (conn, token) =>
        {
            const string where = """
                WHERE ($severity = '' OR lower(severity) = $severity)
                  AND ($status = '' OR lower(status) = $status)
                  AND ($search = '' OR kind LIKE '%' || $search || '%' OR username LIKE '%' || $search || '%'
                       OR detail LIKE '%' || $search || '%' OR ip LIKE '%' || $search || '%')
                """;
            var total = (int)await conn.Command($"SELECT COUNT(*) FROM security_incidents {where};")
                .Add("$severity", severityFilter).Add("$status", statusFilter).Add("$search", term)
                .ScalarLongAsync(token).ConfigureAwait(false);
            await using var command = conn.Command(
                $"SELECT {IncidentColumns} FROM security_incidents {where} ORDER BY created_utc DESC, id DESC LIMIT $limit OFFSET $offset;");
            command.Add("$severity", severityFilter).Add("$status", statusFilter).Add("$search", term)
                .Add("$limit", pageSize).Add("$offset", (page - 1) * pageSize);
            var list = new List<IncidentRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(MapIncident(reader));
            return ((IReadOnlyList<IncidentRecord>)list, total);
        }, ct).ConfigureAwait(false);
    }

    public Task<IncidentRecord?> GetIncidentAsync(string id, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command($"SELECT {IncidentColumns} FROM security_incidents WHERE id = $id;").Add("$id", id);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            return await reader.ReadAsync(token).ConfigureAwait(false) ? MapIncident(reader) : null;
        }, ct);

    public Task InsertIncidentAsync(IncidentRecord item, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO security_incidents (id, kind, severity, source, user_id, username, device_id, ip, detail, status, notes, created_utc, updated_utc, reviewed_by, reviewed_utc) " +
                "VALUES ($id, $kind, $severity, $source, $user, $username, $device, $ip, $detail, $status, $notes, $created, $updated, $reviewedBy, $reviewed);")
                .Add("$id", item.Id).Add("$kind", item.Kind).Add("$severity", item.Severity).Add("$source", item.Source)
                .Add("$user", item.UserId).Add("$username", item.Username).Add("$device", item.DeviceId).Add("$ip", item.Ip)
                .Add("$detail", item.Detail).Add("$status", item.Status).Add("$notes", item.Notes)
                .Add("$created", item.CreatedUtc).Add("$updated", item.UpdatedAt).Add("$reviewedBy", item.ReviewedBy)
                .Add("$reviewed", item.ReviewedUtc);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public Task UpdateIncidentAsync(IncidentRecord item, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE security_incidents SET status = $status, notes = $notes, updated_utc = $updated, reviewed_by = $reviewedBy, reviewed_utc = $reviewed WHERE id = $id;")
                .Add("$id", item.Id).Add("$status", item.Status).Add("$notes", item.Notes).Add("$updated", item.UpdatedAt)
                .Add("$reviewedBy", item.ReviewedBy).Add("$reviewed", item.ReviewedUtc);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public async Task<List<(string Kind, string Severity, int Count)>> CountIncidentsByKindAsync(CancellationToken ct = default)
    {
        var rows = await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT kind, severity, COUNT(*) FROM security_incidents GROUP BY kind, severity ORDER BY COUNT(*) DESC;");
            var list = new List<(string, string, int)>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
                list.Add((reader.GetString(0), reader.GetString(1), (int)reader.GetInt64(2)));
            return list;
        }, ct).ConfigureAwait(false);
        return rows;
    }

    public Task<int> CountIncidentsAsync(string? status, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT COUNT(*) FROM security_incidents WHERE ($status = '' OR lower(status) = $status);")
                .Add("$status", status?.Trim().ToLowerInvariant() ?? string.Empty);
            return (int)await command.ScalarLongAsync(token).ConfigureAwait(false);
        }, ct);

    // --- Notas administrativas ------------------------------------------------------------------

    public Task<IReadOnlyList<AdminNoteRecord>> ListNotesAsync(string targetType, string targetId, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id, target_type, target_id, note, created_by, created_utc FROM admin_notes " +
                "WHERE target_type = $type AND target_id = $target ORDER BY created_utc DESC, id DESC LIMIT 200;")
                .Add("$type", targetType).Add("$target", targetId);
            var list = new List<AdminNoteRecord>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new AdminNoteRecord(reader.GetString(0), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4), reader.GetString(5)));
            }

            return (IReadOnlyList<AdminNoteRecord>)list;
        }, ct);

    public Task InsertNoteAsync(AdminNoteRecord note, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO admin_notes (id, target_type, target_id, note, created_by, created_utc) VALUES ($id, $type, $target, $note, $by, $created);")
                .Add("$id", note.Id).Add("$type", note.TargetType).Add("$target", note.TargetId).Add("$note", note.Note)
                .Add("$by", note.CreatedBy).Add("$created", note.CreatedUtc);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
}
