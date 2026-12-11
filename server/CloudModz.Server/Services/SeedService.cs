using System.Security.Cryptography;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

/// <summary>
/// Instalación inicial del owner. Si no existe ningún usuario con <c>is_owner = 1</c>:
/// usa <c>CLOUDMODZ_OWNER_USER</c>/<c>CLOUDMODZ_OWNER_PASSWORD</c>; en Development, si faltan, genera una
/// contraseña aleatoria y la imprime UNA vez; en producción aborta el arranque para no dejar el servidor sin owner.
/// Un cambio posterior de esas variables actualiza la contraseña del owner existente.
/// </summary>
public sealed class SeedService
{
    private readonly UserRepository _users;
    private readonly PasswordHasher _hasher;
    private readonly AuditRepository _audit;
    private readonly ServerOptions _options;
    private readonly ILogger<SeedService> _logger;

    public SeedService(UserRepository users, PasswordHasher hasher, AuditRepository audit, ServerOptions options, ILogger<SeedService> logger)
    {
        _users = users;
        _hasher = hasher;
        _audit = audit;
        _options = options;
        _logger = logger;
    }

    public async Task EnsureOwnerAsync(IHostEnvironment environment, CancellationToken ct = default)
    {
        var userName = _options.OwnerUserName;
        var password = _options.OwnerPassword;

        if (!await _users.AnyOwnerAsync(ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(userName) || string.IsNullOrWhiteSpace(password))
            {
                if (!environment.IsDevelopment() && !_options.IsDevelopment)
                {
                    throw new InvalidOperationException(
                        "No existe ningún owner y faltan CLOUDMODZ_OWNER_USER / CLOUDMODZ_OWNER_PASSWORD. " +
                        "Sin credenciales de owner el servidor no puede administrarse; el arranque se cancela.");
                }

                userName = string.IsNullOrWhiteSpace(userName) ? "owner" : userName;
                password = Convert.ToBase64String(RandomNumberGenerator.GetBytes(18)).Replace('+', 'a').Replace('/', 'b').TrimEnd('=');
                _logger.LogWarning(
                    "Owner inicial sin variables de entorno. Usuario: {User} · Contraseña temporal (solo se muestra una vez): {Password}",
                    userName, password);
                _logger.LogWarning("Guarda la contraseña y define CLOUDMODZ_OWNER_USER/CLOUDMODZ_OWNER_PASSWORD en el despliegue.");
            }

            var nameError = TextRules.ValidateUserName(userName);
            if (nameError is not null) throw new InvalidOperationException("CLOUDMODZ_OWNER_USER no es válido: " + nameError);
            var passwordError = TextRules.ValidatePassword(password);
            if (passwordError is not null) throw new InvalidOperationException("CLOUDMODZ_OWNER_PASSWORD no es válida: " + passwordError);

            var hash = _hasher.Hash(password!);
            var now = _options.TimeProvider.GetUtcNow();
            var owner = new UserRecord
            {
                Id = Guid.NewGuid().ToString("D"),
                UserName = userName!.Trim(),
                UserNameNorm = TextRules.NormalizeUserName(userName!),
                PasswordHash = hash.Hash,
                PasswordSalt = hash.Salt,
                Iterations = hash.Iterations,
                CreatedUtc = now,
                LastSeenUtc = now,
                IsOwner = true,
                IsBlocked = false
            };

            if (await _users.GetByNormalizedNameAsync(owner.UserNameNorm, ct).ConfigureAwait(false) is not null)
            {
                throw new InvalidOperationException(
                    "Ya existe un usuario con el nombre del owner que no tiene rol de owner. Cámbialo en la base de datos antes de arrancar.");
            }

            await _users.InsertAsync(owner, ct).ConfigureAwait(false);
            await _audit.WriteAsync(AuditActions.OwnerSeed, "sistema", owner.UserName, "Owner inicial creado desde variables de entorno", null, ct).ConfigureAwait(false);
            _logger.LogInformation("Owner inicial creado: {User}.", owner.UserName);
        }
        else if (!string.IsNullOrWhiteSpace(password) && !string.IsNullOrWhiteSpace(userName))
        {
            // Rota la contraseña del owner cuando cambian las variables: el despliegue sigue siendo la fuente de verdad.
            var owner = await _users.GetByNormalizedNameAsync(TextRules.NormalizeUserName(userName), ct).ConfigureAwait(false);
            if (owner is { IsOwner: true } && !_hasher.Verify(password, owner.PasswordHash, owner.PasswordSalt, owner.Iterations))
            {
                var hash = _hasher.Hash(password);
                await _users.UpdatePasswordAsync(owner.Id, hash.Hash, hash.Salt, hash.Iterations, ct).ConfigureAwait(false);
                await _audit.WriteAsync("OWNER_PASSWORD_ROTATED", "sistema", owner.UserName, "Contraseña actualizada desde CLOUDMODZ_OWNER_PASSWORD", null, ct).ConfigureAwait(false);
                _logger.LogInformation("Contraseña del owner {User} actualizada desde variables de entorno.", owner.UserName);
            }
        }
    }
}
