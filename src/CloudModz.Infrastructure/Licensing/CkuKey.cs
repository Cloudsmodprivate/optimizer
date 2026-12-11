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
/// Formato CKU-XXXXX-XXXXX-XXXXX-XXXXX: prefijo CKU y veinte caracteres del alfabeto Crockford base32
/// (sin 0, 1, I, O ni U) en cuatro bloques. Los 17 primeros forman el cuerpo (10 bytes) y los tres
/// últimos, un CRC-15 de ese cuerpo: una key inventada o mal copiada se rechaza sin consultar al servidor.
/// </summary>
public static class CkuKey
{
    public const string Prefix = "CKU";
    public const int BlockSize = 5;
    public const int Blocks = 4;
    public const int PayloadLength = BlockSize * Blocks;
    public const int RandomBodyLength = 17;
    public const int ChecksumLength = PayloadLength - RandomBodyLength;
    public const int KeyIdBytes = 4;

    /// <summary>Bytes del cuerpo: 17 símbolos de 5 bits son 85 bits, de los que se usan 80 (10 bytes).</summary>
    public const int RawLength = RandomBodyLength * 5 / 8;

    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    /// <summary>Tabla de 128 posiciones para leer O como 0, e I o L como 1.</summary>
    private static readonly char[] Lookalikes = BuildLookalikeTable();

    public static string Generate()
    {
        var body = RandomNumberGenerator.GetBytes(RawLength);
        return Format(body);
    }

    public static string Format(ReadOnlySpan<byte> raw)
    {
        if (raw.Length != RawLength) throw new ArgumentException($"Se esperaban {RawLength} bytes.", nameof(raw));

        var body = EncodeChars(raw);
        return FormatChars(body + ComputeChecksum(body));
    }

    /// <summary>Mayúsculas, prefijo y guiones canónicos. Una key cortada por el portapapeles se recorta al payload.</summary>
    public static string Normalize(string? key)
    {
        var text = (key ?? string.Empty).Trim().ToUpperInvariant();
        if (!text.StartsWith(Prefix, StringComparison.Ordinal)) return text;

        var chars = new StringBuilder(PayloadLength);
        foreach (var c in text[Prefix.Length..])
        {
            if (c is '-' or ' ' or '\t') continue;
            // Sin la tabla de lookalikes para caracteres ASCII comunes: O e I/L solo se corrigen si el usuario pega la key con esas letras.
            chars.Append(c is 'O' or 'I' or 'L' ? MapLookalike(c) : c);
        }

        if (chars.Length > PayloadLength) chars.Length = PayloadLength;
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
            if (c is '-' or ' ' or '\t') continue;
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
        var expected = ComputeChecksum(canonical[..RandomBodyLength]);
        for (var position = 0; position < ChecksumLength; position++)
        {
            if (canonical[RandomBodyLength + position] != expected[position])
            {
                error = CkuKeyError.BadChecksum;
                return false;
            }
        }

        var keyBytes = DecodeChars(canonical[..RandomBodyLength]);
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

    private static char[] BuildLookalikeTable()
    {
        var table = new char[128];
        for (var value = 0; value < table.Length; value++)
        {
            table[value] = (char)value;
        }

        table['O'] = '0';
        table['I'] = '1';
        table['L'] = '1';
        return table;
    }

    private static char MapLookalike(char c) => c < 128 ? Lookalikes[c] : c;

    /// <summary>El alfabeto no incluye 0, 1, I, O ni U: cualquier otro carácter invalida la key.</summary>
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

    /// <summary>Escribe los bits de los 10 bytes en 17 símbolos; los 5 bits que sobran quedan a cero.</summary>
    private static string EncodeChars(ReadOnlySpan<byte> raw)
    {
        var bits = ToBits(raw, RawLength * 8);
        var chars = new char[RandomBodyLength];

        for (var index = 0; index < chars.Length; index++)
        {
            var symbol = 0;
            for (var bit = 0; bit < 5; bit++)
            {
                var position = (index * 5) + bit;
                symbol = (symbol << 1) | (position < bits.Length && bits[position] ? 1 : 0);
            }

            chars[index] = Alphabet[symbol];
        }

        return new string(chars);
    }

    /// <summary>Lee los 85 bits de los 17 símbolos y devuelve los 10 bytes del cuerpo.</summary>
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

    private static bool[] ToBits(ReadOnlySpan<byte> raw, int count)
    {
        var bits = new bool[count];
        for (var index = 0; index < count; index++)
        {
            var value = raw[index / 8];
            bits[index] = (value & (1 << (7 - (index % 8)))) != 0;
        }

        return bits;
    }

    /// <summary>CRC-15 sobre los 17 caracteres del cuerpo, escrito con tres símbolos base32.</summary>
    private static string ComputeChecksum(string body)
    {
        var semilla = Encoding.ASCII.GetBytes(body + Prefix + "CLOUDMODZ:OPTIMIZER:V1");
        var crc = 0x7FFF;
        foreach (var octeto in semilla)
        {
            crc ^= octeto;
            for (var posicion = 0; posicion < 8; posicion++)
            {
                var bitAlto = (crc & 0x4000) != 0;
                crc = (crc << 1) & 0x7FFF;
                if (bitAlto) crc ^= 0x4599;
            }
        }

        var checksum = new char[ChecksumLength];
        for (var position = 0; position < ChecksumLength; position++)
        {
            checksum[position] = Alphabet[(crc >> (5 * (ChecksumLength - 1 - position))) & 0x1F];
        }

        return new string(checksum);
    }
}

/// <summary>Key CKU ya validada: identificador de 32 bits y los 10 bytes crudos que se envían al servidor.</summary>
public sealed record CkuKeyPayload(string Canonical, uint KeyId, byte[] RawBytes)
{
    public string KeyIdHex => KeyId.ToString("X8", System.Globalization.CultureInfo.InvariantCulture);

    public string RawBase64Url => Base64Url.Encode(RawBytes);

    public override string ToString() => Canonical;
}