namespace CloudModz.Infrastructure.Licensing;

internal static class Base64Url
{
    // Base64url estricta: sin relleno, sin bits sobrantes y sin espacios.
    // Rechazar colas no canónicas evita que dos textos distintos decodifiquen a los mismos bytes.
    private const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-_";

    public static string Encode(ReadOnlySpan<byte> value) =>
        Convert.ToBase64String(value).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static bool TryDecode(string value, out byte[] bytes)
    {
        bytes = [];
        if (string.IsNullOrWhiteSpace(value)) return false;
        if (value.Length % 4 == 1) return false;

        foreach (var c in value)
        {
            if (!Alphabet.Contains(c)) return false;
        }

        // Los bits del último carácter que no completan un byte deben ser cero (cola canónica).
        var leftoverBits = (value.Length * 6) % 8;
        if (leftoverBits != 0 && (Alphabet.IndexOf(value[^1]) & ((1 << leftoverBits) - 1)) != 0) return false;

        var normalized = value.Replace('-', '+').Replace('_', '/');
        normalized += new string('=', (4 - normalized.Length % 4) % 4);

        try
        {
            bytes = Convert.FromBase64String(normalized);
            return true;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}