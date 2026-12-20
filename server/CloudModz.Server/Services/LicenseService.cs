using CloudModz.Server.Data;
using CloudModz.Server.Hosting;
using Microsoft.Data.Sqlite;

namespace CloudModz.Server.Services;

public sealed record BindResult(bool Ok, int Status, string Code, string Detail, BindingRecord? Binding, LicenseRecord? License);

/// <summary>
/// Licencias: emisión, activación sobre usuarios, límite de dispositivos, suspensión, revocación y
/// desvinculación. Toda decisión de «puede entrar» pasa por <see cref="EvaluateLicense"/>.
/// </summary>
public sealed class LicenseService
{
    public const int DefaultRenewalDays = 30;

    /// <summary>Hash SHA-256 de la key de acceso del owner de arranque (nunca se guarda en claro en el servidor).</summary>
    public const string BootstrapOwnerKeyHash = "3A90700441B1FD6D287525CB77D77DB9BC6E19213C1273591451846F10B1E870";
    public const string BootstrapOwnerKeyMask = "CKU-UDYR9-*****-*****-YQQHF";

    private readonly SqliteConnectionFactory _db;
    private readonly LicenseRepository _licenses;
    private readonly UserRepository _users;
    private readonly AuditRepository _audit;
    private readonly KeyFormatService _keys;
    private readonly IssuedKeyCache _cache;
    private readonly ServerOptions _options;
    private readonly TimeProvider _clock;

    public LicenseService(
        SqliteConnectionFactory db,
        LicenseRepository licenses,
        UserRepository users,
        AuditRepository audit,
        KeyFormatService keys,
        IssuedKeyCache cache,
        ServerOptions options)
    {
        _db = db;
        _licenses = licenses;
        _users = users;
        _audit = audit;
        _keys = keys;
        _cache = cache;
        _options = options;
        _clock = options.TimeProvider;
    }

    public static class PlanNames
    {
        public const string Lifetime = "LIFETIME";
        public const string Weekly = "WEEKLY";
        public const string Custom = "CUSTOM";

        public static string Normalize(string? plan) => (plan ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "LIFETIME" or "VIDA" or "PERMANENTE" or "PERMANENT" => Lifetime,
            "WEEKLY" or "SEMANAL" or "WEEK" => Weekly,
            "CUSTOM" or "PERSONALIZADO" => Custom,
            _ => string.Empty
        };
    }

    private string NowText() => ServerClock.Now(_clock);

    /// <summary>Ubica la licencia principal del usuario (la vinculada más recientemente).</summary>
    public async Task<(LicenseRecord License, BindingRecord Binding)?> FindUserLicenseAsync(string userId, CancellationToken ct,
        string? deviceId = null)
    {
        var licenseId = await _db.QueryAsync(async (conn, token) =>
        {
            var sql = string.IsNullOrWhiteSpace(deviceId)
                ? """
                  SELECT l.id FROM licenses l
                  JOIN license_bindings b ON b.license_id = l.id
                  WHERE b.user_id = $user AND b.status = 'ACTIVE'
                  ORDER BY l.issued_utc DESC LIMIT 1;
                  """
                : """
                  SELECT l.id FROM licenses l
                  JOIN license_bindings b ON b.license_id = l.id
                  WHERE b.user_id = $user AND b.status = 'ACTIVE' AND b.device_id = $device
                  ORDER BY l.issued_utc DESC LIMIT 1;
                  """;
            await using var command = conn.Command(sql).Add("$user", userId);
            if (!string.IsNullOrWhiteSpace(deviceId)) command.Add("$device", deviceId.Trim());
            var active = await command.ScalarStringAsync(token).ConfigureAwait(false);
            if (active is not null) return active;

            // Sin vínculo activo (licencia revocada o equipo liberado) se devuelve la última licencia del
            // usuario para poder responder con el motivo real en lugar de un genérico «sin licencia».
            await using var fallback = conn.Command("""
                SELECT l.id FROM licenses l
                JOIN license_bindings b ON b.license_id = l.id
                WHERE b.user_id = $user
                ORDER BY l.issued_utc DESC LIMIT 1;
                """).Add("$user", userId);
            return await fallback.ScalarStringAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        if (licenseId is null) return null;

        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return null;

        var bindings = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, ct: ct).ConfigureAwait(false);
        // Con licencia multiequipo hay varios vínculos del mismo usuario: si el llamador indica el equipo,
        // se devuelve ese vínculo para que la evaluación sea del dispositivo correcto.
        var binding = (deviceId is null ? null : bindings.FirstOrDefault(item => item.UserId == userId && item.DeviceId == deviceId))
            ?? bindings.FirstOrDefault(item => item.UserId == userId);
        if (binding is not null) return (license, binding);

        // Sin vínculo activo se devuelve el último vínculo del usuario: el llamador informa del estado real
        // (revocada, equipo no vinculado…) en lugar de un 404 «sin licencia».
        var released = await _licenses.GetBindingsAsync(license.Id, onlyActive: false, ct: ct).ConfigureAwait(false);
        var last = released.Where(item => item.UserId == userId).OrderByDescending(item => item.BoundUtc).FirstOrDefault();
        return last is null ? null : (license, last);
    }

    /// <summary>Vista pública de una licencia (nunca incluye hash ni la key en claro).</summary>
    public async Task<LicenseView> ToViewAsync(LicenseRecord license, CancellationToken ct)
    {
        var bindings = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, ct: ct).ConfigureAwait(false);
        var binding = bindings.FirstOrDefault();
        var userName = binding is null ? null : (await _users.GetByIdAsync(binding.UserId, ct: ct).ConfigureAwait(false))?.UserName;
        return View(license, bindings.Count, binding?.UserId, userName, binding?.DeviceId);
    }

    public LicenseView View(LicenseRecord license, int activeDevices, string? userId, string? userName, string? deviceId)
    {
        var status = license.EffectiveStatus(_clock.GetUtcNow());
        return new LicenseView(
            license.Id,
            license.KeyMasked,
            license.Plan,
            license.DurationDays,
            TimeText.FormatUtc(license.ExpiresUtc),
            license.MaxDevices,
            status,
            TimeText.FormatUtc(license.IssuedUtc),
            license.IssuedBy,
            license.Note,
            license.LegacyKeyId,
            license.BindingRev,
            activeDevices,
            userId,
            userName,
            deviceId,
            status == LicenseStatus.Expired);
    }

