using System.Security.Cryptography;
using System.Text;
using CloudModz.Server.Data;

namespace CloudModz.Server.Services;

public enum PasswordOutcome
{
    Ok,
    Failed,
    Locked
}

public sealed record PasswordHashResult(byte[] Hash, byte[] Salt, int Iterations);

/// <summary>PBKDF2-SHA256 con las mismas iteraciones que el cliente (210 000 por defecto).</summary>
public sealed class PasswordHasher
{
    private const int SaltBytes = 16;
    private const int HashBytes = 32;

    private readonly int _iterations;

    public PasswordHasher(Hosting.ServerOptions options) => _iterations = options.PasswordIterations;

    public PasswordHashResult Hash(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, _iterations, HashAlgorithmName.SHA256, HashBytes);
        return new PasswordHashResult(hash, salt, _iterations);
    }

    public bool Verify(string password, byte[] expectedHash, byte[] salt, int iterations)
    {
        if (iterations is < 10_000 or > 1_000_000) return false;
        if (salt.Length < 8 || expectedHash.Length < 16) return false;

        var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, expectedHash.Length);
        return CryptographicOperations.FixedTimeEquals(actual, expectedHash);
    }

    /// <summary>
    /// Hash de relleno para usuarios inexistentes: el login tarda lo mismo exista o no la cuenta y no se
    /// revela por tiempos qué nombres están registrados. La contraseña temporal se genera en cada proceso.
    /// </summary>
    public (byte[] Hash, byte[] Salt, int Iterations) Dummy { get; } = CreateDummy();

    private static (byte[] Hash, byte[] Salt, int Iterations) CreateDummy()
    {
        var salt = RandomNumberGenerator.GetBytes(SaltBytes);
        var hash = Rfc2898DeriveBytes.Pbkdf2(RandomNumberGenerator.GetBytes(32), salt, 210_000, HashAlgorithmName.SHA256, HashBytes);
        return (hash, salt, 210_000);
    }
}

/// <summary>Token de sesión: 32 bytes aleatorios en base64url; en BD solo su SHA-256.</summary>
public static class SessionTokens
{
    public const int TokenBytes = 32;

    public static string Create() => Base64Url.Encode(RandomNumberGenerator.GetBytes(TokenBytes));

    public static string Hash(string token) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    public static bool LooksValid(string? token) =>
        !string.IsNullOrWhiteSpace(token) && token.Length is >= 40 and <= 64 && token.All(c =>
            char.IsAsciiLetterOrDigit(c) || c is '-' or '_');
}

/// <summary>Base64url estricta (sin relleno), igual que el cliente.</summary>
public static class Base64Url
{
    public static string Encode(ReadOnlySpan<byte> value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] Decode(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        var normalized = value.Replace('-', '+').Replace('_', '/');
        var padding = (4 - normalized.Length % 4) % 4;
        return Convert.FromBase64String(normalized + new string('=', padding));
    }
}

/// <summary>Servicio de keys: normaliza, valida checksum, hashea y genera lotes.</summary>
public sealed class KeyFormatService
{
    private readonly byte[] _checksumKey;

    public KeyFormatService(Hosting.ServerOptions options) => _checksumKey = options.ChecksumSecret;

    public bool TryValidate(string? input, out string canonical, out Licensing.KeyFormatError error) =>
        Licensing.KeyFormat.TryValidate(input, _checksumKey, out canonical, out error);

    public string Normalize(string? input) => Licensing.KeyFormat.Normalize(input);

    public string ToCanonical(string? input) => Licensing.KeyFormat.ToCanonical(input);

    public string Mask(string? input) => Licensing.KeyFormat.Mask(input);

    public string Hash(string canonical) => Licensing.KeyFormat.ComputeKeyHash(canonical);

    public IReadOnlyList<string> Generate(int count, ICollection<string>? alreadyKnown = null) =>
        Licensing.KeyFormat.GenerateBatch(count, _checksumKey, alreadyKnown);

    public static string ErrorMessage(Licensing.KeyFormatError error) => error switch
    {
        Licensing.KeyFormatError.Empty => "Escribe la key de activación.",
        Licensing.KeyFormatError.AmbiguousCharacter => "La key contiene caracteres ambiguos (0, O, 1, I). Revisa cada carácter.",
        Licensing.KeyFormatError.InvalidCharacter => "La key contiene caracteres no válidos.",
        Licensing.KeyFormatError.InvalidLength => "La key debe tener el formato CKU-XXXXX-XXXXX-XXXXX-XXXXX.",
        Licensing.KeyFormatError.WrongPrefix => "La key no pertenece a Cloud Modz (debe empezar por CKU).",
        Licensing.KeyFormatError.LegacyCmzKey => "Esa key CMZ1 es del formato anterior. El panel puede importarla a CKU.",
        Licensing.KeyFormatError.ChecksumMismatch => "La key parece mal escrita. Revisa los caracteres o pide una nueva.",
        _ => "La key no es válida."
    };
}
