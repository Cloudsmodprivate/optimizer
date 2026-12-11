using System.Globalization;

namespace CloudModz.Server.Hosting;

/// <summary>
/// SemVer 2.0.0 real: mayor, menor, parche y pre-release con comparación por identificadores.
/// Una versión de release es mayor que cualquier pre-release de la misma base (<c>1.0.0 &gt; 1.0.0-rc.1</c>).
/// Se acepta un prefijo <c>v</c> y se ignoran los metadatos de compilación (<c>+hash</c>).
/// </summary>
public readonly struct SemVer : IComparable<SemVer>, IEquatable<SemVer>
{
    public SemVer(int major, int minor, int patch, IReadOnlyList<string> preRelease)
    {
        Major = major;
        Minor = minor;
        Patch = patch;
        PreRelease = preRelease;
    }

    public int Major { get; }
    public int Minor { get; }
    public int Patch { get; }
    public IReadOnlyList<string> PreRelease { get; }

    public bool IsPreRelease => PreRelease.Count > 0;

    public static bool TryParse(string? text, out SemVer version)
    {
        version = default;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var value = text.Trim();
        if (value.StartsWith('v') || value.StartsWith('V')) value = value[1..];
        var plus = value.IndexOf('+', StringComparison.Ordinal);
        if (plus >= 0) value = value[..plus];

        var dash = value.IndexOf('-', StringComparison.Ordinal);
        var core = dash >= 0 ? value[..dash] : value;
        var pre = dash >= 0 ? value[(dash + 1)..] : string.Empty;

        var coreParts = core.Split('.');
        if (coreParts.Length != 3) return false;
        foreach (var part in coreParts)
        {
            if (part.Length == 0 || (part.Length > 1 && part[0] == '0') || !part.All(char.IsAsciiDigit)) return false;
        }

        if (!int.TryParse(coreParts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var major) ||
            !int.TryParse(coreParts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var minor) ||
            !int.TryParse(coreParts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var patch))
        {
            return false;
        }

        var identifiers = new List<string>();
        if (pre.Length > 0)
        {
            foreach (var identifier in pre.Split('.'))
            {
                if (identifier.Length == 0) return false;
                if (identifier.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '-')) return false;
                if (identifier.Length > 1 && identifier[0] == '0' && identifier.All(char.IsAsciiDigit)) return false;
                identifiers.Add(identifier);
            }
        }

        version = new SemVer(major, minor, patch, identifiers);
        return true;
    }

    public int CompareTo(SemVer other)
    {
        var result = Major.CompareTo(other.Major);
        if (result != 0) return result;
        result = Minor.CompareTo(other.Minor);
        if (result != 0) return result;
        result = Patch.CompareTo(other.Patch);
        if (result != 0) return result;

        // Sin pre-release tiene prioridad (mayor) frente a una pre-release de la misma base.
        if (!IsPreRelease && !other.IsPreRelease) return 0;
        if (!IsPreRelease) return 1;
        if (!other.IsPreRelease) return -1;

        for (var i = 0; i < Math.Min(PreRelease.Count, other.PreRelease.Count); i++)
        {
            var left = PreRelease[i];
            var right = other.PreRelease[i];
            var leftNumeric = left.All(char.IsAsciiDigit);
            var rightNumeric = right.All(char.IsAsciiDigit);

            if (leftNumeric && rightNumeric)
            {
                if (!long.TryParse(left, out var l) || !long.TryParse(right, out var r))
                {
                    result = string.CompareOrdinal(left, right);
                }
                else
                {
                    result = l.CompareTo(r);
                }
            }
            else if (leftNumeric)
            {
                result = -1; // Identificadores numéricos siempre por debajo de los alfanuméricos.
            }
            else if (rightNumeric)
            {
                result = 1;
            }
            else
            {
                result = string.CompareOrdinal(left, right);
            }

            if (result != 0) return Math.Sign(result);
        }

        return PreRelease.Count.CompareTo(other.PreRelease.Count);
    }

    public bool Equals(SemVer other) => CompareTo(other) == 0;
    public override bool Equals(object? obj) => obj is SemVer other && Equals(other);
    public override int GetHashCode() => HashCode.Combine(Major, Minor, Patch);
    public override string ToString() =>
        $"{Major}.{Minor}.{Patch}" + (IsPreRelease ? "-" + string.Join('.', PreRelease) : string.Empty);

    public static bool operator >(SemVer left, SemVer right) => left.CompareTo(right) > 0;
    public static bool operator <(SemVer left, SemVer right) => left.CompareTo(right) < 0;
    public static bool operator >=(SemVer left, SemVer right) => left.CompareTo(right) >= 0;
    public static bool operator <=(SemVer left, SemVer right) => left.CompareTo(right) <= 0;
    public static bool operator ==(SemVer left, SemVer right) => left.CompareTo(right) == 0;
    public static bool operator !=(SemVer left, SemVer right) => left.CompareTo(right) != 0;

    /// <summary>
    /// Compara dos textos de versión, tolerando textos no válidos: lo no parseable cuenta como <c>0.0.0</c>
    /// y una cadena vacía apunta a la versión más baja posible (el cliente debe actualizar).
    /// </summary>
    public static int CompareStrings(string? left, string? right)
    {
        TryParse(left, out var a);
        TryParse(right, out var b);
        return a.CompareTo(b);
    }

    /// <summary>Normaliza una versión aceptada por el servidor (lanzando si es inválida).</summary>
    public static string Normalize(string? text) =>
        TryParse(text, out var version) ? version.ToString() : throw new FormatException($"Versión no válida: '{text}'.");
}

/// <summary>Reloj y formato de fechas compartidos.</summary>
public static class ServerClock
{
    public static string Now(TimeProvider clock) => TimeText.FormatUtc(clock.GetUtcNow());

    public static string Format(DateTimeOffset value) => TimeText.FormatUtc(value);
}
