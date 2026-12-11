using System.Security.Cryptography;
using System.Text;

namespace CloudModz.Server.Licensing;

/// <summary>Motivo por el que un texto no es una key <c>CKU</c> canónica.</summary>
public enum KeyFormatError
{
    None = 0,
    Empty,
    AmbiguousCharacter,
    InvalidCharacter,
    InvalidLength,
    WrongPrefix,
    LegacyCmzKey,
    ChecksumMismatch
}

/// <summary>
/// Formato de key online de Cloud Modz.
/// <para>
/// Estructura: <c>CKU-BBBBB-BBBBB-BBBBB-BBBBB</c>. Después de <c>CKU</c> hay 4 bloques de 5 caracteres,
/// 20 en total, tomados del alfabeto <see cref="Alphabet"/> —32 símbolos sin <c>0</c>/<c>O</c> ni <c>1</c>/<c>I</c>
/// en mayúscula; se conserva la <c>L</c> mayúscula para cuadrar 5 bits exactos por carácter—, por lo que cada
/// carácter aporta exactamente 5 bits.
/// </para>
/// <para>
/// Los 19 primeros caracteres son aleatorios: 95 bits criptográficos (<see cref="RandomNumberGenerator"/>).
/// El vigésimo es un checksum de 5 bits:
/// <c>índice = HMAC-SHA256(clave_checksum, UTF-8("CKU" + 19 caracteres))[0] AND 0x1F</c>,
/// es decir, los 5 bits bajos del primer byte del HMAC reducen a un índice 0..31 sin sesgo. Sirve para detectar
/// erratas antes de consultar la base de datos; no es una firma y no sustituye a la validación en servidor.
/// </para>
/// <para>
/// La normalización (mayúsculas, sin espacios ni separadores) acepta <c>-</c>, <c>_</c> y espacios como
/// separadores visuales, pero nunca reinterpreta caracteres ambiguos (<c>0</c>, <c>O</c>, <c>1</c>, <c>I</c>):
/// esos se rechazan para evitar que dos textos distintos apunten a la misma licencia. La <c>L</c> mayúscula es un
/// símbolo válido del alfabeto y se acepta.
/// </para>
/// </summary>
public static class KeyFormat
{
    /// <summary>
    /// Alfabeto de 32 símbolos (<c>A-Z</c> menos <c>I</c> y <c>O</c>, más los dígitos <c>2-9</c>): 5 bits exactos
    /// por carácter. La <c>L</c> mayúscula se conserva para mantener los 32 símbolos y los 5 bits por carácter.
    /// </summary>
    public const string Alphabet = "23456789ABCDEFGHJKLMNPQRSTUVWXYZ";

    public const string Prefix = "CKU";
    public const int SymbolsPerBlock = 5;
    public const int BlockCount = 4;
    public const int PayloadSymbols = SymbolsPerBlock * BlockCount;      // 20 caracteres tras el prefijo
    public const int RandomSymbols = PayloadSymbols - 1;                 // 19 aleatorios
    public const int BitsPerSymbol = 5;
    public const int RandomEntropyBits = 95;                             // 19 símbolos × 5 bits
    public const int ChecksumBits = BitsPerSymbol;

    /// <summary>Longitud del texto canónico completo, incluidos prefijo y 3 guiones.</summary>
    public const int CanonicalLength = 3 + 1 + 20 + 3; // CKU + 4 bloques de 5 separados por tres guiones.

    /// <summary>Caracteres que se confunden al leer una key y por eso se rechazan en el cuerpo (sin la L).</summary>
    public static ReadOnlySpan<char> AmbiguousCharacters => "0O1I";

    private static readonly byte[] CanonicalPrefixBytes = Encoding.ASCII.GetBytes(Prefix);

    /// <summary>Normaliza un texto escrito por el usuario: mayúsculas, sin espacios ni separadores.</summary>
    public static string Normalize(string? text)
    {
        if (string.IsNullOrEmpty(text)) return string.Empty;

        var builder = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            if (char.IsWhiteSpace(c) || c is '-' or '_') continue;
            builder.Append(char.ToUpperInvariant(c));
        }

