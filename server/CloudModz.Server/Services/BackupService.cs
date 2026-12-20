using System.Security.Cryptography;
using System.Text;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Services;

/// <summary>
/// Copias de seguridad cifradas (AES-256-GCM, clave derivada del secreto del servidor mediante HKDF) y
/// restauración verificada: descifra, valida integridad y esquema, crea una copia previa, sustituye la base
/// y reaplica migraciones. El archivo descargado solo puede restaurarse con el mismo secreto del servidor.
/// </summary>
public sealed class BackupService
{
    private static readonly byte[] Magic = Encoding.ASCII.GetBytes("CMZBK1");
    private static readonly byte[] Salt = Encoding.UTF8.GetBytes("cloudmodz.backup.v1");
    private static readonly byte[] Info = Encoding.UTF8.GetBytes("cloudmodz.backup.aes-256-gcm");

    private readonly ServerOptions _options;
    private readonly SqliteConnectionFactory _db;
    private readonly MaintenanceRepository _maintenance;
    private readonly ControlCenterRepository _control;
    private readonly AuditRepository _audit;
    private readonly LicenseStore _store;
    private readonly SeedService _seed;
    private readonly UserRepository _users;
    private readonly PasswordHasher _hasher;
    private readonly IHostEnvironment _environment;
    private readonly TimeProvider _clock;

    public BackupService(ServerOptions options, SqliteConnectionFactory db, MaintenanceRepository maintenance,
        ControlCenterRepository control, AuditRepository audit, LicenseStore store, SeedService seed, UserRepository users,
        PasswordHasher hasher, IHostEnvironment environment)
    {
        _options = options;
        _db = db;
        _maintenance = maintenance;
        _control = control;
        _audit = audit;
        _store = store;
        _seed = seed;
        _users = users;
        _hasher = hasher;
        _environment = environment;
        _clock = options.TimeProvider;
    }

    public string BackupDirectory => Path.Combine(_options.DataDirectory, "backups");

