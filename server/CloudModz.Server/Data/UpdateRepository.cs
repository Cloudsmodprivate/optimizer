using System.Globalization;
using System.Text.Json;
using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

/// <summary>Política global de actualizaciones (fila única <c>update_policy.id = 1</c>).</summary>
public sealed class UpdatePolicy
{
    public string? MinVersion { get; init; }
    public IReadOnlyList<string> BlockedVersions { get; init; } = [];
    public bool UpdatesEnabled { get; init; } = true;
    public bool Mandatory { get; init; }
    public string? Notice { get; init; }
    public DateTimeOffset UpdatedUtc { get; init; }
    public string? UpdatedBy { get; init; }
}

public sealed record UpdateHistoryRow(
    string Id,
    string? UserId,
    string? UserName,
    string? DeviceId,
    string? FromVersion,
    string? ToVersion,
    string Status,
    string CreatedUtc,
    string? Detail);

public sealed record WhitelistEntry(string Repository, string AddedUtc, string? AddedBy, string? Note);

/// <summary>Acceso a <c>update_policy</c>, <c>update_history</c>, <c>app_versions</c> y <c>github_whitelist</c>.</summary>
public sealed class UpdateRepository
{
    private readonly SqliteConnectionFactory _db;
    private readonly TimeProvider _clock;

    public UpdateRepository(SqliteConnectionFactory db, TimeProvider clock)
    {
        _db = db;
        _clock = clock;
    }

    // --- Política -------------------------------------------------------------------------------

    public Task<UpdatePolicy> GetPolicyAsync(CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT min_version, blocked_versions, updates_enabled, mandatory, notice, updated_utc, updated_by " +
                "FROM update_policy WHERE id = 1;");
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            if (!await reader.ReadAsync(token).ConfigureAwait(false))
            {
                return new UpdatePolicy { UpdatedUtc = _clock.GetUtcNow() };
            }