        return builder.ToString();
    }

    /// <summary>
    /// Convierte un texto normalizado en su forma canónica con prefijo y bloques.
    /// No valida el checksum; úsalo solo sobre textos ya validados o para presentación.
    /// </summary>
    public static string ToCanonical(string? text)
    {
        var normalized = Normalize(text);
        if (normalized.Length < Prefix.Length) return normalized;

        var body = normalized[Prefix.Length..];
        var builder = new StringBuilder(Prefix.Length + 1 + body.Length + BlockCount);
        builder.Append(normalized[..Prefix.Length]);
        for (var i = 0; i < body.Length; i++)
        {
            if (i % SymbolsPerBlock == 0) builder.Append('-');
            builder.Append(body[i]);
        }

        return builder.ToString();
    }

    /// <summary>Comprueba estructura, alfabeto y checksum. No consulta la base de datos.</summary>
    public static bool TryValidate(string? text, ReadOnlySpan<byte> checksumKey, out string canonical, out KeyFormatError error)
    {
        canonical = string.Empty;

        var normalized = Normalize(text);
        if (normalized.Length == 0)
        {
            error = KeyFormatError.Empty;
            return false;
        }

        // Las keys antiguas CMZ1 se importan desde el panel del owner; el cliente no las activa online.
        if (normalized.StartsWith("CMZ1", StringComparison.Ordinal))
        {
            error = KeyFormatError.LegacyCmzKey;
            return false;
        }

        if (!normalized.StartsWith(Prefix, StringComparison.Ordinal))
        {
            error = KeyFormatError.WrongPrefix;
            return false;
        }

        var body = normalized.AsSpan(Prefix.Length);
        if (body.Length != PayloadSymbols)
        {
            error = KeyFormatError.InvalidLength;
            return false;
        }

        // Los caracteres ambiguos se buscan solo en el cuerpo: el prefijo CKU no los contiene.
        if (body.IndexOfAny(AmbiguousCharacters) >= 0)
        {
            error = KeyFormatError.AmbiguousCharacter;
            return false;
        }

        foreach (var symbol in body)
        {
            if (Alphabet.IndexOf(symbol) < 0)
            {
                error = KeyFormatError.InvalidCharacter;
                return false;
            }
        }

        var expected = ComputeChecksumSymbol(body[..RandomSymbols], checksumKey);
        if (body[RandomSymbols] != expected)
        {
            error = KeyFormatError.ChecksumMismatch;
            return false;
        }

        canonical = ToCanonical(normalized);
        error = KeyFormatError.None;
        return true;
    }

    /// <summary>
    /// Genera una key nueva. Usa <see cref="RandomNumberGenerator"/> puro y no repite claves entre sí
    /// dentro de la misma llamada (32^19 es enorme, pero el generador lo comprueba igualmente).
    /// </summary>
    public static IReadOnlyList<string> GenerateBatch(int count, ReadOnlySpan<byte> checksumKey, ICollection<string>? alreadyKnown = null)
    {
        if (count is < 1 or > 100)
            throw new ArgumentOutOfRangeException(nameof(count), "La cantidad debe estar entre 1 y 100.");

        var results = new List<string>(count);
        var seen = new HashSet<string>(StringComparer.Ordinal);

        // Límite de reintentos: una colisión real es astronómicamente improbable; si se supera,
        // el fallo es del generador y debe romper en vez de colgar la petición.
        const int maxAttempts = 64;
        while (results.Count < count)
        {
            var attempts = 0;
            string candidate;
            do
            {
                if (++attempts > maxAttempts)
                    throw new InvalidOperationException("No se pudo generar una key única tras 64 intentos.");
                candidate = Create(checksumKey);
            }
            while (seen.Contains(candidate) || (alreadyKnown?.Contains(candidate) ?? false));

            seen.Add(candidate);
            results.Add(candidate);
        }

        return results;
    }

    /// <summary>Crea una key canónica a partir de 19 símbolos aleatorios y su checksum.</summary>
    public static string Create(ReadOnlySpan<byte> checksumKey)
    {
        Span<char> payload = stackalloc char[PayloadSymbols];
        for (var i = 0; i < RandomSymbols; i++)
            payload[i] = Alphabet[(int)RandomNumberGenerator.GetInt32(Alphabet.Length)];

        payload[RandomSymbols] = ComputeChecksumSymbol(payload[..RandomSymbols], checksumKey);

        var builder = new StringBuilder(CanonicalLength);
        builder.Append(Prefix);
        for (var i = 0; i < PayloadSymbols; i++)
        {
            if (i % SymbolsPerBlock == 0) builder.Append('-');
            builder.Append(payload[i]);
        }

        return builder.ToString();
    }

    /// <summary>Carácter de checksum esperado para un cuerpo de 19 símbolos.</summary>
    public static char ComputeChecksumSymbol(ReadOnlySpan<char> randomSymbols, ReadOnlySpan<byte> checksumKey)
    {
        if (randomSymbols.Length != RandomSymbols)
            throw new ArgumentException($"El cuerpo debe tener {RandomSymbols} símbolos.", nameof(randomSymbols));
        if (checksumKey.Length < 16)
            throw new ArgumentException("La clave de checksum debe tener al menos 16 bytes.", nameof(checksumKey));

        var message = new byte[Prefix.Length + RandomSymbols];
        CanonicalPrefixBytes.CopyTo(message, 0);
        for (var i = 0; i < RandomSymbols; i++)
        {
            var index = Alphabet.IndexOf(randomSymbols[i]);
            if (index < 0)
                throw new ArgumentException("El cuerpo contiene caracteres fuera del alfabeto.", nameof(randomSymbols));
            message[Prefix.Length + i] = (byte)index;
        }

        // HMAC-SHA256 sobre el mensaje binario (prefijo + índices de alfabeto) y máscara 0x1F del primer
        // byte del digest: 5 bits exactos, índice 0..31 sin sesgo.
        var digest = HMACSHA256.HashData(checksumKey, message);
        var index32 = digest[0] & 0x1F;
        return Alphabet[index32];
    }

    /// <summary>Oculta los bloques centrales para listados: <c>CKU-LDWNB-*****-*****-HJ4TC</c>.</summary>
    public static string Mask(string? text)
    {
        var canonical = ToCanonical(text);
        if (canonical.Length < CanonicalLength) return "CKU-*****";

        var first = canonical.Substring(Prefix.Length + 1, SymbolsPerBlock);
        var lastBlockStart = canonical.Length - SymbolsPerBlock;
        var last = canonical.Substring(lastBlockStart, SymbolsPerBlock);
        return $"{Prefix}-{first}-*****-*****-{last}";
    }

    /// <summary>Hash con el que se busca la key en la base de datos (SHA-256 hex del texto canónico).</summary>
    public static string ComputeKeyHash(string canonical)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(canonical));
        return Convert.ToHexString(bytes);
    }

    /// <summary>Entropía en bits que aporta una key válida de este formato.</summary>
    public static int EntropyBits => RandomEntropyBits;
}