    private byte[] DeriveKey() =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _options.ChecksumSecret, 32, Salt, Info);

    public Task<IReadOnlyList<BackupRecord>> ListAsync(CancellationToken ct = default) => _control.ListBackupsAsync(ct);

    public async Task<ServiceResult<BackupRecord>> CreateAsync(string kind, string actor, string? ip, bool audit = true, CancellationToken ct = default)
    {
        Directory.CreateDirectory(BackupDirectory);
        var tempPath = Path.Combine(_options.DataDirectory, $"backup-{Guid.NewGuid():N}.tmp");
        try
        {
            await _maintenance.BackupToAsync(tempPath, ct).ConfigureAwait(false);
            var plainBytes = await File.ReadAllBytesAsync(tempPath, ct).ConfigureAwait(false);
            var encrypted = Encrypt(plainBytes);
            var sha = Convert.ToHexString(SHA256.HashData(encrypted));
            var now = _clock.GetUtcNow();
            var safeKind = kind is "pre-restore" or "manual" or "automatic" ? kind : "manual";
            var fileName = $"cloudmodz-{now:yyyyMMdd-HHmmss}-{safeKind}-{Guid.NewGuid().ToString("N")[..6]}.cmzbak";
            var filePath = Path.Combine(BackupDirectory, fileName);
            await File.WriteAllBytesAsync(filePath, encrypted, ct).ConfigureAwait(false);

            var record = new BackupRecord(Guid.NewGuid().ToString("D"), fileName, encrypted.LongLength, sha, true, safeKind,
                TimeText.FormatUtc(now), actor);
            await _control.InsertBackupAsync(record, ct).ConfigureAwait(false);
            await PruneAsync(ct).ConfigureAwait(false);

            if (audit)
            {
                await _audit.WriteRichAsync(new AuditWrite(AuditActions.BackupCreated, actor, record.Id,
                    $"Backup {safeKind} creado ({encrypted.LongLength} bytes)", ip, Category: AuditCategories.Backups,
                    Role: "owner", NewValue: sha, RequestId: null), ct).ConfigureAwait(false);
            }

            return ServiceResult<BackupRecord>.Success(record);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            return ServiceResult<BackupRecord>.Fail(StatusCodes.Status500InternalServerError, "BACKUP_FAILED",
                "No se pudo crear la copia de seguridad: " + ex.Message);
        }
        finally
        {
            TryDelete(tempPath);
        }
    }

    public async Task<ServiceResult<(byte[] Bytes, string FileName)>> ReadAsync(string id, CancellationToken ct = default)
    {
        var record = await _control.GetBackupAsync(id, ct).ConfigureAwait(false);
        if (record is null) return ServiceResult<(byte[], string)>.NotFound("BACKUP_NOT_FOUND", "La copia no existe.");
        if (!string.Equals(Path.GetFileName(record.FileName), record.FileName, StringComparison.Ordinal))
            return ServiceResult<(byte[], string)>.Fail(StatusCodes.Status400BadRequest, "BACKUP_INVALID", "Nombre de archivo no válido.");

        var path = Path.Combine(BackupDirectory, record.FileName);
        if (!File.Exists(path))
            return ServiceResult<(byte[], string)>.NotFound("BACKUP_FILE_MISSING", "El archivo de la copia ya no está en el servidor.");

        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        var actual = Convert.ToHexString(SHA256.HashData(bytes));
        if (!actual.Equals(record.Sha256, StringComparison.OrdinalIgnoreCase))
            return ServiceResult<(byte[], string)>.Fail(StatusCodes.Status409Conflict, "BACKUP_CHECKSUM_MISMATCH",
                "El archivo no coincide con el SHA-256 registrado; descarga cancelada.");

        return ServiceResult<(byte[], string)>.Success((bytes, record.FileName));
    }

    public async Task<ServiceResult<bool>> DeleteAsync(string actor, string id, string? ip, CancellationToken ct = default)
    {
        var record = await _control.GetBackupAsync(id, ct).ConfigureAwait(false);
        if (record is null) return ServiceResult<bool>.NotFound("BACKUP_NOT_FOUND", "La copia no existe.");
        var safeName = Path.GetFileName(record.FileName);
        if (safeName == record.FileName) TryDelete(Path.Combine(BackupDirectory, record.FileName));
        await _control.DeleteBackupAsync(id, ct).ConfigureAwait(false);
        await _audit.WriteRichAsync(new AuditWrite(AuditActions.BackupDeleted, actor, id, $"Copia eliminada: {record.FileName}",
            ip, Category: AuditCategories.Backups, Role: "owner", RequestId: null), ct).ConfigureAwait(false);
        return ServiceResult<bool>.Success(true);
    }

    /// <summary>Verifica integridad de un backup subido sin restaurarlo (descifrado + PRAGMA integrity_check).</summary>
    public async Task<ServiceResult<object>> VerifyUploadAsync(string? password, string actorId, byte[] encrypted, CancellationToken ct = default)
    {
        var auth = await VerifyOwnerAsync(actorId, password, ct).ConfigureAwait(false);
        if (!auth.Ok) return ServiceResult<object>.Fail(auth.Status, auth.Code, auth.Detail);

        if (!TryDecrypt(encrypted, out var plain, out var error))
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "BACKUP_INVALID", error);

        var validation = await ValidateSqliteAsync(plain!, ct).ConfigureAwait(false);
        if (!validation.Ok) return ServiceResult<object>.Fail(validation.Status, validation.Code, validation.Detail);

        return ServiceResult<object>.Success(new
        {
            ok = true,
            sizeBytes = plain!.LongLength,
            sha256 = Convert.ToHexString(SHA256.HashData(plain)),
            validation.Detail
        });
    }

    public async Task<ServiceResult<object>> RestoreUploadAsync(string? password, string? confirmation, byte[] encrypted, string actorId,
        string actorName, string? ip, string? requestId, CancellationToken ct = default)
    {
        if (!string.Equals(confirmation?.Trim(), "RESTAURAR", StringComparison.Ordinal))
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "CONFIRMATION_REQUIRED",
                "Escribe RESTAURAR para confirmar la restauración.");
        var auth = await VerifyOwnerAsync(actorId, password, ct).ConfigureAwait(false);
        if (!auth.Ok) return ServiceResult<object>.Fail(auth.Status, auth.Code, auth.Detail);

        if (!TryDecrypt(encrypted, out var plain, out var error))
            return ServiceResult<object>.Fail(StatusCodes.Status400BadRequest, "BACKUP_INVALID", error);

        var validation = await ValidateSqliteAsync(plain!, ct).ConfigureAwait(false);
        if (!validation.Ok) return ServiceResult<object>.Fail(validation.Status, validation.Code, validation.Detail);

        // Copia de seguridad del estado actual antes de tocar nada.
        var preBackup = await CreateAsync("pre-restore", actorName, ip, audit: true, ct).ConfigureAwait(false);
        if (!preBackup.Ok)
            return ServiceResult<object>.Fail(StatusCodes.Status500InternalServerError, "PRE_RESTORE_BACKUP_FAILED",
                "No se pudo crear la copia previa a la restauración; no se modificó la base.");

        try
        {
            SqliteConnection.ClearAllPools();
            var staged = _options.DatabasePath + ".restore-" + Guid.NewGuid().ToString("N");
            await File.WriteAllBytesAsync(staged, plain!, ct).ConfigureAwait(false);
            File.Move(staged, _options.DatabasePath, overwrite: true);
            TryDelete(_options.DatabasePath + "-wal");
            TryDelete(_options.DatabasePath + "-shm");
            SqliteConnection.ClearAllPools();

            await _store.InitializeAsync(ct).ConfigureAwait(false);
            await _seed.EnsureOwnerAsync(_environment, ct).ConfigureAwait(false);

            // Las sesiones que viajan dentro de la copia dejan de ser válidas: todos deben volver a iniciar sesión.
            await _db.ExecuteAsync(async (conn, token) =>
            {
                await using (var sessions = conn.Command("DELETE FROM sessions;"))
                    await sessions.RunAsync(token).ConfigureAwait(false);
                await using (var staffSessions = conn.Command("DELETE FROM staff_sessions;"))
                    await staffSessions.RunAsync(token).ConfigureAwait(false);
            }, ct).ConfigureAwait(false);

            // El registro de la copia previa vivía en la base sustituida; se reinserta para que siga siendo descargable.
            if (preBackup.Value is { } preRecord)
                await _control.InsertBackupAsync(preRecord, ct).ConfigureAwait(false);

            await _audit.WriteRichAsync(new AuditWrite(AuditActions.BackupRestored, actorName, "database",
                "Base restaurada desde copia cifrada verificada", ip, Category: AuditCategories.Backups, Role: "owner",
                OldValue: preBackup.Value?.Id, NewValue: Convert.ToHexString(SHA256.HashData(plain!)), Result: "success",
                RequestId: requestId), ct).ConfigureAwait(false);

            return ServiceResult<object>.Success(new
            {
                ok = true,
                restored = true,
                preRestoreBackupId = preBackup.Value?.Id,
                sha256 = Convert.ToHexString(SHA256.HashData(plain!)),
                message = "Base restaurada y migrada. Las sesiones anteriores se cierran: vuelve a iniciar sesión."
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SqliteException)
        {
            return ServiceResult<object>.Fail(StatusCodes.Status500InternalServerError, "RESTORE_FAILED",
                "Falló la restauración: " + ex.Message + ". La copia previa sigue disponible.");
        }
    }

    private async Task<ServiceResult<bool>> VerifyOwnerAsync(string actorId, string? password, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(password))
            return ServiceResult<bool>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "Escribe la contraseña del owner.");
        var owner = await _users.GetByIdAsync(actorId, ct: ct).ConfigureAwait(false);
        if (owner is null || !owner.IsOwner) return ServiceResult<bool>.Forbidden("OWNER_ONLY", "Solo el owner puede gestionar backups.");
        if (!_hasher.Verify(password, owner.PasswordHash, owner.PasswordSalt, owner.Iterations))
            return ServiceResult<bool>.Fail(StatusCodes.Status403Forbidden, "REAUTH_REQUIRED", "La contraseña del owner no es correcta.");
        return ServiceResult<bool>.Success(true);
    }

    private async Task<ServiceResult<bool>> ValidateSqliteAsync(byte[] plain, CancellationToken ct)
    {
        if (plain.Length < 100 || plain[0] != (byte)'S' || plain[1] != (byte)'Q' || plain[2] != (byte)'L' || plain[3] != (byte)'i')
            return ServiceResult<bool>.Fail(StatusCodes.Status400BadRequest, "BACKUP_NOT_SQLITE", "El contenido descifrado no es una base SQLite.");

        var probe = Path.Combine(_options.DataDirectory, $"restore-probe-{Guid.NewGuid():N}.db");
        try
        {
            await File.WriteAllBytesAsync(probe, plain, ct).ConfigureAwait(false);
            var connectionString = new SqliteConnectionStringBuilder { DataSource = probe, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString();
            await using var connection = new SqliteConnection(connectionString);
            await connection.OpenAsync(ct).ConfigureAwait(false);

            await using (var check = connection.CreateCommand())
            {
                check.CommandText = "PRAGMA integrity_check;";
                var result = Convert.ToString(await check.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (!string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase))
                    return ServiceResult<bool>.Fail(StatusCodes.Status400BadRequest, "BACKUP_CORRUPT", "La copia no supera PRAGMA integrity_check.");
            }

            await using (var tables = connection.CreateCommand())
            {
                tables.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name IN " +
                                     "('users','licenses','license_bindings','sessions','devices','audit_log','update_policy','schema_version');";
                var count = Convert.ToInt32(await tables.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (count < 8)
                    return ServiceResult<bool>.Fail(StatusCodes.Status400BadRequest, "BACKUP_SCHEMA_INVALID", "La copia no contiene las tablas esenciales de Cloud Modz.");
            }

            await using (var version = connection.CreateCommand())
            {
                version.CommandText = "SELECT COALESCE(MAX(version), 0) FROM schema_version;";
                var schema = Convert.ToInt32(await version.ExecuteScalarAsync(ct).ConfigureAwait(false), System.Globalization.CultureInfo.InvariantCulture);
                if (schema > LicenseStore.CurrentSchemaVersion)
                    return ServiceResult<bool>.Fail(StatusCodes.Status400BadRequest, "BACKUP_SCHEMA_NEWER",
                        "La copia pertenece a una versión más reciente del servidor y no se puede restaurar aquí.");
            }

            return ServiceResult<bool>.Success(true);
        }
        catch (SqliteException ex)
        {
            return ServiceResult<bool>.Fail(StatusCodes.Status400BadRequest, "BACKUP_CORRUPT", "La copia está dañada: " + ex.Message);
        }
        finally
        {
            TryDelete(probe);
        }
    }

    private async Task PruneAsync(CancellationToken ct)
    {
        var all = await _control.ListBackupsAsync(ct).ConfigureAwait(false);
        foreach (var old in all.Skip(20))
        {
            var safeName = Path.GetFileName(old.FileName);
            if (safeName == old.FileName) TryDelete(Path.Combine(BackupDirectory, old.FileName));
            await _control.DeleteBackupAsync(old.Id, ct).ConfigureAwait(false);
        }
    }

    private byte[] Encrypt(byte[] plain)
    {
        var key = DeriveKey();
        var nonce = RandomNumberGenerator.GetBytes(12);
        var tag = new byte[16];
        var cipher = new byte[plain.Length];
        using (var aes = new AesGcm(key, 16))
            aes.Encrypt(nonce, plain, cipher, tag);
        var result = new byte[Magic.Length + nonce.Length + tag.Length + cipher.Length];
        Buffer.BlockCopy(Magic, 0, result, 0, Magic.Length);
        Buffer.BlockCopy(nonce, 0, result, Magic.Length, nonce.Length);
        Buffer.BlockCopy(tag, 0, result, Magic.Length + nonce.Length, tag.Length);
        Buffer.BlockCopy(cipher, 0, result, Magic.Length + nonce.Length + tag.Length, cipher.Length);
        return result;
    }

    private bool TryDecrypt(byte[] encrypted, out byte[]? plain, out string error)
    {
        plain = null;
        error = string.Empty;
        if (encrypted.Length < Magic.Length + 12 + 16 + 16)
        {
            error = "El archivo es demasiado pequeño para ser una copia de Cloud Modz.";
            return false;
        }

        for (var index = 0; index < Magic.Length; index++)
        {
            if (encrypted[index] != Magic[index])
            {
                error = "El archivo no es una copia de seguridad de Cloud Modz.";
                return false;
            }
        }

        var nonce = encrypted.AsSpan(Magic.Length, 12);
        var tag = encrypted.AsSpan(Magic.Length + 12, 16);
        var cipher = encrypted.AsSpan(Magic.Length + 12 + 16);
        var output = new byte[cipher.Length];
        try
        {
            using var aes = new AesGcm(DeriveKey(), 16);
            aes.Decrypt(nonce, cipher, tag, output);
            plain = output;
            return true;
        }
        catch (CryptographicException)
        {
            error = "No se pudo descifrar la copia: archivo alterado o secreto del servidor distinto.";
            return false;
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (IOException)
        {
        }
        catch (UnauthorizedAccessException)
        {
        }
    }
}
