using System.Globalization;
using System.Text;

namespace CloudModz.Updater;

/// <summary>Registro diario en <c>%LOCALAPPDATA%\CloudModz\Optimizer\logs</c>. Nunca lanza.</summary>
internal sealed class UpdaterLog
{
    private readonly object _gate = new();

    public UpdaterLog(UpdatePaths paths)
    {
        try
        {
            Directory.CreateDirectory(paths.LogsDirectory);
            FilePath = Path.Combine(paths.LogsDirectory, $"updater-{DateTime.Now:yyyyMMdd}.log");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            FilePath = Path.Combine(Path.GetTempPath(), $"cloudmodz-updater-{DateTime.Now:yyyyMMdd}.log");
        }
    }

    public string FilePath { get; }

    public void Info(string message) => Write("INFO", message, null);

    public void Warn(string message) => Write("WARN", message, null);

    public void Error(string message, Exception? exception = null) => Write("ERROR", message, exception);

    public void Write(string level, string message, Exception? exception)
    {
        var line = new StringBuilder()
            .Append('[').Append(DateTimeOffset.UtcNow.ToString("O", CultureInfo.InvariantCulture)).Append("] ")
            .Append('[').Append(level).Append("] ")
            .Append(message);

        if (exception is not null)
        {
            line.Append(" | ").Append(exception.GetType().Name).Append(": ").Append(exception.Message);
        }

        line.AppendLine();

        lock (_gate)
        {
            try
            {
                File.AppendAllText(FilePath, line.ToString(), Encoding.UTF8);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                // El log es informativo: su fallo no puede tumbar una actualización.
            }
        }
    }
}
