using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using CloudModz.App.Diagnostics;

namespace CloudModz.App;

internal static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        StartupLog.Write("Entrada al proceso.");
        StartupLog.WriteEnvironment();

        if (args.Any(IsDiagnoseRequest))
        {
            StartupLog.Write("Modo diagnóstico solicitado.");
            var report = WriteDiagnosticReport();
            StartupLog.Write("Diagnóstico escrito en " + report);
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            StartupLog.Write("Excepción no controlada del dominio.", e.ExceptionObject as Exception);

        try
        {
            var app = new App();
            app.InitializeComponent();
            app.Run();
        }
        catch (Exception ex)
        {
            StartupLog.Write("Fallo fatal antes o durante la interfaz.", ex);
            try
            {
                MessageBox.Show(
                    "Cloud Modz Optimizer no pudo arrancar.\n\n" + ex.Message +
                    "\n\nSe guardó un informe en:\n" + StartupLog.FilePath +
                    "\n\nEnvía ese archivo para revisar el fallo.",
                    "Cloud Modz Optimizer", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            catch
            {
                // Sin interfaz: el registro ya quedó escrito.
            }

            Environment.Exit(1);
        }
    }

    private static bool IsDiagnoseRequest(string arg) =>
        arg.Equals("--diagnose", StringComparison.OrdinalIgnoreCase) ||
        arg.Equals("--diagnostico", StringComparison.OrdinalIgnoreCase);

    private static string WriteDiagnosticReport()
    {
        var sb = new StringBuilder();
        sb.AppendLine("Cloud Modz Optimizer · diagnóstico de arranque");
        sb.AppendLine($"Fecha: {DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss zzz}");
        sb.AppendLine($"OS: {RuntimeInformation.OSDescription} ({RuntimeInformation.OSArchitecture})");
        sb.AppendLine($"Proceso: {RuntimeInformation.ProcessArchitecture} · 64 bits: {Environment.Is64BitProcess}");
        sb.AppendLine($"SO 64 bits: {Environment.Is64BitOperatingSystem}");
        sb.AppendLine($".NET: {Environment.Version}");
        sb.AppendLine($"EXE: {Environment.ProcessPath}");
        sb.AppendLine($"Base: {AppContext.BaseDirectory}");
        sb.AppendLine($"Directorio actual: {Environment.CurrentDirectory}");
        sb.AppendLine($"Args: {string.Join(" ", Environment.GetCommandLineArgs().Skip(1))}");
        sb.AppendLine($"Interactivo: {Environment.UserInteractive}");
        sb.AppendLine($"Cultura: {System.Globalization.CultureInfo.CurrentCulture.Name}");
        sb.AppendLine($"Datos: {StartupLog.DirectoryPath}");
        sb.AppendLine($"Registro: {StartupLog.FilePath}");

        var exe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(exe) && File.Exists(exe))
        {
            var info = new FileInfo(exe);
            sb.AppendLine($"Tamaño EXE: {info.Length} bytes");
            sb.AppendLine($"EXE modificado: {info.LastWriteTime:yyyy-MM-dd HH:mm:ss}");
        }

        var text = sb.ToString();
        var candidates = new[]
        {
            Path.Combine(AppContext.BaseDirectory, "diagnostico.txt"),
            Path.Combine(Path.GetTempPath(), "CloudModzOptimizer-diagnostico.txt"),
            StartupLog.FilePath + ".diagnostico.txt"
        };

        foreach (var path in candidates)
        {
            try
            {
                File.WriteAllText(path, text, new UTF8Encoding(false));
                return path;
            }
            catch
            {
                // Se prueba la siguiente ubicación.
            }
        }

        return "no se pudo escribir el diagnóstico";
    }
}