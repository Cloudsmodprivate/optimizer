using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace CloudModz.App.Diagnostics;

/// <summary>
/// Registro mínimo de arranque. Se escribe antes de crear la interfaz para
/// poder diagnosticar fallos que ocurren antes de que exista una ventana.
/// </summary>
internal static class StartupLog
{
    private const long MaxBytes = 2 * 1024 * 1024;
    private static readonly object Gate = new();

    public static string DirectoryPath { get; } = ResolveDirectory();
    public static string FilePath { get; } = Path.Combine(DirectoryPath, "startup.log");

    public static void WriteEnvironment()
    {
        var args = Environment.GetCommandLineArgs().Skip(1);
        var sb = new StringBuilder();
        sb.AppendLine("--- Entorno ---");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"Proceso: {RuntimeInformation.ProcessArchitecture} · 64 bits: {Environment.Is64BitProcess}");
        sb.AppendLine($"SO 64 bits: {Environment.Is64BitOperatingSystem}");
        sb.AppendLine($".NET: {Environment.Version}");
        sb.AppendLine($"EXE: {Environment.ProcessPath}");
        sb.AppendLine($"Base: {AppContext.BaseDirectory}");
        sb.AppendLine($"Args: {string.Join(" ", args)}");
        sb.AppendLine($"Interactivo: {Environment.UserInteractive}");
        sb.AppendLine($"Cultura: {System.Globalization.CultureInfo.CurrentCulture.Name}");
        sb.AppendLine($"Datos: {DirectoryPath}");
        WriteRaw(sb.ToString());
    }

    public static void Write(string message, Exception? exception = null)
    {
        var sb = new StringBuilder();
        sb.Append('[').Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz")).Append("] ").AppendLine(message);
        if (exception is not null) sb.AppendLine(exception.ToString());
        WriteRaw(sb.ToString());
    }

    private static void WriteRaw(string text)
    {
        try
        {
            lock (Gate)
            {
                Directory.CreateDirectory(DirectoryPath);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes)
                {
                    File.Move(FilePath, FilePath + ".old", overwrite: true);
                }

                File.AppendAllText(FilePath, text, new UTF8Encoding(false));
            }
        }
        catch
        {
            // Un fallo del registro nunca debe tumbar el arranque.
        }
    }

    private static string ResolveDirectory()
    {
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            if (!string.IsNullOrWhiteSpace(local))
                return Path.Combine(local, "CloudModz", "Optimizer", "logs");
        }
        catch
        {
            // Sin perfil: se usa TEMP.
        }

        try
        {
            return Path.Combine(Path.GetTempPath(), "CloudModzOptimizer");
        }
        catch
        {
            return AppContext.BaseDirectory;
        }
    }
}