            return new UpdatePolicy
            {
                MinVersion = reader.IsDBNull(0) ? null : reader.GetString(0),
                BlockedVersions = ParseVersions(reader.IsDBNull(1) ? "[]" : reader.GetString(1)),
                UpdatesEnabled = reader.GetInt64(2) == 1,
                Mandatory = reader.GetInt64(3) == 1,
                Notice = reader.IsDBNull(4) ? null : reader.GetString(4),
                UpdatedUtc = TimeText.Parse(reader.IsDBNull(5) ? null : reader.GetString(5)) ?? _clock.GetUtcNow(),
                UpdatedBy = reader.IsDBNull(6) ? null : reader.GetString(6)
            };
        }, ct);

    public Task SavePolicyAsync(UpdatePolicy policy, string? actor, CancellationToken ct = default)
    {
        var json = JsonSerializer.Serialize(policy.BlockedVersions);
        return _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("""
                INSERT INTO update_policy (id, min_version, blocked_versions, updates_enabled, mandatory, notice, updated_utc, updated_by)
                VALUES (1, $min, $blocked, $enabled, $mandatory, $notice, $now, $actor)
                ON CONFLICT(id) DO UPDATE SET
                    min_version = excluded.min_version,
                    blocked_versions = excluded.blocked_versions,
                    updates_enabled = excluded.updates_enabled,
                    mandatory = excluded.mandatory,
                    notice = excluded.notice,
                    updated_utc = excluded.updated_utc,
                    updated_by = excluded.updated_by;
                """)
                .Add("$min", policy.MinVersion)
                .Add("$blocked", json)
                .Add("$enabled", policy.UpdatesEnabled ? 1 : 0)
                .Add("$mandatory", policy.Mandatory ? 1 : 0)
                .Add("$notice", policy.Notice?.Truncate(1000))
                .Add("$now", ServerClock.Now(_clock))
                .Add("$actor", actor?.Truncate(120));
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
    }

    public static IReadOnlyList<string> ParseVersions(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array) return [];
            return document.RootElement.EnumerateArray()
                .Where(element => element.ValueKind == JsonValueKind.String)
                .Select(element => element.GetString() ?? string.Empty)
                .Where(value => value.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
        catch (JsonException)
        {
            return [];
        }
    }

    // --- Historial de actualizaciones -----------------------------------------------------------

    public Task AddHistoryAsync(string? userId, string? deviceId, string? fromVersion, string? toVersion, string status, string? detail, CancellationToken ct = default)
    {
        return _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT INTO update_history (id, user_id, device_id, from_version, to_version, status, created_utc, detail) " +
                "VALUES ($id, $user, $device, $from, $to, $status, $now, $detail);")
                .Add("$id", Guid.NewGuid().ToString("D"))
                .Add("$user", userId).Add("$device", deviceId)
                .Add("$from", fromVersion?.Truncate(32)).Add("$to", toVersion?.Truncate(32))
                .Add("$status", status).Add("$now", ServerClock.Now(_clock)).Add("$detail", detail?.Truncate(500));
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
    }

    /// <summary>Filtra duplicados para que una sesión que llama cada 5 minutos no llene el historial.</summary>
    public Task<bool> HasRecentHistoryAsync(string deviceId, string status, string? detail, TimeSpan window, CancellationToken ct = default) =>
        _db.QueryAsync(async (conn, token) =>
        {
            var since = TimeText.FormatUtc(_clock.GetUtcNow() - window);
            await using var command = conn.Command(
                "SELECT COUNT(*) FROM update_history WHERE device_id = $device AND status = $status " +
                "AND COALESCE(detail, '') = COALESCE($detail, '') AND created_utc >= $since;")
                .Add("$device", deviceId).Add("$status", status).Add("$detail", detail).Add("$since", since);
            return await command.ScalarLongAsync(token).ConfigureAwait(false) > 0;
        }, ct);

    public async Task<IReadOnlyList<UpdateHistoryRow>> ListHistoryAsync(int limit, CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("""
                SELECT h.id, h.user_id, u.username, h.device_id, h.from_version, h.to_version, h.status, h.created_utc, h.detail
                FROM update_history h
                LEFT JOIN users u ON u.id = h.user_id
                ORDER BY h.created_utc DESC, h.rowid DESC
                LIMIT $limit;
                """).Add("$limit", Math.Clamp(limit, 1, 1000));
            var list = new List<UpdateHistoryRow>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new UpdateHistoryRow(
                    reader.GetString(0),
                    reader.IsDBNull(1) ? null : reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetString(4),
                    reader.IsDBNull(5) ? null : reader.GetString(5),
                    reader.GetString(6),
                    reader.GetString(7),
                    reader.IsDBNull(8) ? null : reader.GetString(8)));
            }

            return (IReadOnlyList<UpdateHistoryRow>)list;
        }, ct).ConfigureAwait(false);

    // --- Versiones publicadas ------------------------------------------------------------------

    /// <summary>Registra la versión que reporta un cliente para que la tabla <c>app_versions</c> no quede vacía.</summary>
    public Task EnsureVersionAsync(string? version, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(version)) return Task.CompletedTask;
        return _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT OR IGNORE INTO app_versions (version, published_utc, channel, is_minimum, is_blocked, is_latest) " +
                "VALUES ($version, $now, 'stable', 0, 0, 0);")
                .Add("$version", version.Truncate(32)).Add("$now", ServerClock.Now(_clock));
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);
    }

    public async Task<IReadOnlyList<string>> ListBlockedVersionsAsync(CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT version FROM app_versions WHERE is_blocked = 1;");
            var list = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(reader.GetString(0));
            return (IReadOnlyList<string>)list;
        }, ct);

    public Task SetVersionFlagsAsync(IReadOnlyList<string> blocked, string? minVersion, CancellationToken ct = default) =>
        _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            await using (var block = conn.Command("UPDATE app_versions SET is_blocked = 0, is_minimum = 0;", transaction))
            {
                await block.RunAsync(token).ConfigureAwait(false);
            }

            foreach (var version in blocked)
            {
                await using var command = conn.Command(
                    "INSERT INTO app_versions (version, channel, is_blocked) VALUES ($version, 'stable', 1) " +
                    "ON CONFLICT(version) DO UPDATE SET is_blocked = 1;", transaction)
                    .Add("$version", version);
                await command.RunAsync(token).ConfigureAwait(false);
            }

            if (minVersion is not null)
            {
                await using var command = conn.Command(
                    "INSERT INTO app_versions (version, channel, is_minimum) VALUES ($version, 'stable', 1) " +
                    "ON CONFLICT(version) DO UPDATE SET is_minimum = 1;", transaction)
                    .Add("$version", minVersion);
                await command.RunAsync(token).ConfigureAwait(false);
            }

            return true;
        }, ct);

    // --- Whitelist de GitHub --------------------------------------------------------------------

    public async Task<IReadOnlyList<WhitelistEntry>> ListWhitelistAsync(CancellationToken ct = default) =>
        await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT repository, added_utc, added_by, note FROM github_whitelist ORDER BY repository;");
            var list = new List<WhitelistEntry>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false))
            {
                list.Add(new WhitelistEntry(
                    reader.GetString(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
            }

            return (IReadOnlyList<WhitelistEntry>)list;
        }, ct).ConfigureAwait(false);

    /// <summary>true si ya estaba; el repositorio oficial nunca se inserta porque es fijo en código.</summary>
    public async Task<bool> AddWhitelistAsync(string repository, string? addedBy, string? note, CancellationToken ct = default)
    {
        var key = repository.ToLowerInvariant();
        if (key == ServerOptions.OfficialRepository.ToLowerInvariant())
            throw new InvalidOperationException("El repositorio oficial ya forma parte de la whitelist fija.");

        return await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "INSERT OR IGNORE INTO github_whitelist (repository, added_utc, added_by, note) VALUES ($repo, $now, $by, $note);")
                .Add("$repo", key).Add("$now", ServerClock.Now(_clock)).Add("$by", addedBy?.Truncate(120)).Add("$note", note?.Truncate(500));
            var rows = await command.RunAsync(token).ConfigureAwait(false);
            return rows == 0;
        }, ct);
    }

    public Task RemoveWhitelistAsync(string repository, CancellationToken ct = default) =>
        _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command("DELETE FROM github_whitelist WHERE repository = $repo;")
                .Add("$repo", repository.ToLowerInvariant());
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct);

    public static string Format(DateTimeOffset value) => value.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
