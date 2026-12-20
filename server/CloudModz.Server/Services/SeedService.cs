using System.Text.Json;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

/// <summary>
/// Instalación inicial del owner:
/// 1) Garantiza la cuenta owner de arranque <c>FuckFivem</c>. Si el owner aún no ha cambiado su contraseña
///    desde el panel (no existe auditoría <c>OWNER_PASSWORD_CHANGED</c> para esa cuenta), la contraseña de
///    arranque queda aplicada; si ya la cambió, se respeta la nueva.
/// 2) Si existen <c>CLOUDMODZ_OWNER_USER</c>/<c>CLOUDMODZ_OWNER_PASSWORD</c>, crea/rota ese owner adicional
///    (salvo que sea la misma cuenta de arranque, para no pisar el cambio hecho desde el panel).
/// </summary>
public sealed class SeedService
{
    private const string BootstrapUserName = "FuckFivem";
    private const string BootstrapPassword = "Kata_0815";

    private readonly UserRepository _users;
    private readonly PasswordHasher _hasher;
    private readonly AuditRepository _audit;
    private readonly ContentRepository _content;
    private readonly LicenseService _licenses;
    private readonly ServerOptions _options;
    private readonly ILogger<SeedService> _logger;

    public SeedService(UserRepository users, PasswordHasher hasher, AuditRepository audit, ContentRepository content,
        LicenseService licenses, ServerOptions options, ILogger<SeedService> logger)
    {
        _users = users;
        _hasher = hasher;
        _audit = audit;
        _content = content;
        _licenses = licenses;
        _options = options;
        _logger = logger;
    }

    public async Task EnsureOwnerAsync(IHostEnvironment environment, CancellationToken ct = default)
    {
        await EnsureBootstrapOwnerAsync(ct).ConfigureAwait(false);
        var bootstrapOwner = await _users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(BootstrapUserName), ct).ConfigureAwait(false);
        if (bootstrapOwner is not null)
            await _licenses.EnsureBootstrapOwnerKeyAsync(bootstrapOwner, ct).ConfigureAwait(false);
        await SeedOptimizationCatalogAsync(ct).ConfigureAwait(false);

        var envUser = _options.OwnerUserName;
        var envPassword = _options.OwnerPassword;
        if (string.IsNullOrWhiteSpace(envUser) || string.IsNullOrWhiteSpace(envPassword))
        {
            _logger.LogWarning(
                "Sin CLOUDMODZ_OWNER_USER/CLOUDMODZ_OWNER_PASSWORD: el acceso de owner usa la cuenta de arranque {User}. " +
                "Cambia su contraseña desde el panel (Cuenta) tras el primer acceso.", BootstrapUserName);
            return;
        }

        if (string.Equals(TextRules.NormalizeUserName(envUser), TextRules.NormalizeUserName(BootstrapUserName), StringComparison.Ordinal))
        {
            _logger.LogInformation("CLOUDMODZ_OWNER_USER coincide con la cuenta de arranque; no se rota su contraseña desde el entorno.");
            return;
        }

