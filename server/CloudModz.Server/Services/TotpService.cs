using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CloudModz.Server.Services;

/// <summary>
/// TOTP (RFC 6238) con HMAC-SHA1, 6 dígitos y pasos de 30 s, compatible con cualquier app de autenticación.
/// Los códigos de recuperación son aleatorios, de un solo uso y solo se guarda su SHA-256.
/// </summary>
public sealed class TotpService
{
    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";
    private const int SecretBytes = 20;
    private const int Digits = 6;
    private const int StepSeconds = 30;

    public string GenerateSecret() => Base32Encode(RandomNumberGenerator.GetBytes(SecretBytes));

    public string BuildOtpAuthUri(string issuer, string account, string secret)
    {
        var label = Uri.EscapeDataString(issuer) + ":" + Uri.EscapeDataString(account);
        return $"otpauth://totp/{label}?secret={secret}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits={Digits}&period={StepSeconds}";
    }

    /// <summary>Valida el código con una ventana de ±1 paso (tolerancia de reloj de 30 s).</summary>
    public bool Verify(string? secretBase32, string? code, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(secretBase32) || string.IsNullOrWhiteSpace(code)) return false;
        var cleaned = new string((code ?? string.Empty).Where(char.IsAsciiDigit).ToArray());
        if (cleaned.Length != Digits) return false;

        byte[] secret;
        try
        {
            secret = Base32Decode(secretBase32);
        }
        catch (FormatException)
        {
            return false;
        }

        if (secret.Length == 0) return false;
        var counter = now.ToUnixTimeSeconds() / StepSeconds;
        for (var offset = -1; offset <= 1; offset++)
        {
            var expected = Compute(secret, counter + offset);
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(expected), Encoding.ASCII.GetBytes(cleaned)))
                return true;
        }

        return false;
    }

    public static string ComputeCode(string secretBase32, DateTimeOffset now)
    {
        var secret = Base32Decode(secretBase32);
        return Compute(secret, now.ToUnixTimeSeconds() / StepSeconds);
    }

    private static string Compute(byte[] secret, long counter)
    {
        Span<byte> message = stackalloc byte[8];
        BinaryPrimitives.WriteInt64BigEndian(message, counter);
        var hash = HMACSHA1.HashData(secret, message);
        var offset = hash[^1] & 0x0F;
        var binary = ((hash[offset] & 0x7F) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>Genera códigos de recuperación legibles y sus hashes SHA-256 (para guardar solo el hash).</summary>
    public IReadOnlyList<(string Plain, string Hash)> GenerateRecoveryCodes(int count = 8)
    {
        const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
        var list = new List<(string, string)>(count);
        for (var index = 0; index < count; index++)
        {
            var chars = new char[8];
            for (var position = 0; position < chars.Length; position++)
                chars[position] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            var plain = new string(chars, 0, 4) + "-" + new string(chars, 4, 4);
            list.Add((plain, HashRecoveryCode(plain)));
        }

        return list;
    }

    public static string HashRecoveryCode(string code)
    {
        var normalized = new string((code ?? string.Empty).Where(char.IsLetterOrDigit).ToArray()).ToUpperInvariant();
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("cloudmodz-recovery:" + normalized)));
    }

    private static string Base32Encode(ReadOnlySpan<byte> data)
    {
        var output = new StringBuilder((data.Length * 8 + 4) / 5);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var value in data)
        {
            buffer = (buffer << 8) | value;
            bitsLeft += 8;
            while (bitsLeft >= 5)
            {
                bitsLeft -= 5;
                output.Append(Base32Alphabet[(buffer >> bitsLeft) & 31]);
            }
        }

        if (bitsLeft > 0) output.Append(Base32Alphabet[(buffer << (5 - bitsLeft)) & 31]);
        return output.ToString();
    }

    private static byte[] Base32Decode(string input)
    {
        var normalized = input.Trim().Replace(" ", string.Empty).Replace("-", string.Empty).TrimEnd('=').ToUpperInvariant();
        var output = new List<byte>(normalized.Length * 5 / 8);
        var buffer = 0;
        var bitsLeft = 0;
        foreach (var character in normalized)
        {
            var value = Base32Alphabet.IndexOf(character);
            if (value < 0) throw new FormatException("Secreto TOTP con caracteres no válidos.");
            buffer = (buffer << 5) | value;
            bitsLeft += 5;
            if (bitsLeft >= 8)
            {
                bitsLeft -= 8;
                output.Add((byte)((buffer >> bitsLeft) & 0xFF));
            }
        }

        return output.ToArray();
    }
}
