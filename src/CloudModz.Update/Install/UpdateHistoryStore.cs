using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace CloudModz.Update.Install;

/// <summary>Un intento de actualización. Se guarda para poder auditar y volver atrás.</summary>
public sealed class UpdateHistoryEntry
{
    public DateTimeOffset TimestampUtc { get; set; } = DateTimeOffset.UtcNow;

    public string Event { get; set; } = string.Empty;

    public bool Success { get; set; }

    public string FromVersion { get; set; } = string.Empty;

    public string ToVersion { get; set; } = string.Empty;

    public string Sha256 { get; set; } = string.Empty;

    public string Source { get; set; } = string.Empty;

    public string? BackupPath { get; set; }

    public string Message { get; set; } = string.Empty;
}

/// <summary>
/// Registro append-only en <c>%LOCALAPPDATA%\CloudModz\Optimizer\updates\historial.json</c>. Cada
/// escritura reescribe la lista completa bajo un lock de archivo y un <c>.tmp</c> atómico, de modo
/// que dos procesos a la vez no pueden perder entradas.
/// </summary>
public sealed class UpdateHistoryStore
{
    private const int MaxEntries = 500;
    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(5);

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;

    public UpdateHistoryStore(string? path = null)
    {
        _path = path ?? Path.Combine(ApplicationInfo.UpdatesDirectory, "historial.json");
    }

    public string FilePath => _path;

    public void Append(UpdateHistoryEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);

        var directory = Path.GetDirectoryName(_path);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);

        using var handle = AcquireLock();
        var entries = LoadCore();
        entries.Add(entry);
        if (entries.Count > MaxEntries) entries = entries[^MaxEntries..];

        var temporary = _path + ".tmp";
        File.WriteAllText(temporary, JsonSerializer.Serialize(entries, Options));
        File.Move(temporary, _path, overwrite: true);
    }

    public IReadOnlyList<UpdateHistoryEntry> Load()
    {
        if (!File.Exists(_path)) return [];
        try
        {
            using var handle = AcquireLock();
            return LoadCore();
        }
        catch (IOException)
        {
            return LoadCore();
        }
    }

    /// <summary>Eventos de instalación, de más reciente a más antiguo.</summary>
    public static IEnumerable<UpdateHistoryEntry> Installs(IEnumerable<UpdateHistoryEntry> entries)
        => entries.Where(e => e.Event is "install" or "rollback").OrderByDescending(e => e.TimestampUtc);

    private List<UpdateHistoryEntry> LoadCore()
    {
        try
        {
            if (!File.Exists(_path)) return [];
            var json = File.ReadAllText(_path);
            if (string.IsNullOrWhiteSpace(json)) return [];
            return JsonSerializer.Deserialize<List<UpdateHistoryEntry>>(json, Options) ?? [];
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return [];
        }
    }

    private FileStream AcquireLock()
    {
        var lockPath = _path + ".lock";
        var deadline = DateTime.UtcNow + LockTimeout;
        while (true)
        {
            try
            {
                return new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            }
            catch (IOException) when (DateTime.UtcNow < deadline)
            {
                Thread.Sleep(25);
            }
        }
    }
}

/// <summary>
/// Lectura del SHA-256 publicado de una descarga: línea <c>SHA256: &lt;hash&gt;</c> en las notas de
/// la release, asset <c>*.sha256</c> o el digest del propio asset de GitHub.
/// </summary>
public static class ReleaseIntegrity
{
    private static readonly Regex LabelledHash = new(
        @"SHA-?256\s*[:\-=]?\s*(?<hash>[A-Fa-f0-9]{64})",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static readonly Regex BareHash = new(
        @"(?<![A-Fa-f0-9])(?<hash>[A-Fa-f0-9]{64})(?![A-Fa-f0-9])",
        RegexOptions.CultureInvariant);

    public static string? ExtractSha256(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;

        var match = LabelledHash.Match(text);
        if (match.Success) return match.Groups["hash"].Value.ToUpperInvariant();

        if (!text.Contains("sha", StringComparison.OrdinalIgnoreCase)) return null;

        match = BareHash.Match(text);
        return match.Success ? match.Groups["hash"].Value.ToUpperInvariant() : null;
    }

    /// <summary>El asset <c>*.sha256</c> contiene o solo el hash o la salida de <c>sha256sum</c>.</summary>
    public static string? ExtractSha256FromChecksumFile(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return null;
        var match = BareHash.Match(content);
        return match.Success ? match.Groups["hash"].Value.ToUpperInvariant() : null;
    }

    public static bool IsSha256(string? value) => value is { Length: 64 } && value.All(Uri.IsHexDigit);

    public static string FormatBytes(long bytes) => bytes switch
    {
        < 0 => "—",
        < 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes} B"),
        < 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:0.#} KB"),
        < 1024L * 1024 * 1024 => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024.0:0.0} MB"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0 / 1024.0 / 1024.0:0.00} GB")
    };
}
