using System.Globalization;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Data;

/// <summary>
/// Esquema real en SQLite con migraciones idempotentes. Cada migración se aplica una sola vez y se registra
/// en <c>schema_version</c>; el script completo es seguro de ejecutar varias veces (IF NOT EXISTS).
/// </summary>
public sealed class LicenseStore
{
    public const int CurrentSchemaVersion = 2;

    private readonly SqliteConnectionFactory _connectionFactory;
    private readonly TimeProvider _clock;

    public LicenseStore(SqliteConnectionFactory connectionFactory, TimeProvider clock)
    {
        _connectionFactory = connectionFactory;
        _clock = clock;
    }

    public string DatabasePath => _connectionFactory.DatabasePath;

    /// <summary>Estructura base (migración 1).</summary>
    internal static string SchemaV1 => """
        CREATE TABLE IF NOT EXISTS users (
            id              TEXT PRIMARY KEY,
            username        TEXT NOT NULL UNIQUE COLLATE NOCASE,
            username_norm   TEXT NOT NULL UNIQUE,
            password_hash   BLOB NOT NULL,
            password_salt   BLOB NOT NULL,
            iterations      INTEGER NOT NULL,
            created_utc     TEXT NOT NULL,
            last_seen_utc   TEXT NULL,
            is_owner        INTEGER NOT NULL DEFAULT 0,
            is_blocked      INTEGER NOT NULL DEFAULT 0,
            legacy_account  TEXT NULL,
            updated_at      TEXT NULL,
            failed_attempts INTEGER NOT NULL DEFAULT 0,
            lockout_until   TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS licenses (
            id              TEXT PRIMARY KEY,
            key_hash        TEXT NOT NULL UNIQUE,
            key_masked      TEXT NOT NULL,
            plan            TEXT NOT NULL,
            duration_days   INTEGER NULL,
            expires_utc     TEXT NULL,
            max_devices     INTEGER NOT NULL DEFAULT 1,
            status          TEXT NOT NULL,
            issued_utc      TEXT NOT NULL,
            issued_by       TEXT NULL,
            note            TEXT NULL,
            legacy_key_id   TEXT NULL UNIQUE,
            binding_rev     INTEGER NOT NULL DEFAULT 0,
            updated_at      TEXT NULL,
            expires_notified INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS license_bindings (
            id              TEXT PRIMARY KEY,
            license_id      TEXT NOT NULL REFERENCES licenses(id),
            user_id         TEXT NOT NULL REFERENCES users(id),
            device_id       TEXT NOT NULL,
            device_label    TEXT NULL,
            status          TEXT NOT NULL,
            bound_utc       TEXT NOT NULL,
            last_seen_utc   TEXT NULL,
            UNIQUE (license_id, device_id),
            UNIQUE (license_id, user_id)
        );

        CREATE TABLE IF NOT EXISTS sessions (
            token_hash      TEXT PRIMARY KEY,
            user_id         TEXT NOT NULL REFERENCES users(id),
            license_id      TEXT NULL REFERENCES licenses(id),
            device_id       TEXT NOT NULL,
            issued_utc      TEXT NOT NULL,
            expires_utc     TEXT NOT NULL,
            last_seen_utc   TEXT NULL,
            revoked         INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS devices (
            device_id       TEXT PRIMARY KEY,
            first_seen_utc  TEXT NOT NULL,
            last_seen_utc   TEXT NOT NULL,
            os_version      TEXT NULL,
            app_version     TEXT NULL,
            last_ip         TEXT NULL,
            user_id         TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS app_versions (
            version         TEXT PRIMARY KEY,
            published_utc   TEXT NULL,
            channel         TEXT NOT NULL DEFAULT 'stable',
            notes           TEXT NULL,
            is_minimum      INTEGER NOT NULL DEFAULT 0,
            is_blocked      INTEGER NOT NULL DEFAULT 0,
            is_latest       INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS update_history (
            id              TEXT PRIMARY KEY,
            user_id         TEXT NULL,
            device_id       TEXT NULL,
            from_version    TEXT NULL,
            to_version      TEXT NULL,
            status          TEXT NOT NULL,
            created_utc     TEXT NOT NULL,
            detail          TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS heartbeats (
            id              INTEGER PRIMARY KEY AUTOINCREMENT,
            user_id         TEXT NULL,
            device_id       TEXT NULL,
            app_version     TEXT NULL,
            os_version      TEXT NULL,
            created_utc     TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS audit_log (
            id              INTEGER PRIMARY KEY AUTOINCREMENT,
            actor           TEXT NULL,
            action          TEXT NOT NULL,
            target          TEXT NULL,
            created_utc     TEXT NOT NULL,
            detail          TEXT NULL,
            ip              TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS update_policy (
            id              INTEGER PRIMARY KEY CHECK (id = 1),
            min_version     TEXT NULL,
            blocked_versions TEXT NOT NULL DEFAULT '[]',
            updates_enabled INTEGER NOT NULL DEFAULT 1,
            mandatory       INTEGER NOT NULL DEFAULT 0,
            notice          TEXT NULL,
            updated_utc     TEXT NOT NULL,
            updated_by      TEXT NULL
        );

        CREATE TABLE IF NOT EXISTS github_whitelist (
            repository      TEXT PRIMARY KEY,
            added_utc       TEXT NOT NULL,
            added_by        TEXT NULL,
            note            TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS ix_licenses_status ON licenses(status);
        CREATE INDEX IF NOT EXISTS ix_licenses_expires ON licenses(expires_utc);
        CREATE INDEX IF NOT EXISTS ix_licenses_issued ON licenses(issued_utc);
        CREATE INDEX IF NOT EXISTS ix_bindings_user ON license_bindings(user_id);
        CREATE INDEX IF NOT EXISTS ix_bindings_device ON license_bindings(device_id);
        CREATE INDEX IF NOT EXISTS ix_bindings_status ON license_bindings(status);
        CREATE INDEX IF NOT EXISTS ix_sessions_user ON sessions(user_id);
        CREATE INDEX IF NOT EXISTS ix_sessions_license ON sessions(license_id);
        CREATE INDEX IF NOT EXISTS ix_sessions_device ON sessions(device_id);
        CREATE INDEX IF NOT EXISTS ix_sessions_expires ON sessions(expires_utc);
        CREATE INDEX IF NOT EXISTS ix_heartbeats_user ON heartbeats(user_id);
        CREATE INDEX IF NOT EXISTS ix_heartbeats_device ON heartbeats(device_id);
        CREATE INDEX IF NOT EXISTS ix_heartbeats_created ON heartbeats(created_utc);
        CREATE INDEX IF NOT EXISTS ix_update_history_created ON update_history(created_utc);
        CREATE INDEX IF NOT EXISTS ix_update_history_user ON update_history(user_id);
        CREATE INDEX IF NOT EXISTS ix_update_history_device ON update_history(device_id);
        CREATE INDEX IF NOT EXISTS ix_audit_created ON audit_log(created_utc);
        CREATE INDEX IF NOT EXISTS ix_audit_target ON audit_log(target);
        CREATE INDEX IF NOT EXISTS ix_devices_last_seen ON devices(last_seen_utc);
        CREATE INDEX IF NOT EXISTS ix_users_owner ON users(is_owner);
        """;