        var existing = await _users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(envUser), ct).ConfigureAwait(false);
        if (existing is null)
        {
            var nameError = TextRules.ValidateUserName(envUser);
            if (nameError is not null) throw new InvalidOperationException("CLOUDMODZ_OWNER_USER no es válido: " + nameError);
            var passwordError = TextRules.ValidatePassword(envPassword);
            if (passwordError is not null) throw new InvalidOperationException("CLOUDMODZ_OWNER_PASSWORD no es válida: " + passwordError);

            var hash = _hasher.Hash(envPassword);
            var now = _options.TimeProvider.GetUtcNow();
            var owner = new UserRecord
            {
                Id = Guid.NewGuid().ToString("D"),
                UserName = envUser.Trim(),
                UserNameNorm = TextRules.NormalizeUserName(envUser),
                PasswordHash = hash.Hash,
                PasswordSalt = hash.Salt,
                Iterations = hash.Iterations,
                CreatedUtc = now,
                LastSeenUtc = now,
                IsOwner = true,
                IsBlocked = false
            };
            await _users.InsertAsync(owner, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite(AuditActions.OwnerSeed, "sistema", owner.UserName,
                "Owner inicial creado desde variables de entorno", Category: AuditCategories.Authentication, Role: "owner"), ct)
                .ConfigureAwait(false);
            _logger.LogInformation("Owner inicial creado: {User}.", owner.UserName);
        }
        else if (existing.IsOwner && !_hasher.Verify(envPassword, existing.PasswordHash, existing.PasswordSalt, existing.Iterations))
        {
            var hash = _hasher.Hash(envPassword);
            await _users.UpdatePasswordAsync(existing.Id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite("OWNER_PASSWORD_ROTATED", "sistema", existing.UserName,
                "Contraseña actualizada desde CLOUDMODZ_OWNER_PASSWORD", Category: AuditCategories.Authentication, Role: "owner"), ct)
                .ConfigureAwait(false);
            _logger.LogInformation("Contraseña del owner {User} actualizada desde variables de entorno.", existing.UserName);
        }
    }

    /// <summary>
    /// Crea o repara la cuenta owner de arranque. Es idempotente y se ejecuta en cada inicio y tras restaurar
    /// una copia, para que nunca haya un servidor sin owner recuperable.
    /// </summary>
    public async Task EnsureBootstrapOwnerAsync(CancellationToken ct = default)
    {
        var normalized = TextRules.NormalizeUserName(BootstrapUserName);
        var existing = await _users.GetByNormalizedNameAsync(normalized, ct).ConfigureAwait(false);

        if (existing is null)
        {
            var hash = _hasher.Hash(BootstrapPassword);
            var now = _options.TimeProvider.GetUtcNow();
            var owner = new UserRecord
            {
                Id = Guid.NewGuid().ToString("D"),
                UserName = BootstrapUserName,
                UserNameNorm = normalized,
                PasswordHash = hash.Hash,
                PasswordSalt = hash.Salt,
                Iterations = hash.Iterations,
                CreatedUtc = now,
                LastSeenUtc = now,
                IsOwner = true,
                IsBlocked = false
            };
            await _users.InsertAsync(owner, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite("OWNER_BOOTSTRAP_CREATED", "sistema", owner.UserName,
                "Cuenta owner de arranque creada", Category: AuditCategories.Authentication, Role: "owner"), ct).ConfigureAwait(false);
            _logger.LogInformation("Owner de arranque creado: {User}.", BootstrapUserName);
            return;
        }

        if (!existing.IsOwner)
        {
            await _users.SetOwnerAsync(existing.Id, true, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite("OWNER_BOOTSTRAP_PROMOTED", "sistema", existing.UserName,
                "Cuenta promovida a owner de arranque", Category: AuditCategories.Authentication, Role: "owner",
                OldValue: "user", NewValue: "owner"), ct).ConfigureAwait(false);
            _logger.LogWarning("La cuenta {User} existente fue promovida a owner de arranque.", BootstrapUserName);
        }

        if (existing.IsBlocked) await _users.SetBlockedAsync(existing.Id, false, ct).ConfigureAwait(false);
        if (existing.IsSuspended) await _users.SetSuspendedAsync(existing.Id, false, ct).ConfigureAwait(false);

        var passwordChanged = await _audit.HasActionForTargetAsync(AuditActions.OwnerPasswordChanged, existing.Id, ct).ConfigureAwait(false);
        if (!passwordChanged && !_hasher.Verify(BootstrapPassword, existing.PasswordHash, existing.PasswordSalt, existing.Iterations))
        {
            var hash = _hasher.Hash(BootstrapPassword);
            await _users.UpdatePasswordAsync(existing.Id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
            await _audit.WriteRichAsync(new AuditWrite("OWNER_BOOTSTRAP_ROTATED", "sistema", existing.UserName,
                "Contraseña de arranque restablecida (no había cambio registrado desde el panel)", Category: AuditCategories.Authentication,
                Role: "owner"), ct).ConfigureAwait(false);
            _logger.LogInformation("Contraseña de arranque restablecida para {User}.", BootstrapUserName);
        }
    }

    private sealed record CatalogSeedItem(string Id, string Name, string Description, string Category, string Compatibility, string Risk);

    /// <summary>
    /// Carga en el registro de optimizaciones el catálogo real del cliente (IDs, nombres, categorías y riesgo
    /// del TweakCatalog). INSERT OR IGNORE: no pisa ediciones ni estados que el owner ya haya cambiado.
    /// </summary>
    private async Task SeedOptimizationCatalogAsync(CancellationToken ct)
    {
        try
        {
            var assembly = typeof(SeedService).Assembly;
            var resource = assembly.GetManifestResourceNames()
                .FirstOrDefault(name => name.EndsWith("optimizations.seed.json", StringComparison.OrdinalIgnoreCase));
            if (resource is null)
            {
                _logger.LogWarning("No se encontró el catálogo embebido de optimizaciones; el registro iniciará vacío.");
                return;
            }

            await using var stream = assembly.GetManifestResourceStream(resource)!;
            var items = await JsonSerializer.DeserializeAsync<List<CatalogSeedItem>>(stream,
                new JsonSerializerOptions(JsonSerializerDefaults.Web), ct).ConfigureAwait(false);
            if (items is null || items.Count == 0) return;

            var inserted = await _content.SeedOptimizationsAsync(items.Select(item =>
                (item.Id, item.Name, item.Description, item.Category, item.Compatibility, item.Risk)), ct).ConfigureAwait(false);
            if (inserted > 0) _logger.LogInformation("Catálogo de optimizaciones: {Count} ajuste(s) importados.", inserted);
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            _logger.LogWarning(ex, "No se pudo cargar el catálogo de optimizaciones; el registro continúa con lo existente.");
        }
    }
}
