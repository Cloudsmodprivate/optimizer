using System.Globalization;
using System.Text;

namespace CloudModz.Server.Services;

/// <summary>
/// Generador PDF mínimo sin dependencias externas: páginas A4 con Helvetica, texto plano en latin-1
/// (WinAnsi) y saltos de línea. Suficiente para reportes descargables del panel.
/// </summary>
public static class PdfReportWriter
{
    private const int MaxLinesPerPage = 54;
    private const int MaxCharsPerLine = 100;

    public static byte[] Write(string title, IEnumerable<string> lines)
    {
        var wrapped = new List<string> { title, new string('-', Math.Min(title.Length, MaxCharsPerLine)), string.Empty };
        foreach (var line in lines)
        {
            foreach (var piece in Wrap(ToLatin1(line ?? string.Empty), MaxCharsPerLine)) wrapped.Add(piece);
        }

        var pages = new List<List<string>>();
        for (var index = 0; index < wrapped.Count; index += MaxLinesPerPage)
            pages.Add(wrapped.GetRange(index, Math.Min(MaxLinesPerPage, wrapped.Count - index)));
        if (pages.Count == 0) pages.Add([title]);

        var objects = new List<byte[]>();
        // 1: Catalog, 2: Pages, 3: Font
        objects.Add(Ascii("<< /Type /Catalog /Pages 2 0 R >>"));
        var pageIds = new List<int>();
        var contentIds = new List<int>();
        for (var index = 0; index < pages.Count; index++)
        {
            pageIds.Add(4 + index * 2);
            contentIds.Add(5 + index * 2);
        }

        objects.Add(Ascii("<< /Type /Pages /Kids [" + string.Join(" ", pageIds.Select(id => $"{id} 0 R")) + "] /Count " + pages.Count + " >>"));
        objects.Add(Ascii("<< /Type /Font /Subtype /Type1 /BaseFont /Helvetica /Encoding /WinAnsiEncoding >>"));

        for (var index = 0; index < pages.Count; index++)
        {
            objects.Add(Ascii("<< /Type /Page /Parent 2 0 R /MediaBox [0 0 595 842] /Resources << /Font << /F1 3 0 R >> >> /Contents " + contentIds[index] + " 0 R >>"));
            var stream = BuildContent(pages[index]);
            var streamBytes = Encoding.Latin1.GetBytes(stream);
            var content = new List<byte>();
            content.AddRange(Ascii($"<< /Length {streamBytes.Length} >>\nstream\n"));
            content.AddRange(streamBytes);
            content.AddRange(Ascii("\nendstream"));
            objects.Add(content.ToArray());
        }

        using var output = new MemoryStream();
        WriteAscii(output, "%PDF-1.4\n%\u00e2\u00e3\u00cf\u00d3\n");
        var offsets = new List<long> { 0 };
        for (var index = 0; index < objects.Count; index++)
        {
            offsets.Add(output.Position);
            WriteAscii(output, $"{index + 1} 0 obj\n");
            output.Write(objects[index]);
            WriteAscii(output, "\nendobj\n");
        }

        var xrefPosition = output.Position;
        WriteAscii(output, $"xref\n0 {objects.Count + 1}\n");
        WriteAscii(output, "0000000000 65535 f \n");
        for (var index = 1; index <= objects.Count; index++)
            WriteAscii(output, offsets[index].ToString("D10", CultureInfo.InvariantCulture) + " 00000 n \n");
        WriteAscii(output, $"trailer\n<< /Size {objects.Count + 1} /Root 1 0 R >>\nstartxref\n{xrefPosition.ToString(CultureInfo.InvariantCulture)}\n%%EOF\n");
        return output.ToArray();
    }

    private static string BuildContent(IReadOnlyList<string> lines)
    {
        var builder = new StringBuilder();
        builder.Append("BT\n/F1 9 Tf\n12 TL\n40 800 Td\n");
        foreach (var line in lines)
        {
            builder.Append('(').Append(Escape(line)).Append(") Tj\nT*\n");
        }

        builder.Append("ET\n");
        return builder.ToString();
    }

    private static IEnumerable<string> Wrap(string text, int width)
    {
        if (text.Length <= width)
        {
            yield return text;
            yield break;
        }

        var start = 0;
        while (start < text.Length)
        {
            var length = Math.Min(width, text.Length - start);
            yield return text.Substring(start, length);
            start += length;
        }
    }

    private static string Escape(string value) =>
        value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("(", "\\(", StringComparison.Ordinal)
            .Replace(")", "\\)", StringComparison.Ordinal);

    /// <summary>Normaliza a latin-1 para WinAnsi y sustituye caracteres no representables.</summary>
    private static string ToLatin1(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var character in value)
            builder.Append(character <= 0xFF ? character : '?');
        return builder.ToString();
    }

    private static byte[] Ascii(string text) => Encoding.Latin1.GetBytes(text);

    private static void WriteAscii(Stream stream, string text)
    {
        var bytes = Encoding.Latin1.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