    /// <summary>
    /// Migración 2: quita <c>UNIQUE (license_id, user_id)</c>. Una licencia multiequipo necesita una fila por
    /// dispositivo del mismo usuario; SQLite no elimina restricciones, así que la tabla se recrea.
    /// </summary>
    private const string SchemaV2 = """
        CREATE TABLE license_bindings_v2 (
            id              TEXT PRIMARY KEY,
            license_id      TEXT NOT NULL REFERENCES licenses(id),
            user_id         TEXT NOT NULL REFERENCES users(id),
            device_id       TEXT NOT NULL,
            device_label    TEXT NULL,
            status          TEXT NOT NULL,
            bound_utc       TEXT NOT NULL,
            last_seen_utc   TEXT NULL,
            UNIQUE (license_id, device_id)
        );

        INSERT INTO license_bindings_v2 (id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc)
        SELECT id, license_id, user_id, device_id, device_label, status, bound_utc, last_seen_utc FROM license_bindings;

        DROP TABLE license_bindings;
        ALTER TABLE license_bindings_v2 RENAME TO license_bindings;

        CREATE INDEX IF NOT EXISTS ix_bindings_user ON license_bindings(user_id);
        CREATE INDEX IF NOT EXISTS ix_bindings_device ON license_bindings(device_id);
        CREATE INDEX IF NOT EXISTS ix_bindings_status ON license_bindings(status);
        """;

    /// <summary>Migraciones indexadas por versión; la posición 0 no se usa.</summary>
    private static readonly string[] Migrations = [string.Empty, SchemaV1, SchemaV2];

    /// <summary>Crea la carpeta, el archivo y aplica las migraciones pendientes. Idempotente.</summary>
    public async Task InitializeAsync(CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DatabasePath)!);

        await _connectionFactory.ExecuteAsync(async (connection, token) =>
        {
            await using (var versionTable = connection.Command(
                "CREATE TABLE IF NOT EXISTS schema_version (version INTEGER NOT NULL);", null))
            {
                await versionTable.RunAsync(token).ConfigureAwait(false);
            }

            var current = await connection.Command("SELECT COALESCE(MAX(version), 0) FROM schema_version;", null)
                .ScalarLongAsync(token).ConfigureAwait(false);

            if (current == 0)
            {
                await using var seed = connection.Command("INSERT INTO schema_version (version) VALUES (0);", null);
                await seed.RunAsync(token).ConfigureAwait(false);
            }

            for (var version = (int)current + 1; version <= CurrentSchemaVersion; version++)
            {
                var migration = Migrations[version];
                await using var transaction = (SqliteTransaction)await connection.BeginTransactionAsync(token).ConfigureAwait(false);

                await using (var script = connection.Command(migration, transaction))
                {
                    await script.RunAsync(token).ConfigureAwait(false);
                }

                await using (var mark = connection.Command(
                    "UPDATE schema_version SET version = $version;", transaction).Add("$version", version))
                {
                    await mark.RunAsync(token).ConfigureAwait(false);
                }

                await transaction.CommitAsync(token).ConfigureAwait(false);
            }

            // Fila única de política de actualizaciones: el resto de la app asume que existe.
            await using (var policy = connection.Command(
                "INSERT OR IGNORE INTO update_policy (id, blocked_versions, updates_enabled, mandatory, updated_utc, updated_by) " +
                "VALUES (1, '[]', 1, 0, $now, 'seed');", null).Add("$now", Now()))
            {
                await policy.RunAsync(token).ConfigureAwait(false);
            }
        }, cancellationToken).ConfigureAwait(false);
    }

    public async Task<int> GetSchemaVersionAsync(CancellationToken cancellationToken = default) =>
        (int)await _connectionFactory.QueryAsync(async (connection, token) =>
            await connection.Command("SELECT COALESCE(MAX(version), 0) FROM schema_version;", null)
                .ScalarLongAsync(token).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);

    private string Now() => _clock.GetUtcNow().ToUniversalTime()
        .ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
}