    /// <summary>Reglas de uso: estado, caducidad y binding del equipo. Devuelve el motivo del rechazo.</summary>
    public (bool Ok, string Code, string Detail) EvaluateLicense(LicenseRecord license, BindingRecord? binding, string? deviceId)
    {
        var now = _clock.GetUtcNow();
        switch (license.Status)
        {
            case LicenseStatus.Revoked:
                return (false, "LICENSE_REVOKED", "La licencia ha sido revocada por el owner.");
            case LicenseStatus.Suspended:
                return (false, "LICENSE_SUSPENDED", "La licencia está suspendida temporalmente.");
        }

        if (license.ExpiresUtc is { } expires && expires <= now)
            return (false, "LICENSE_EXPIRED", "La licencia ha caducado. Activa una key de renovación.");

        if (binding is null)
            return (false, "DEVICE_NOT_BOUND", "Este equipo ya no está vinculado a la licencia.");
        if (binding.Status == BindingStatus.Blocked)
            return (false, "DEVICE_BLOCKED", "Este equipo está bloqueado para esta licencia.");
        if (binding.Status != BindingStatus.Active)
            return (false, "DEVICE_NOT_BOUND", "Este equipo ya no está vinculado a la licencia.");

        if (binding.DeviceId != deviceId)
            return (false, "DEVICE_MISMATCH", "El dispositivo de la sesión no coincide con el de la licencia.");

        return (true, string.Empty, string.Empty);
    }

    /// <summary>
    /// Registro: valida en BD que la key existe, está activa y tiene hueco de dispositivos antes de crear la
    /// cuenta; después la liga dentro de una transacción única (la comprobación se repite ahí).
    /// </summary>
    public async Task<ServiceResult<(LicenseRecord License, BindingRecord Binding)>> PrepareRegistrationAsync(
        string canonicalKey, string deviceId, CancellationToken ct)
    {
        var license = await _licenses.GetByKeyHashAsync(_keys.Hash(canonicalKey), ct: ct).ConfigureAwait(false);
        if (license is null)
            return ServiceResult<(LicenseRecord, BindingRecord)>.NotFound("KEY_NOT_FOUND",
                "La key no existe o no está emitida por el servidor. Revisa el código y pide una key nueva.");

        var now = _clock.GetUtcNow();
        switch (license.Status)
        {
            case LicenseStatus.Revoked:
                return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_REVOKED", "La licencia ha sido revocada por el owner.");
            case LicenseStatus.Suspended:
                return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_SUSPENDED", "La licencia está suspendida temporalmente.");
        }

        if (license.ExpiresUtc is { } expires && expires <= now)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_EXPIRED", "La licencia ha caducado.");

        var active = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, ct: ct).ConfigureAwait(false);
        var existing = active.FirstOrDefault(item => item.DeviceId == deviceId);
        if (existing is not null)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("DEVICE_ALREADY_REGISTERED",
                "Este equipo ya tiene una cuenta con esta key. Inicia sesión con tu usuario y contraseña.");

