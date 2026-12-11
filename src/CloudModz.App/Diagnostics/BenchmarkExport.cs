using System.IO;
using System.Text;
using CloudModz.Benchmark;

namespace CloudModz.App.Diagnostics;

/// <summary>
/// Ejecuta la batería de mediciones sin abrir la interfaz y escribe el resultado en texto.
/// Uso: CloudModzOptimizer.exe --bench &lt;archivo&gt;
/// </summary>
public static class BenchmarkExport
{
    public static string? GetOutputPath(string[] args)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], "--bench", StringComparison.OrdinalIgnoreCase)) return args[i + 1];
        }

        return null;
    }

    public static async Task<(BenchmarkRun Run, int Measured)> WriteAsync(BenchmarkSuite suite, string path,
        string machine, CancellationToken ct)
    {
        var run = await suite.RunAsync(machine, null, ct).ConfigureAwait(false);

        var text = new StringBuilder();
        text.AppendLine($"CLOUD MODZ OPTIMIZER · benchmark {run.Timestamp:yyyy-MM-dd HH:mm:ss}");
        text.AppendLine($"Equipo: {run.Machine}");
        text.AppendLine();

        foreach (var metric in run.Metrics)
        {
            var value = metric.HasValue ? $"{metric.Value:0.##} {metric.Unit}" : "no disponible";
            text.AppendLine($"{metric.Name,-32} {value,-18} [{metric.Source}]");
            text.AppendLine($"  {metric.Detail}");
        }

        var folder = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
        await File.WriteAllTextAsync(path, text.ToString(), Encoding.UTF8, ct).ConfigureAwait(false);
        return (run, run.Metrics.Count(m => m.HasValue));
    }
}
