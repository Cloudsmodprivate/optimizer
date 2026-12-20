using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>Motivo por el que una key CKU no es utilizable.</summary>
public enum CkuKeyError
{
    None,
    Empty,
    BadPrefix,
    BadLength,
    BadAlphabet,
    BadChecksum
}

/// <summary>
/// Formato CKU-XXXXX-XXXXX-XXXXX-XXXXX: prefijo CKU y veinte caracteres del alfabeto base32
/// (sin 0, 1, I ni O) en cuatro bloques. El cliente valida estructura y alfabeto; el checksum
/// HMAC-SHA256 (19 símbolos aleatorios + 1 de checksum) lo verifica el servidor, que es la autoridad.
/// El cliente no conoce el secreto del checksum, por lo que no puede ni debe rechazar keys válidas
/// del panel localmente.
/// </summary>
public static class CkuKey
{
    public const string Prefix = "CKU";
    public const int BlockSize = 5;
    public const int Blocks = 4;
    public const int PayloadLength = BlockSize * Blocks;
    public const int RandomBodyLength = 19;
    public const int ChecksumLength = PayloadLength - RandomBodyLength;
    public const int KeyIdBytes = 4;

    /// <summary>Bytes que representan los 17 primeros símbolos usados para el identificador local.</summary>
    public const int RawLength = 17 * 5 / 8;

    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>Solo para pruebas locales; las keys reales las emite el servidor con su checksum HMAC.</summary>
    public static string Generate()
    {
        var builder = new StringBuilder(PayloadLength);
        for (var i = 0; i < PayloadLength; i++)
            builder.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        return FormatChars(builder.ToString());
    }

    /// <summary>Mayúsculas, prefijo y guiones canónicos; ignora separadores visuales.</summary>
    public static string Normalize(string? key)
    {
        var text = (key ?? string.Empty).Trim().ToUpperInvariant();
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return text;

        var chars = new StringBuilder(PayloadLength);
        foreach (var c in text[Prefix.Length..])
        {
            if (char.IsWhiteSpace(c) || c is '-' or '_') continue;
            chars.Append(c);
        }

        return chars.Length == 0 ? Prefix : FormatChars(chars.ToString());
    }

    public static bool IsCkuKey(string? key)
        => (key ?? string.Empty).Trim().StartsWith(Prefix, StringComparison.OrdinalIgnoreCase);

    public static bool TryParse(string? key, out CkuKeyPayload payload, out CkuKeyError error)
    {
        payload = null!;

        var text = (key ?? string.Empty).Trim().ToUpperInvariant();
        if (text.Length == 0)
        {
            error = CkuKeyError.Empty;
            return false;
        }

        if (!text.StartsWith(Prefix, StringComparison.Ordinal))
        {
            error = CkuKeyError.BadPrefix;
            return false;
        }

        var chars = new StringBuilder(PayloadLength);
        foreach (var c in text[Prefix.Length..])
        {
            if (char.IsWhiteSpace(c) || c is '-' or '_') continue;
            chars.Append(c);
        }

        if (chars.Length != PayloadLength)
        {
            error = CkuKeyError.BadLength;
            return false;
        }

        var canonical = chars.ToString();
        if (!IsAlphabetOnly(canonical))
        {
            error = CkuKeyError.BadAlphabet;
            return false;
        }

        // El checksum HMAC lo comprueba el servidor; aquí solo se extrae el identificador estable.
        var keyBytes = DecodeChars(canonical[..17]);
        var keyId = BinaryPrimitives.ReadUInt32BigEndian(keyBytes);

        payload = new CkuKeyPayload(FormatChars(canonical), keyId, keyBytes);
        error = CkuKeyError.None;
        return true;
    }

    public static string DescribeError(CkuKeyError error) => error switch
    {
        CkuKeyError.Empty => "Escribe la key de activación.",
        CkuKeyError.BadPrefix => "La key debe empezar por CKU.",
        CkuKeyError.BadLength => $"Una key CKU tiene {PayloadLength} caracteres después del prefijo, en grupos de {BlockSize}.",
        CkuKeyError.BadAlphabet => "La key contiene caracteres que no pertenecen al alfabeto CKU.",
        CkuKeyError.BadChecksum => "La key tiene un checksum incorrecto: revisa que esté copiada completa.",
        _ => string.Empty
    };

    /// <summary>El alfabeto no incluye 0, 1, I ni O: cualquier otro carácter invalida la key.</summary>
    private static bool IsAlphabetOnly(string chars)
    {
        foreach (var c in chars)
        {
            if (SymbolValue(c) < 0) return false;
        }

        return true;
    }

    private static int SymbolValue(char c)
    {
        var value = 0;
        foreach (var symbol in Alphabet)
        {
            if (symbol == c) return value;
            value++;
        }

        return -1;
    }

    private static string FormatChars(string chars)
    {
        var builder = new StringBuilder(Prefix.Length + PayloadLength + Blocks);
        builder.Append(Prefix);
        for (var block = 0; block < Blocks; block++)
        {
            builder.Append('-');
            var length = Math.Min(BlockSize, chars.Length - (block * BlockSize));
            if (length > 0) builder.Append(chars.AsSpan(block * BlockSize, length));
        }

        return builder.ToString().ToUpperInvariant();
    }

    /// <summary>Lee los bits de los 17 primeros símbolos y devuelve los 10 bytes del identificador.</summary>
    private static byte[] DecodeChars(string chars)
    {
        var bits = new bool[chars.Length * 5];
        for (var index = 0; index < chars.Length; index++)
        {
            var symbol = SymbolValue(chars[index]);
            for (var bit = 0; bit < 5; bit++)
            {
                bits[(index * 5) + bit] = (symbol & (1 << (4 - bit))) != 0;
            }
        }

        var bytes = new byte[RawLength];
        for (var index = 0; index < bytes.Length; index++)
        {
            var value = 0;
            for (var bit = 0; bit < 8; bit++)
            {
                value = (value << 1) | (bits[(index * 8) + bit] ? 1 : 0);
            }

            bytes[index] = (byte)value;
        }

        return bytes;
    }
}

/// <summary>Key CKU ya validada: identificador de 32 bits y los 10 bytes crudos que se envían al servidor.</summary>
public sealed record CkuKeyPayload(string Canonical, uint KeyId, byte[] RawBytes)
{
    public string KeyIdHex => KeyId.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

    public string RawBase64Url => Base64Url.Encode(RawBytes);

    public override string ToString() => Canonical;
}