        // La licencia ya tiene dueño: no se abren cuentas nuevas sobre ella (mismo criterio que el login).
        if (active.Count > 0)
        {
            if (active.Count >= license.MaxDevices)
                return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_ALREADY_BOUND_TO_USER",
                    "La licencia ya está vinculada a otra cuenta y no admite más equipos. Libera el equipo desde el cliente o pide otra key.");

            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("KEY_IN_USE",
                "La key ya está en uso. Libera el equipo desde el cliente o compra otra key.");
        }

        return ServiceResult<(LicenseRecord, BindingRecord)>.Success((license, active.FirstOrDefault()!));
    }

    /// <summary>Liga una licencia existente a un usuario nuevo dentro de la transacción del llamador.</summary>
    public async Task<BindResult> BindRegisteredAsync(SqliteConnection conn, SqliteTransaction transaction,
        string licenseId, string userId, string deviceId, string? deviceLabel, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, conn, transaction, ct).ConfigureAwait(false);
        if (license is null)
            return new BindResult(false, 404, "KEY_NOT_FOUND", "La key no existe.", null, null);

        var now = _clock.GetUtcNow();
        var binding = await _licenses.GetBindingAsync(license.Id, deviceId, conn, transaction, ct).ConfigureAwait(false);
        if (binding is { Status: BindingStatus.Active })
            return new BindResult(false, 409, "DEVICE_ALREADY_REGISTERED", "Este equipo ya está registrado con esa key.", null, license);

        var active = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, conn, transaction, ct).ConfigureAwait(false);
        if (active.Any(item => item.UserId == userId))
            return new BindResult(false, 409, "KEY_ALREADY_BOUND", "Esa key ya está vinculada a este usuario.", null, license);

        if (active.Any(item => item.DeviceId == deviceId))
            return new BindResult(false, 409, "DEVICE_BELONGS_TO_OTHER_USER", "Este equipo está registrado con otra cuenta.", null, license);

        if (active.Count >= license.MaxDevices)
            return new BindResult(false, 409, "KEY_IN_USE", "La key ya está en uso en el número máximo de dispositivos.", null, license);

        if (binding is not null)
        {
            await _licenses.RebindAsync(conn, transaction, binding, userId, deviceLabel, ct).ConfigureAwait(false);
            await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, userId, license.Id,
                $"Alta en equipo {deviceId}", null, ct).ConfigureAwait(false);
            return new BindResult(true, 200, string.Empty, string.Empty, binding with { Status = BindingStatus.Active, UserId = userId }, license);
        }

        var created = new BindingRecord
        {
            Id = Guid.NewGuid().ToString("D"),
            LicenseId = license.Id,
            UserId = userId,
            DeviceId = deviceId,
            DeviceLabel = deviceLabel.Truncate(80),
            Status = BindingStatus.Active,
            BoundUtc = now,
            LastSeenUtc = now
        };
        await _licenses.InsertBindingAsync(conn, transaction, created, ct).ConfigureAwait(false);
        await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, userId, license.Id,
            $"Alta en equipo {deviceId}", null, ct).ConfigureAwait(false);
        return new BindResult(true, 200, string.Empty, string.Empty, created, license);
    }

    /// <summary>
    /// Garantiza que el equipo está ligado a la licencia y al usuario (lo crea si falta, sin consumir hueco
    /// extra cuando ya existe). Rechaza equipo bloqueado o ligado a otra cuenta.
    /// </summary>
    public async Task<BindResult> EnsureBindingAsync(string licenseId, string userId, string deviceId, string? deviceLabel, string? ip, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return new BindResult(false, 404, "LICENSE_NOT_FOUND", "La licencia no existe.", null, null);

        var existing = await _licenses.GetBindingAsync(license.Id, deviceId, ct: ct).ConfigureAwait(false);
        if (existing is { Status: BindingStatus.Blocked })
            return new BindResult(false, 403, "DEVICE_BLOCKED", "Este equipo está bloqueado para esta licencia.", null, license);
        if (existing is { Status: BindingStatus.Active } && existing.UserId != userId)
            return new BindResult(false, 403, "DEVICE_BELONGS_TO_OTHER_USER", "Este equipo está vinculado a otra cuenta.", null, license);
        if (existing is { Status: BindingStatus.Active })
            return new BindResult(true, 200, string.Empty, string.Empty, existing, license);

        var active = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, ct: ct).ConfigureAwait(false);
        if (active.Any(item => item.UserId == userId && item.DeviceId == deviceId))
            return new BindResult(true, 200, string.Empty, string.Empty, active.First(item => item.UserId == userId && item.DeviceId == deviceId), license);
        if (active.Count >= license.MaxDevices)
            return new BindResult(false, 409, "KEY_IN_USE", "La key ya está en uso en el número máximo de dispositivos.", null, license);

        // Equipo nuevo sobre una licencia que ya tiene dueño: se exige que sea el mismo usuario (multiequipo)
        // y que el dispositivo no esté ligado a otra cuenta.
        if (active.Count > 0 && !active.Any(item => item.UserId == userId))
            return new BindResult(false, 403, "DEVICE_BELONGS_TO_OTHER_USER", "La licencia pertenece a otra cuenta.", null, license);

        var now = _clock.GetUtcNow();
        try
        {
            return await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                var current = await _licenses.GetBindingAsync(license.Id, deviceId, conn, transaction, token).ConfigureAwait(false);
                if (current is { Status: BindingStatus.Active })
                {
                    return current.UserId == userId
                        ? new BindResult(true, 200, string.Empty, string.Empty, current, license)
                        : new BindResult(false, 403, "DEVICE_BELONGS_TO_OTHER_USER", "Este equipo está vinculado a otra cuenta.", null, license);
                }

                if (current is not null)
                {
                    await _licenses.RebindAsync(conn, transaction, current, userId, deviceLabel, token).ConfigureAwait(false);
                    return new BindResult(true, 200, string.Empty, string.Empty, current with { Status = BindingStatus.Active, UserId = userId, DeviceLabel = deviceLabel }, license);
                }

                var created = new BindingRecord
                {
                    Id = Guid.NewGuid().ToString("D"),
                    LicenseId = license.Id,
                    UserId = userId,
                    DeviceId = deviceId,
                    DeviceLabel = deviceLabel.Truncate(80),
                    Status = BindingStatus.Active,
                    BoundUtc = now,
                    LastSeenUtc = now
                };
                await _licenses.InsertBindingAsync(conn, transaction, created, token).ConfigureAwait(false);
                await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, userId, license.Id, $"Equipo {deviceId}", ip, token).ConfigureAwait(false);
                return new BindResult(true, 200, string.Empty, string.Empty, created, license);
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.IsUniqueViolation())
        {
            return new BindResult(false, 409, "BINDING_CONFLICT", "El equipo o el usuario ya tienen un vínculo con esa licencia.", null, license);
        }
    }

    public Task<IReadOnlyList<BindingRecord>> GetActiveBindingsAsync(string licenseId, CancellationToken ct) =>
        _licenses.GetBindingsAsync(licenseId, onlyActive: true, ct: ct);

    /// <summary>
    /// Renovación: key nueva sobre la licencia principal del usuario. Suma días a la fecha vigente
    /// (o fija la fecha indicada). Una key revocada o ya vinculada nunca se reutiliza.
    /// </summary>
    public async Task<ServiceResult<(LicenseRecord License, int AddedDays)>> RenewAsync(
        UserRecord user, string canonicalKey, DateTimeOffset? expiresUtc, CancellationToken ct)
    {
        var keyHash = _keys.Hash(canonicalKey);
        var now = _clock.GetUtcNow();

        try
        {
            return await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                var incoming = await _licenses.GetByKeyHashAsync(keyHash, conn, transaction, token).ConfigureAwait(false);
                if (incoming is not null)
                {
                    switch (incoming.Status)
                    {
                        case LicenseStatus.Revoked:
                            return ServiceResult<(LicenseRecord, int)>.Conflict("LICENSE_REVOKED", "La licencia ha sido revocada por el owner.");
                        case LicenseStatus.Suspended:
                            return ServiceResult<(LicenseRecord, int)>.Conflict("LICENSE_SUSPENDED", "La licencia está suspendida temporalmente.");
                    }

                    // ¿La key ya pertenece al usuario? Si no, solo vale si nadie más la está usando.
                    var boundToUser = await conn.Command("""
                        SELECT COUNT(*) FROM license_bindings WHERE license_id = $license AND user_id = $user;
                        """, transaction).Add("$license", incoming.Id).Add("$user", user.Id).ScalarLongAsync(token).ConfigureAwait(false);
                    if (boundToUser > 0)
                    {
                        // Reactivación idempotente con la key que ya es de la cuenta: no suma días ni cambia la
                        // fecha de expiración (evita días gratis al repetir la misma key).
                        var own = await _licenses.GetByIdAsync(incoming.Id, conn, transaction, token).ConfigureAwait(false) ?? incoming;
                        return ServiceResult<(LicenseRecord, int)>.Success((own, 0));
                    }

                    if (boundToUser == 0)
                    {
                        // Key nueva del lote: pasa a ser la licencia de la cuenta. Los días se suman sobre la
                        // licencia vigente y el hash adoptado es el de esta key (la anterior deja de valer).
                        var ownLicenseId = await conn.Command("""
                            SELECT l.id FROM licenses l
                            JOIN license_bindings b ON b.license_id = l.id
                            WHERE b.user_id = $user
                            ORDER BY b.rowid ASC LIMIT 1;
                            """, transaction).Add("$user", user.Id).ScalarStringAsync(token).ConfigureAwait(false);
                        var otherUse = await _licenses.CountActiveDevicesAsync(incoming.Id, conn, transaction, token).ConfigureAwait(false);
                        if (ownLicenseId is null || otherUse > 0)
                            return ServiceResult<(LicenseRecord, int)>.Conflict(otherUse > 0 ? "KEY_IN_USE" : "KEY_ALREADY_BOUND",
                                "Esa key ya está vinculada a una cuenta.");

                        await using (var drop = conn.Command("DELETE FROM licenses WHERE id = $id AND NOT EXISTS (SELECT 1 FROM license_bindings WHERE license_id = $id);", transaction)
                            .Add("$id", incoming.Id))
                        {
                            await drop.RunAsync(token).ConfigureAwait(false);
                        }

                        incoming = (await _licenses.GetByIdAsync(ownLicenseId, conn, transaction, token).ConfigureAwait(false)) ?? incoming;
                    }
                }

                var primaryId = await conn.Command("""
                    SELECT l.id FROM licenses l
                    JOIN license_bindings b ON b.license_id = l.id
                    WHERE b.user_id = $user
                    ORDER BY l.issued_utc DESC, b.rowid DESC LIMIT 1;
                    """, transaction).Add("$user", user.Id).ScalarStringAsync(token).ConfigureAwait(false);

                LicenseRecord? candidate;
                if (primaryId is null)
                {
                    candidate = new LicenseRecord
                    {
                        Id = Guid.NewGuid().ToString("D"),
                        KeyHash = keyHash,
                        KeyMasked = _keys.Mask(canonicalKey),
                        Plan = PlanNames.Custom,
                        MaxDevices = 1,
                        Status = LicenseStatus.Active,
                        IssuedUtc = now,
                        IssuedBy = "self-renewal"
                    };
                    await _licenses.InsertAsync(conn, transaction,
                        new LicenseRepository.NewLicense(candidate.Id, candidate.KeyHash, candidate.KeyMasked, candidate.Plan,
                            null, null, 1, "self-renewal", null, null), token).ConfigureAwait(false);
                }
                else
                {
                    candidate = await _licenses.GetByIdAsync(primaryId, conn, transaction, token).ConfigureAwait(false);
                    if (candidate is null)
                        return ServiceResult<(LicenseRecord, int)>.NotFound("LICENSE_NOT_FOUND", "No se encontró la licencia del usuario.");
                    if (candidate.Status == LicenseStatus.Revoked)
                        return ServiceResult<(LicenseRecord, int)>.Conflict("LICENSE_REVOKED", "La licencia ha sido revocada por el owner.");
                }

                var before = candidate.ExpiresUtc is { } currentExpiry && currentExpiry > now ? currentExpiry : now;
                var duration = expiresUtc.HasValue ? (int?)null : DefaultRenewalDays;
                var newExpiry = expiresUtc ?? before.AddDays(duration!.Value);
                if (newExpiry <= now) newExpiry = now.AddDays(1);

                await using (var update = conn.Command("""
                    UPDATE licenses SET key_hash = $hash, key_masked = $masked, expires_utc = $expires,
                           duration_days = COALESCE($duration, duration_days), expires_notified = 0,
                           status = 'ACTIVE', updated_at = $now
                    WHERE id = $id;
                    """, transaction)
                    .Add("$hash", keyHash).Add("$masked", _keys.Mask(canonicalKey)).Add("$expires", TimeText.FormatUtc(newExpiry))
                    .Add("$duration", duration).Add("$now", Text(now)).Add("$id", candidate.Id))
                {
                    await update.RunAsync(token).ConfigureAwait(false);
                }

                await _audit.WriteAsync(conn, transaction, AuditActions.LicenseRenewed, user.Id, candidate.Id,
                    $"Nueva expiración {TimeText.FormatUtc(newExpiry)}", null, token).ConfigureAwait(false);

                var addedDays = (int)Math.Round((newExpiry - before).TotalDays);
                return ServiceResult<(LicenseRecord, int)>.Success((candidate with
                {
                    ExpiresUtc = newExpiry,
                    KeyHash = keyHash,
                    KeyMasked = _keys.Mask(canonicalKey),
                    Status = LicenseStatus.Active
                }, addedDays));
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.IsUniqueViolation("key_hash"))
        {
            return ServiceResult<(LicenseRecord, int)>.Conflict("KEY_IN_USE", "Esa key ya está vinculada a otra cuenta.");
        }
    }

    private static string Text(DateTimeOffset value) => TimeText.FormatUtc(value);

    /// <summary>Emite un lote de keys con duración o fecha fija. Devuelve las keys en claro una sola vez.</summary>
    public async Task<ServiceResult<IReadOnlyList<IssuedKey>>> IssueBatchAsync(
        int count, string plan, int? durationDays, DateTimeOffset? expiresUtc, int maxDevices, string? note,
        string actor, string? ip, CancellationToken ct)
    {
        var existing = await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command("SELECT key_hash FROM licenses;");
            var set = new HashSet<string>(StringComparer.Ordinal);
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) set.Add(reader.GetString(0));
            return set;
        }, ct).ConfigureAwait(false);

        var keys = _keys.Generate(count, existing);
        var now = _clock.GetUtcNow();
        var expiry = expiresUtc ?? (durationDays is { } days ? now.AddDays(days) : null);
        var issued = new List<IssuedKey>(count);

        try
        {
            await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                foreach (var key in keys)
                {
                    var license = new LicenseRecord
                    {
                        Id = Guid.NewGuid().ToString("D"),
                        KeyHash = _keys.Hash(key),
                        KeyMasked = _keys.Mask(key),
                        Plan = plan,
                        DurationDays = durationDays,
                        ExpiresUtc = expiry,
                        MaxDevices = maxDevices,
                        Status = LicenseStatus.Active,
                        IssuedUtc = now,
                        IssuedBy = actor,
                        Note = note
                    };

                    await _licenses.InsertAsync(conn, transaction,
                        new LicenseRepository.NewLicense(license.Id, license.KeyHash, license.KeyMasked, plan,
                            durationDays, expiry, maxDevices, actor, note, null), token).ConfigureAwait(false);
                    await _audit.WriteAsync(conn, transaction, AuditActions.LicenseIssued, actor, license.Id,
                        $"Plan {plan}, {maxDevices} dispositivo(s), expira {TimeText.FormatUtc(expiry) ?? "nunca"}",
                        ip, token).ConfigureAwait(false);

                    _cache.Remember(license.Id, key);
                    issued.Add(new IssuedKey(key, View(license, 0, null, null, null)));
                }

                return issued;
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.IsUniqueViolation("key_hash"))
        {
            return ServiceResult<IReadOnlyList<IssuedKey>>.Conflict("KEY_DUPLICATE",
                "Se generó una key que ya existía; no se emitió ningún lote. Vuelve a intentarlo.");
        }

        return ServiceResult<IReadOnlyList<IssuedKey>>.Success(issued);
    }

    /// <summary>Importa tantas keys legadas CMZ1 como se indiquen; idempotente por <c>legacy_key_id</c>.</summary>
    public async Task<ServiceResult<LegacyImportResult>> ImportLegacyAsync(
        IReadOnlyList<LegacyImportItem> items, string actor, string? ip, CancellationToken ct)
    {
        if (items.Count is < 1 or > 200)
            return ServiceResult<LegacyImportResult>.BadRequest("INVALID_COUNT", "Se pueden importar entre 1 y 200 keys por petición.");

        var now = _clock.GetUtcNow();
        var results = new List<LegacyImportRow>(items.Count);

        foreach (var item in items)
        {
            if (!LegacyKeyVerifier.TryVerify(item.Code, now, out var payload, out var error))
            {
                results.Add(new LegacyImportRow(item.Code, null, null, "rejected", LegacyErrorText(error)));
                continue;
            }

            var keyId = string.IsNullOrWhiteSpace(item.KeyId) ? payload.KeyId : item.KeyId.Trim().ToUpperInvariant();
            if (!keyId.Equals(payload.KeyId, StringComparison.OrdinalIgnoreCase))
            {
                results.Add(new LegacyImportRow(item.Code, keyId, null, "rejected", "El keyId no coincide con la firma de la key."));
                continue;
            }

            var plan = payload.Plan == LegacyKeyVerifier.PlanLifetime ? PlanNames.Lifetime : PlanNames.Weekly;
            var durationDays = payload.Plan == LegacyKeyVerifier.PlanWeekly ? payload.DurationDays : (int?)null;
            var expires = item.ExpiresUtc ?? (durationDays is { } days ? now.AddDays(days) : null);
            var key = _keys.Generate(1)[0];

            try
            {
                var outcome = await _db.InTransactionAsync(async (conn, transaction, token) =>
                {
                    var existing = await _licenses.GetByLegacyKeyIdAsync(keyId, conn, transaction, token).ConfigureAwait(false);
                    if (existing is not null)
                    {
                        // La key CKU solo existe en claro durante la ventana de memoria; en una importación
                        // idempotente se devuelve solo si sigue disponible. Nunca se reconstruye.
                        var cached = _cache.Snapshot().TryGetValue(existing.Id, out var known) ? known : null;
                        return new LegacyImportRow(item.Code, keyId, cached, "existing",
                            cached is null ? "Ya importada; la key CKU no se puede volver a mostrar." : "Ya importada anteriormente.");
                    }

                    var license = new LicenseRecord
                    {
                        Id = Guid.NewGuid().ToString("D"),
                        KeyHash = _keys.Hash(key),
                        KeyMasked = _keys.Mask(key),
                        Plan = plan,
                        DurationDays = durationDays,
                        ExpiresUtc = expires,
                        MaxDevices = 1,
                        Status = LicenseStatus.Active,
                        IssuedUtc = payload.IssuedAtUtc,
                        IssuedBy = "import-legacy",
                        Note = item.Note ?? "Importada desde key CMZ1",
                        LegacyKeyId = keyId
                    };
                    await _licenses.InsertAsync(conn, transaction,
                        new LicenseRepository.NewLicense(license.Id, license.KeyHash, license.KeyMasked, plan,
                            durationDays, expires, 1, "import-legacy", license.Note, keyId), token).ConfigureAwait(false);
                    await _audit.WriteAsync(conn, transaction, AuditActions.LicenseImportedLegacy, actor, license.Id,
                        $"Key CMZ1 {keyId} importada (emitida {TimeText.FormatUtc(payload.IssuedAtUtc)})", ip, token).ConfigureAwait(false);
                    return new LegacyImportRow(item.Code, keyId, key, "imported", $"Plan {plan}, expira {TimeText.FormatUtc(expires) ?? "nunca"}");
                }, ct).ConfigureAwait(false);

                if (outcome.Status == "imported" && outcome.Key is not null)
                {
                    var importedId = await _db.QueryAsync(async (conn, token) =>
                    {
                        await using var command = conn.Command("SELECT id FROM licenses WHERE legacy_key_id = $id;")
                            .Add("$id", keyId);
                        return await command.ScalarStringAsync(token).ConfigureAwait(false);
                    }, ct).ConfigureAwait(false);
                    if (importedId is not null) _cache.Remember(importedId, outcome.Key);
                }

                results.Add(outcome);
            }
            catch (Exception ex) when (ex.IsUniqueViolation())
            {
                results.Add(new LegacyImportRow(item.Code, keyId, null, "rejected", "La key generada colisionó con una existente; reintenta."));
            }
        }

        return ServiceResult<LegacyImportResult>.Success(new LegacyImportResult(results));
    }

    private static string LegacyErrorText(LegacyKeyError error) => error switch
    {
        LegacyKeyError.Malformed => "Formato CMZ1 no válido.",
        LegacyKeyError.BadSignature => "La firma ECDSA de la key no es válida.",
        LegacyKeyError.UnsupportedVersion => "Versión de key no soportada.",
        LegacyKeyError.UnknownPlan => "Plan desconocido.",
        LegacyKeyError.InvalidDuration => "La duración no corresponde al plan.",
        LegacyKeyError.IssuedInFuture => "La fecha de emisión está en el futuro.",
        _ => "Key no válida."
    };

    /// <summary>Suspende una licencia (revoca sus sesiones). 409 si está revocada.</summary>
    public Task<ServiceResult<LicenseView>> SuspendAsync(string licenseId, string actor, string? ip, CancellationToken ct) =>
        ChangeStatusAsync(licenseId, LicenseStatus.Suspended, LicenseStatus.Active, AuditActions.LicenseSuspended, actor, ip, ct);

    /// <summary>Reactiva una licencia suspendida. No permite revivir una revocada ni una caducada.</summary>
    public Task<ServiceResult<LicenseView>> ActivateStatusAsync(string licenseId, string actor, string? ip, CancellationToken ct) =>
        ChangeStatusAsync(licenseId, LicenseStatus.Active, LicenseStatus.Suspended, AuditActions.LicenseActivated, actor, ip, ct);

    private async Task<ServiceResult<LicenseView>> ChangeStatusAsync(
        string licenseId, string newStatus, string requiredStatus, string action, string actor, string? ip, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "La licencia no existe.");

        if (license.Status == LicenseStatus.Revoked)
            return ServiceResult<LicenseView>.Conflict("LICENSE_REVOKED", "La licencia está revocada de forma permanente e irreversible.");

        if (newStatus == LicenseStatus.Active && license.ExpiresUtc is { } expires && expires <= _clock.GetUtcNow())
            return ServiceResult<LicenseView>.Conflict("LICENSE_EXPIRED", "La licencia ha caducado; amplía la fecha o emite una key nueva.");

        if (license.Status != requiredStatus)
        {
            var detail = license.Status == newStatus
                ? $"La licencia ya está en estado {newStatus}."
                : $"La licencia está en estado {license.Status}, no se puede pasar a {newStatus}.";
            return ServiceResult<LicenseView>.Conflict("LICENSE_STATE_INVALID", detail);
        }

        await _licenses.UpdateStatusAsync(license.Id, newStatus, ct).ConfigureAwait(false);
        if (newStatus == LicenseStatus.Suspended)
            await _licenses.InvalidateSessionsAsync(license.Id, null, ct).ConfigureAwait(false);

        await _audit.WriteAsync(action, actor, license.Id, $"Estado {license.Status} -> {newStatus}", ip, ct).ConfigureAwait(false);

        var updated = await _licenses.GetByIdAsync(license.Id, ct: ct).ConfigureAwait(false) ?? license;
        return ServiceResult<LicenseView>.Success(await ToViewAsync(updated, ct).ConfigureAwait(false));
    }

    /// <summary>
    /// Amplía la vigencia de una licencia (días adicionales, fecha fija o vitalicia) y permite actualizar la
    /// nota. Una licencia revocada no se puede ampliar; una expirada vuelve a ACTIVE si la nueva fecha es futura.
    /// </summary>
    public async Task<ServiceResult<LicenseView>> ExtendAsync(string licenseId, int? addDays, DateTimeOffset? expiresUtc,
        bool lifetime, string? note, string actor, string? ip, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "La licencia no existe.");
        if (license.Status == LicenseStatus.Revoked)
            return ServiceResult<LicenseView>.Conflict("LICENSE_REVOKED", "Una licencia revocada no se puede ampliar ni reactivar.");
        if (!lifetime && addDays is null && expiresUtc is null && note is null)
            return ServiceResult<LicenseView>.BadRequest("NO_CHANGES", "Indica días a añadir, nueva fecha, vitalicia o una nota.");
        if (addDays is < 1 or > 3650)
            return ServiceResult<LicenseView>.BadRequest("INVALID_DURATION", "addDays debe estar entre 1 y 3650.");
        if (note is { Length: > 300 })
            return ServiceResult<LicenseView>.BadRequest("NOTE_TOO_LONG", "La nota no puede superar 300 caracteres.");

        var now = _clock.GetUtcNow();
        if (expiresUtc is { } fixedExpiry && fixedExpiry <= now)
            return ServiceResult<LicenseView>.BadRequest("INVALID_EXPIRY", "La nueva fecha de expiración debe estar en el futuro.");

        var newExpiry = license.ExpiresUtc;
        int? newDuration = license.DurationDays;
        if (lifetime)
        {
            newExpiry = null;
            newDuration = null;
        }
        else if (expiresUtc is { } chosen)
        {
            newExpiry = chosen;
            newDuration = null;
        }
        else if (addDays is { } days)
        {
            var baseline = license.ExpiresUtc is { } current && current > now ? current : now;
            newExpiry = baseline.AddDays(days);
            newDuration = license.DurationDays is { } existing ? existing + days : days;
        }

        var newStatus = license.Status;
        if (license.Status == LicenseStatus.Expired && newExpiry is { } expiry && expiry > now)
            newStatus = LicenseStatus.Active;
        if (license.Status == LicenseStatus.Expired && newExpiry is null)
            newStatus = LicenseStatus.Active;

        await _db.ExecuteAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "UPDATE licenses SET expires_utc = $expires, duration_days = $duration, status = $status, " +
                "expires_notified = 0, note = COALESCE($note, note), updated_at = $now WHERE id = $id;")
                .Add("$expires", TimeText.FormatUtc(newExpiry)).Add("$duration", newDuration).Add("$status", newStatus)
                .Add("$note", string.IsNullOrWhiteSpace(note) ? null : note.Trim()).Add("$now", NowText()).Add("$id", license.Id);
            await command.RunAsync(token).ConfigureAwait(false);
        }, ct).ConfigureAwait(false);

        await _audit.WriteRichAsync(new AuditWrite(AuditActions.LicenseExtended, actor, license.Id,
            $"Vigencia actualizada: {(newExpiry is null ? "vitalicia" : TimeText.FormatUtc(newExpiry))}" +
            (license.Status != newStatus ? $" · estado {license.Status} -> {newStatus}" : string.Empty), ip,
            Category: AuditCategories.Licenses, OldValue: license.ExpiresUtc is null ? "lifetime" : TimeText.FormatUtc(license.ExpiresUtc),
            NewValue: newExpiry is null ? "lifetime" : TimeText.FormatUtc(newExpiry), Reason: note), ct).ConfigureAwait(false);

        var updated = await _licenses.GetByIdAsync(license.Id, ct: ct).ConfigureAwait(false) ?? license;
        return ServiceResult<LicenseView>.Success(await ToViewAsync(updated, ct).ConfigureAwait(false));
    }

    /// <summary>Revoca permanentemente: libera bindings, revoca sesiones y bloquea el estado para siempre.</summary>
    public async Task<ServiceResult<LicenseView>> RevokeAsync(string licenseId, string actor, string? ip, CancellationToken ct, string? reason = null)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "La licencia no existe.");

        if (license.Status != LicenseStatus.Revoked)
        {
            await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                await using (var command = conn.Command(
                    "UPDATE licenses SET status = 'REVOKED', updated_at = $now WHERE id = $id;", transaction)
                    .Add("$now", NowText()).Add("$id", license.Id))
                {
                    await command.RunAsync(token).ConfigureAwait(false);
                }

                await using (var bindings = conn.Command(
                    "UPDATE license_bindings SET status = 'RELEASED' WHERE license_id = $id AND status = 'ACTIVE';", transaction)
                    .Add("$id", license.Id))
                {
                    await bindings.RunAsync(token).ConfigureAwait(false);
                }

                await using (var sessions = conn.Command("UPDATE sessions SET revoked = 1 WHERE license_id = $id;", transaction)
                    .Add("$id", license.Id))
                {
                    await sessions.RunAsync(token).ConfigureAwait(false);
                }

                await _audit.WriteRichAsync(conn, transaction, new AuditWrite(AuditActions.LicenseRevoked, actor, license.Id,
                    "Revocación permanente; bindings liberados y sesiones revocadas", ip, Category: AuditCategories.Licenses,
                    OldValue: license.Status, NewValue: LicenseStatus.Revoked, Result: "success",
                    Reason: string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()), token).ConfigureAwait(false);
                return 0;
            }, ct).ConfigureAwait(false);
        }

        var updated = await _licenses.GetByIdAsync(license.Id, ct: ct).ConfigureAwait(false) ?? license;
        return ServiceResult<LicenseView>.Success(await ToViewAsync(updated, ct).ConfigureAwait(false));
    }

    /// <summary>Libera los bindings de la licencia (todos o uno concreto) e invalida sus sesiones.</summary>
    public async Task<ServiceResult<LicenseView>> UnbindAsync(string licenseId, string? deviceId, string actor, string? ip, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "La licencia no existe.");

        if (string.IsNullOrWhiteSpace(deviceId))
        {
            var released = await _licenses.ReleaseAllAsync(license.Id, ct).ConfigureAwait(false);
            await _audit.WriteAsync(AuditActions.LicenseUnbound, actor, license.Id, $"{released} vínculo(s) liberado(s)", ip, ct).ConfigureAwait(false);
        }
        else
        {
            var binding = await _licenses.GetBindingAsync(license.Id, deviceId.Trim(), ct: ct).ConfigureAwait(false);
            if (binding is null || binding.Status != BindingStatus.Active)
                return ServiceResult<LicenseView>.NotFound("BINDING_NOT_FOUND", "El dispositivo no está vinculado a esa licencia.");

            await _licenses.ReleaseByDeviceAsync(license.Id, binding.DeviceId, ct).ConfigureAwait(false);
            await _audit.WriteAsync(AuditActions.LicenseUnbound, actor, license.Id, $"Equipo {binding.DeviceId} liberado", ip, ct).ConfigureAwait(false);
        }

        var updated = await _licenses.GetByIdAsync(license.Id, ct: ct).ConfigureAwait(false) ?? license;
        return ServiceResult<LicenseView>.Success(await ToViewAsync(updated, ct).ConfigureAwait(false));
    }

    /// <summary>Vincula una licencia existente a un usuario desde el panel (sin auto-registro).</summary>
    /// <summary>
    /// Garantiza en cada arranque la key de acceso del owner de arranque. Solo guarda su hash SHA-256 y
    /// crea un vínculo pendiente <c>owner:…</c> que el cliente reclama en el primer equipo real. Si la key
    /// ya existe respeta su estado y sus vínculos: nunca resucita una licencia revocada ni pisa a otro usuario.
    /// </summary>
    public async Task EnsureBootstrapOwnerKeyAsync(UserRecord owner, CancellationToken ct = default)
    {
        if (!owner.IsOwner) return;

        await _db.InTransactionAsync(async (conn, transaction, token) =>
        {
            var now = _clock.GetUtcNow();
            var existing = await _licenses.GetByKeyHashAsync(BootstrapOwnerKeyHash, conn, transaction, token).ConfigureAwait(false);
            if (existing is null)
            {
                var licenseId = Guid.NewGuid().ToString("D");
                await _licenses.InsertAsync(conn, transaction, new LicenseRepository.NewLicense(
                    licenseId, BootstrapOwnerKeyHash, BootstrapOwnerKeyMask, PlanNames.Lifetime, null, null, 1,
                    "owner-bootstrap", $"Key de acceso del owner {owner.UserName}", null), token).ConfigureAwait(false);
                await _licenses.InsertBindingAsync(conn, transaction, new BindingRecord
                {
                    Id = Guid.NewGuid().ToString("D"),
                    LicenseId = licenseId,
                    UserId = owner.Id,
                    DeviceId = "owner:" + licenseId[..8],
                    DeviceLabel = "Vinculación pendiente del owner",
                    Status = BindingStatus.Active,
                    BoundUtc = now,
                    LastSeenUtc = now
                }, token).ConfigureAwait(false);
                await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, "sistema", licenseId,
                    $"Key del owner creada y asignada a {owner.UserName}", null, token).ConfigureAwait(false);
                return true;
            }

            if (existing.Status != LicenseStatus.Active) return false;
            if (existing.ExpiresUtc is { } expires && expires <= now) return false;

            var active = await _licenses.GetBindingsAsync(existing.Id, onlyActive: true, conn, transaction, token).ConfigureAwait(false);
            if (active.Any(item => item.UserId != owner.Id)) return false;
            if (active.Any(item => item.UserId == owner.Id)) return false;
            if (active.Count >= existing.MaxDevices) return false;

            await _licenses.InsertBindingAsync(conn, transaction, new BindingRecord
            {
                Id = Guid.NewGuid().ToString("D"),
                LicenseId = existing.Id,
                UserId = owner.Id,
                DeviceId = "owner:" + existing.Id[..8],
                DeviceLabel = "Vinculación pendiente del owner",
                Status = BindingStatus.Active,
                BoundUtc = now,
                LastSeenUtc = now
            }, token).ConfigureAwait(false);
            await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, "sistema", existing.Id,
                $"Key del owner reasignada a {owner.UserName}", null, token).ConfigureAwait(false);
            return true;
        }, ct).ConfigureAwait(false);
    }

    /// <summary>
    /// Reclama para el owner una key (o su licencia vinculada) en el equipo real del cliente. Si el panel
    /// creó un vínculo manual <c>owner:…</c>, se reasigna a ese equipo; si la key está libre, se vincula.
    /// Solo el owner puede usar esta vía y nunca pisa vínculos activos de otra cuenta.
    /// </summary>
    public async Task<ServiceResult<(LicenseRecord License, BindingRecord Binding)>> ClaimOwnerBindingAsync(
        UserRecord owner, string? canonicalKey, string deviceId, string? deviceLabel, string? ip, CancellationToken ct)
    {
        if (!owner.IsOwner)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Forbidden("OWNER_ONLY", "Solo el owner puede reclamar esta key.");
        if (owner.IsBlocked)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Forbidden("USER_BLOCKED", "La cuenta está bloqueada.");
        if (owner.IsSuspended)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Forbidden("USER_SUSPENDED", "La cuenta está suspendida.");
        if (string.IsNullOrWhiteSpace(deviceId))
            return ServiceResult<(LicenseRecord, BindingRecord)>.BadRequest("INVALID_DEVICE", "Falta el identificador del equipo.");
        var device = deviceId.Trim();

        LicenseRecord? license;
        if (!string.IsNullOrWhiteSpace(canonicalKey))
        {
            license = await _licenses.GetByKeyHashAsync(_keys.Hash(canonicalKey), ct: ct).ConfigureAwait(false);
            if (license is null)
                return ServiceResult<(LicenseRecord, BindingRecord)>.NotFound("KEY_NOT_FOUND", "La key no existe.");
        }
        else
        {
            // Prioriza el vínculo de este mismo equipo o una key pendiente del owner (owner:…), para poder
            // reclamar otra key aunque la licencia principal ya esté ocupada en otro equipo.
            var activeBindings = await _licenses.GetActiveBindingsForUserAsync(owner.Id, ct).ConfigureAwait(false);
            var selected = activeBindings.FirstOrDefault(item => item.DeviceId == device)
                ?? activeBindings.FirstOrDefault(item => item.DeviceId.StartsWith("owner:", StringComparison.Ordinal));
            if (selected is not null)
            {
                license = await _licenses.GetByIdAsync(selected.LicenseId, ct: ct).ConfigureAwait(false);
                if (license is null)
                    return ServiceResult<(LicenseRecord, BindingRecord)>.NotFound("LICENSE_NOT_FOUND", "La cuenta no tiene ninguna licencia vinculada.");
            }
            else
            {
                var pair = await FindUserLicenseAsync(owner.Id, ct).ConfigureAwait(false);
                if (pair is null)
                    return ServiceResult<(LicenseRecord, BindingRecord)>.NotFound("LICENSE_NOT_FOUND", "La cuenta no tiene ninguna licencia vinculada.");
                license = pair.Value.License;
            }
        }

        if (license.Status == LicenseStatus.Revoked)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_REVOKED", "La licencia ha sido revocada.");
        if (license.Status == LicenseStatus.Suspended)
            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_SUSPENDED", "La licencia está suspendida temporalmente.");
        if (license.ExpiresUtc is { } expires && expires <= _clock.GetUtcNow())
            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("LICENSE_EXPIRED", "La licencia ha caducado.");

        try
        {
            return await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                var active = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, conn, transaction, token).ConfigureAwait(false);
                if (active.Any(item => item.UserId != owner.Id))
                    return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("KEY_IN_USE",
                        "La key ya está vinculada a otra cuenta.");

                var same = active.FirstOrDefault(item => item.UserId == owner.Id && item.DeviceId == device);
                if (same is not null)
                    return ServiceResult<(LicenseRecord, BindingRecord)>.Success((license, same));

                var placeholder = active.FirstOrDefault(item => item.UserId == owner.Id
                    && item.DeviceId.StartsWith("owner:", StringComparison.Ordinal));
                if (placeholder is not null)
                {
                    await _licenses.ChangeBindingDeviceAsync(conn, transaction, placeholder, device, deviceLabel ?? "Equipo del owner", token).ConfigureAwait(false);
                    await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, owner.UserName, license.Id,
                        $"Key del owner reclamada en el equipo {device}", ip, token).ConfigureAwait(false);
                    var updated = placeholder with
                    {
                        DeviceId = device,
                        DeviceLabel = deviceLabel ?? placeholder.DeviceLabel,
                        Status = BindingStatus.Active,
                        LastSeenUtc = _clock.GetUtcNow()
                    };
                    return ServiceResult<(LicenseRecord, BindingRecord)>.Success((license, updated));
                }

                if (active.Count >= license.MaxDevices)
                    return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("KEY_IN_USE",
                        "La licencia ya está en uso en el número máximo de dispositivos.");

                var now = _clock.GetUtcNow();
                var binding = new BindingRecord
                {
                    Id = Guid.NewGuid().ToString("D"),
                    LicenseId = license.Id,
                    UserId = owner.Id,
                    DeviceId = device,
                    DeviceLabel = (deviceLabel ?? "Equipo del owner").Truncate(80),
                    Status = BindingStatus.Active,
                    BoundUtc = now,
                    LastSeenUtc = now
                };
                await _licenses.InsertBindingAsync(conn, transaction, binding, token).ConfigureAwait(false);
                await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, owner.UserName, license.Id,
                    $"Key del owner vinculada al equipo {device}", ip, token).ConfigureAwait(false);
                return ServiceResult<(LicenseRecord, BindingRecord)>.Success((license, binding));
            }, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex.IsUniqueViolation())
        {
            return ServiceResult<(LicenseRecord, BindingRecord)>.Conflict("BINDING_CONFLICT",
                "El equipo ya está vinculado a otra licencia de esta cuenta.");
        }
    }

    public async Task<ServiceResult<LicenseView>> BindToUserAsync(string licenseId, string userId, string? deviceId, string actor, string? ip, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "La licencia no existe.");

        if (license.Status == LicenseStatus.Revoked)
            return ServiceResult<LicenseView>.Conflict("LICENSE_REVOKED", "La licencia está revocada.");

        var user = await _users.GetByIdAsync(userId, ct: ct).ConfigureAwait(false);
        if (user is null) return ServiceResult<LicenseView>.NotFound("USER_NOT_FOUND", "El usuario no existe.");

        var manualDevice = string.IsNullOrWhiteSpace(deviceId) ? "owner:" + license.Id[..8] : deviceId.Trim();

        try
        {
            var bound = await _db.InTransactionAsync(async (conn, transaction, token) =>
            {
                var active = await _licenses.GetBindingsAsync(license.Id, onlyActive: true, conn, transaction, token).ConfigureAwait(false);

                // Si el equipo ya está ligado a esta licencia y a este usuario, no consume hueco nuevo.
                var already = active.FirstOrDefault(item => item.UserId == user.Id && item.DeviceId == manualDevice);
                if (already is not null) return true;

                // El owner puede ceder huecos adicionales al mismo usuario (multiequipo); solo se bloquea
                // cuando la licencia pertenece a otra cuenta.
                if (active.Count > 0 && active.All(item => item.UserId != user.Id)) return false;
                if (active.Count >= license.MaxDevices) return false;

                var binding = await _licenses.GetBindingAsync(license.Id, manualDevice, conn, transaction, token).ConfigureAwait(false);
                var now = _clock.GetUtcNow();
                if (binding is null)
                {
                    await _licenses.InsertBindingAsync(conn, transaction, new BindingRecord
                    {
                        Id = Guid.NewGuid().ToString("D"),
                        LicenseId = license.Id,
                        UserId = user.Id,
                        DeviceId = manualDevice,
                        DeviceLabel = string.IsNullOrWhiteSpace(deviceId) ? "Vinculación manual del owner" : null,
                        Status = BindingStatus.Active,
                        BoundUtc = now,
                        LastSeenUtc = now
                    }, token).ConfigureAwait(false);
                }
                else
                {
                    await _licenses.RebindAsync(conn, transaction, binding, user.Id, binding.DeviceLabel, token).ConfigureAwait(false);
                }

                await _audit.WriteAsync(conn, transaction, AuditActions.LicenseBound, actor, license.Id,
                    $"Vinculada manualmente a {user.UserName} ({manualDevice})", ip, token).ConfigureAwait(false);
                return true;
            }, ct).ConfigureAwait(false);

            if (!bound)
                return ServiceResult<LicenseView>.Conflict("KEY_IN_USE", "La key ya está en uso en el número máximo de dispositivos.");
        }
        catch (Exception ex) when (ex.IsUniqueViolation())
        {
            return ServiceResult<LicenseView>.Conflict("BINDING_CONFLICT", "El usuario o el equipo ya tienen un vínculo con esa licencia.");
        }

        var updated = await _licenses.GetByIdAsync(license.Id, ct: ct).ConfigureAwait(false) ?? license;
        return ServiceResult<LicenseView>.Success(await ToViewAsync(updated, ct).ConfigureAwait(false));
    }

    /// <summary>Cambia el límite de dispositivos (1..10) de una licencia existente.</summary>
    public async Task<ServiceResult<LicenseView>> SetMaxDevicesAsync(string licenseId, int maxDevices, string actor, string? ip, CancellationToken ct)
    {
        var license = await _licenses.GetByIdAsync(licenseId, ct: ct).ConfigureAwait(false);
        if (license is null) return ServiceResult<LicenseView>.NotFound("LICENSE_NOT_FOUND", "La licencia no existe.");
        if (maxDevices is < 1 or > 10) return ServiceResult<LicenseView>.BadRequest("INVALID_MAX_DEVICES", "maxDevices debe estar entre 1 y 10.");

        await _licenses.SetMaxDevicesAsync(license.Id, maxDevices, ct).ConfigureAwait(false);
        await _audit.WriteAsync(AuditActions.LicenseMaxDevicesChanged, actor, license.Id, $"{license.MaxDevices} -> {maxDevices}", ip, ct).ConfigureAwait(false);

        var updated = await _licenses.GetByIdAsync(license.Id, ct: ct).ConfigureAwait(false) ?? license;
        return ServiceResult<LicenseView>.Success(await ToViewAsync(updated, ct).ConfigureAwait(false));
    }

    /// <summary>Caduca en bloque las licencias vencidas y deja rastro en auditoría.</summary>
    public async Task<int> ExpireDueAsync(CancellationToken ct)
    {
        var due = await _db.QueryAsync(async (conn, token) =>
        {
            await using var command = conn.Command(
                "SELECT id FROM licenses WHERE status = 'ACTIVE' AND expires_utc IS NOT NULL AND expires_utc <= $now;")
                .Add("$now", NowText());
            var list = new List<string>();
            await using var reader = await command.ExecuteReaderAsync(token).ConfigureAwait(false);
            while (await reader.ReadAsync(token).ConfigureAwait(false)) list.Add(reader.GetString(0));
            return list;
        }, ct).ConfigureAwait(false);

        var expired = await _licenses.ExpireDueAsync(ct).ConfigureAwait(false);
        foreach (var id in due)
        {
            await _audit.WriteAsync(AuditActions.LicenseExpired, "sistema", id, "Caducidad automática", null, ct).ConfigureAwait(false);
            await _licenses.InvalidateSessionsAsync(id, null, ct).ConfigureAwait(false);
        }

        return expired;
    }
}

public sealed record LegacyImportRow(string? Code, string? KeyId, string? Key, string Status, string? Detail);

public sealed record LegacyImportResult(IReadOnlyList<LegacyImportRow> Results);
