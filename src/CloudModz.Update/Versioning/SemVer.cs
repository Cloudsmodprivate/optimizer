using System.Globalization;

namespace CloudModz.Update.Versioning;

/// <summary>
/// Versión semántica (SemVer 2.0) limitada a lo que publica GitHub: núcleo mayor.menor.parche y,
/// opcionalmente, pre-release. Los metadatos de compilación (+buid) se aceptan y se descartan
/// porque no participan en la precedencia.
/// </summary>
public readonly record struct SemVer : IComparable<SemVer>
{
    public SemVer(int major, int minor, int patch, string? preRelease = null)
    {
        if (major < 0 || minor < 0 || patch < 0)
            throw new ArgumentOutOfRangeException(nameof(major), "Las partes de la versión no pueden ser negativas.");

        if (!string.IsNullOrEmpty(preRelease) && !IsValidPreRelease(preRelease))
            throw new ArgumentException($"Pre-release no válido: {preRelease}", nameof(preRelease));

        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = string.IsNullOrEmpty(preRelease) ? null : preRelease;
    }

    public int Major { get; }

    public int Minor { get; }

    public int Patch { get; }

    /// <summary>Identificador de pre-release sin el guion, p. ej. "beta.1". Null en versiones estables.</summary>
    public string? PreRelease { get; }

    public bool IsPreRelease => PreRelease is not null;

    /// <summary>Compara solo mayor, menor y parche, por número y no por texto (1.10.0 &gt; 1.9.2).</summary>
    public int CompareCore(SemVer other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0) return result;
        result = Minor.CompareTo(other.Minor);
        return result != 0 ? result : Patch.CompareTo(other.Patch);
    }

    public int CompareTo(SemVer other)
    {
        var result = CompareCore(other);
        if (result != 0) return result;

        // SemVer 2.0 §11: una versión estable tiene más precedencia que cualquier pre-release.
        if (PreRelease is null) return other.PreRelease is null ? 0 : 1;
        if (other.PreRelease is null) return -1;

        if (PreReleaseLess(PreRelease, other.PreRelease)) return -1;
        return PreReleaseLess(other.PreRelease, PreRelease) ? 1 : 0;
    }

    /// <summary>Acepta "v1.2.3", "1.2.3-beta.1" y "1.2.3+build". Rechaza texto libre, fechas y commits.</summary>
    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var span = text.Trim();
        if (span.StartsWith('v') || span.StartsWith('V')) span = span[1..];

        var plus = span.IndexOf('+');
        if (plus >= 0)
        {
            var metadata = span[(plus + 1)..];
            if (!IsValidMetadata(metadata)) return false;
            span = span[..plus];
        }

        string? preRelease = null;
        var dash = span.IndexOf('-');
        if (dash >= 0)
        {
            preRelease = span[(dash + 1)..];
            span = span[..dash];
            if (!IsValidPreRelease(preRelease)) return false;
        }

        var parts = span.Split('.');
        if (parts.Length != 3) return false;

        if (!TryParseNumeric(parts[0], out var major)
            || !TryParseNumeric(parts[1], out var minor)
            || !TryParseNumeric(parts[2], out var patch))
        {
            return false;
        }

        version = new SemVer(major, minor, patch, preRelease);
        return true;
    }

    public static bool TryParse(Version version, out SemVer result)
    {
        result = default;
        if (version is null || version.Major < 0 || version.Minor < 0 || version.Build < 0) return false;
        result = new SemVer(version.Major, version.Minor, version.Build);
        return true;
    }

    public Version ToVersion() => new(Major, Minor, Patch);

    public override string ToString() => PreRelease is null
        ? string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}", Major, Minor, Patch)
        : string.Format(CultureInfo.InvariantCulture, "{0}.{1}.{2}-{3}", Major, Minor, Patch, PreRelease);

    private static bool PreReleaseLess(string left, string right)
    {
        // Metadatos con puntos ("1", "2"): alfa-numérico, numérico si ambos son números, si no texto.
        var a = left.Split('.');
        var b = right.Split('.');
        var length = Math.Min(a.Length, b.Length);

        for (var i = 0; i < length; i++)
        {
            var numericA = ulong.TryParse(a[i], NumberStyles.None, CultureInfo.InvariantCulture, out var numberA);
            var numericB = ulong.TryParse(b[i], NumberStyles.None, CultureInfo.InvariantCulture, out var numberB);

            if (numericA && numericB)
            {
                var comparison = numberA.CompareTo(numberB);
                if (comparison != 0) return comparison < 0;
                continue;
            }

            // Los identificadores numéricos tienen menos precedencia que los alfanuméricos.
            if (numericA) return true;
            if (numericB) return false;

            var text = string.CompareOrdinal(a[i], b[i]);
            if (text != 0) return text < 0;
        }

        // A menor número de identificadores, menor precedencia si lo demás coincide.
        return a.Length < b.Length;
    }

    private static bool TryParseNumeric(string text, out int value)
    {
        value = 0;
        if (text.Length == 0 || text.Length > 9) return false; // techo de 9 dígitos: evita desbordar int
        if (text.Length > 1 && text[0] == '0') return false;
        foreach (var c in text)
        {
            if (c is < '0' or > '9') return false;
        }

        value = int.Parse(text, NumberStyles.None, CultureInfo.InvariantCulture);
        return true;
    }

    private static bool IsValidPreRelease(string value)
    {
        if (value.Length == 0 || value.Length > 128) return false;
        foreach (var identifier in value.Split('.'))
        {
            if (identifier.Length == 0) return false;
            foreach (var c in identifier)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
            }

            // Un identificador numérico no puede llevar ceros a la izquierda (SemVer §9).
            if (identifier.All(char.IsAsciiDigit) && identifier.Length > 1 && identifier[0] == '0') return false;
        }

        return true;
    }

    private static bool IsValidMetadata(string value)
    {
        if (value.Length == 0 || value.Length > 128) return false;
        foreach (var identifier in value.Split('.'))
        {
            if (identifier.Length == 0) return false;
            foreach (var c in identifier)
            {
                if (!char.IsAsciiLetterOrDigit(c) && c != '-') return false;
            }
        }

        return true;
    }
}
