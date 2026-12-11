using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>Origen de una cuenta local. Las cuentas CMZ1 anteriores son de transición.</summary>
public enum AccountSource
{
    Offline,
    Server
}

/// <summary>
/// Cuenta local. Solo se guardan el hash de la contraseña, el hash de la key y, desde la migración
/// CKU, la última validación correcta con el servidor y el momento de la última conexión.
/// </summary>
public sealed class AccountRecord
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string UserName { get; set; } = string.Empty;

    public string NormalizedUserName { get; set; } = string.Empty;

    public string PasswordSalt { get; set; } = string.Empty;

    public string PasswordHash { get; set; } = string.Empty;

    public int PasswordIterations { get; set; }

    public DateTimeOffset CreatedUtc { get; set; }

    public string KeyId { get; set; } = string.Empty;

    public string KeyHash { get; set; } = string.Empty;

    [JsonConverter(typeof(JsonStringEnumConverter))]
    public LicensePlan Plan { get; set; } = LicensePlan.Lifetime;

    public DateTimeOffset ActivatedUtc { get; set; }

    public DateTimeOffset? ExpiresUtc { get; set; }

    public DateTimeOffset? LastLoginUtc { get; set; }

    /// <summary>Offline para las cuentas CMZ1 (transición); Server para las creadas o migradas con CKU.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    public AccountSource Source { get; set; } = AccountSource.Offline;

    /// <summary>Momento de la última validación correcta con el servidor. Inicia la ventana graciosa offline.</summary>
    public DateTimeOffset? LastValidationUtc { get; set; }

    /// <summary>Último intento de contactar con el servidor (haya funcionado o no).</summary>
    public DateTimeOffset? LastOnlineUtc { get; set; }

    /// <summary>Identificador del usuario en el servidor.</summary>
    public string? ServerUserId { get; set; }

    /// <summary>Plan que concede el servidor. Prevalece sobre el local hasta la siguiente validación.</summary>
    public string? ServerPlan { get; set; }

    /// <summary>Momento desde el que el servidor considera válida la licencia.</summary>
    public DateTimeOffset? ServerActivatedUtc { get; set; }

    /// <summary>Caducidad que concede el servidor. Prevalece sobre la local hasta la siguiente validación.</summary>
    public DateTimeOffset? ServerExpiresUtc { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Huellas de contraseña y key compartidas por el acceso local y el servidor.</summary>
public static class AccountSecrets
{
    public const int PasswordIterations = 210_000;
    public const int SaltBytes = 16;
    public const int HashBytes = 32;

    public static (string Salt, string Hash) HashPassword(string password, int iterations = PasswordIterations, byte[]? knownSalt = null)
    {
        var salt = knownSalt ?? RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(password, salt, iterations, HashAlgorithmName.SHA256, HashBytes);
        return (Convert.ToBase64String(salt), Convert.ToBase64String(hash));
    }

    public static string HashSecret(string key) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
}
