using System.Collections.ObjectModel;
using CloudModz.Update.Versioning;

namespace CloudModz.Update.Changelog;

/// <summary>Una línea de las notas de una release. El tipo decide el estilo en la interfaz.</summary>
public enum ChangelogKind
{
    Heading,
    Bullet,
    Text
}

public sealed record ChangelogEntry(ChangelogKind Kind, string Text, int Indent);

/// <summary>
/// Convierte las notas de una release de GitHub (markdown) en una lista legible sin librerías
/// externas: viñetas "*", "-" y "+", encabezados "#", líneas de separación, negrita y código
/// en línea se limpian; los enlaces markdown se muestran como "texto (url)".
/// </summary>
public static class ChangelogParser
{
    private const int MaxEntries = 200;
    private const int MaxEntryLength = 500;

    public static IReadOnlyList<ChangelogEntry> Parse(string? markdown)
    {
        var entries = new List<ChangelogEntry>();
        if (string.IsNullOrWhiteSpace(markdown)) return entries;

        var lines = markdown.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n');
        foreach (var raw in lines)
        {
            if (entries.Count >= MaxEntries) break;

            var line = raw.TrimEnd();
            if (string.IsNullOrWhiteSpace(line)) continue;

            var trimmed = line.TrimStart();
            var indent = line.Length - trimmed.Length >= 2 ? 1 : 0;
            if (indent > 0) trimmed = trimmed.TrimStart('-', '*', '+', ' ');

            if (IsSeparator(trimmed)) continue;

            if (trimmed.StartsWith('#'))
            {
                var heading = trimmed.TrimStart('#').Trim();
                if (heading.Length > 0) entries.Add(new ChangelogEntry(ChangelogKind.Heading, Clean(heading), 0));
                continue;
            }

            var isBullet = trimmed.StartsWith("- ", StringComparison.Ordinal)
                           || trimmed.StartsWith("* ", StringComparison.Ordinal)
                           || trimmed.StartsWith("+ ", StringComparison.Ordinal);

            var text = isBullet ? trimmed[2..].Trim() : trimmed;
            if (text.Length == 0) continue;

            entries.Add(new ChangelogEntry(isBullet ? ChangelogKind.Bullet : ChangelogKind.Text, Clean(text), isBullet ? indent : 0));
        }

        return new ReadOnlyCollection<ChangelogEntry>(entries);
    }

    /// <summary>Lista en texto plano, útil para registrar el historial y para vistas sin formato.</summary>
    public static string ToPlainText(string? markdown)
    {
        var builder = new System.Text.StringBuilder();
        foreach (var entry in Parse(markdown))
        {
            if (entry.Kind == ChangelogKind.Bullet) builder.Append("· ");
            if (builder.Length > 0) builder.AppendLine();
            builder.Append(entry.Text);
        }

        return builder.ToString();
    }

    private static bool IsSeparator(string line)
    {
        if (line.Length < 3) return false;
        foreach (var c in line)
        {
            if (c is not '-' and not '*' and not '_' and not ' ') return false;
        }

        return true;
    }

    private static string Clean(string text)
    {
        var value = text;

        // Enlaces markdown: [texto](url) → "texto (url)". Si el texto y la URL coinciden, solo la URL.
        value = System.Text.RegularExpressions.Regex.Replace(
            value,
            @"\[([^\]]+)\]\((https?://[^)\s]+)\)",
            match => match.Groups[1].Value == match.Groups[2].Value
                ? match.Groups[1].Value
                : $"{match.Groups[1].Value} ({match.Groups[2].Value})");

        value = value.Replace("**", string.Empty, StringComparison.Ordinal)
                     .Replace("__", string.Empty, StringComparison.Ordinal)
                     .Replace("`", string.Empty, StringComparison.Ordinal)
                     .Replace("<br>", " ", StringComparison.OrdinalIgnoreCase);

        value = System.Net.WebUtility.HtmlDecode(value).Trim();
        if (value.Length > MaxEntryLength) value = value[..MaxEntryLength].TrimEnd() + "…";
        return value;
    }
}
