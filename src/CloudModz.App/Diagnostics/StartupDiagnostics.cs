using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudModz.App.Diagnostics;

/// <summary>Etapa real del arranque. Se muestra en el splash y se guarda para diagnóstico.</summary>
public readonly record struct StartupProgress(double Percent, string Message);

public sealed record StartupStep(
    string Id,
    string Label,
    string Status,
    double DurationMs,
    string? Detail = null);

public sealed record StartupSnapshot(
    DateTimeOffset StartedUtc,
    string Version,
    string OperatingSystem,
    bool Elevated,
    double TotalMs,
    string? Failure,
    IReadOnlyList<StartupStep> Steps);

/// <summary>
/// Cronómetro y registro del arranque. Cada paso se mide de verdad: no hay porcentajes
/// inventados, el splash avanza cuando una etapa termina. El resultado queda en
/// %LOCALAPPDATA%\CloudModz\Optimizer\startup.json para la sección Diagnóstico.
/// </summary>
public sealed class StartupSession
{
    private readonly object _gate = new();
    private readonly List<StartupStep> _steps = [];
    private readonly Stopwatch _total = Stopwatch.StartNew();
    private readonly DateTimeOffset _started = DateTimeOffset.Now;

    public static StartupSession Current { get; } = new();

    public string? Failure { get; private set; }
    public bool HasFailure => Failure is not null;

    public IReadOnlyList<StartupStep> Steps
    {
        get { lock (_gate) return _steps.ToArray(); }
    }

    public T Measure<T>(string id, string label, Func<T> action)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var result = action();
            Add(id, label, "OK", watch.Elapsed.TotalMilliseconds);
            return result;
        }
        catch (Exception ex)
        {
            Add(id, label, "ERROR", watch.Elapsed.TotalMilliseconds, ex.Message);
            Failure ??= $"{label}: {ex.Message}";
            throw;
        }
    }

    public async Task<T> MeasureAsync<T>(string id, string label, Func<Task<T>> action)
    {
        var watch = Stopwatch.StartNew();
        try
        {
            var result = await action().ConfigureAwait(true);
            Add(id, label, "OK", watch.Elapsed.TotalMilliseconds);
            return result;
        }
        catch (Exception ex)
        {
            Add(id, label, "ERROR", watch.Elapsed.TotalMilliseconds, ex.Message);
            Failure ??= $"{label}: {ex.Message}";
            throw;
        }
    }

    public void Add(string id, string label, string status, double durationMs, string? detail = null)
    {
        lock (_gate)
        {
            _steps.Add(new StartupStep(id, label, status, Math.Round(durationMs, 1), detail));
        }
    }

    public void Fail(string id, string label, Exception ex, double durationMs = 0)
    {
        Add(id, label, "ERROR", durationMs, ex.Message);
        Failure ??= $"{label}: {ex.Message}";
    }

    public string SnapshotPath => Path.Combine(DataDirectory, "startup.json");

    private static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudModz", "Optimizer");

    public StartupSnapshot Snapshot() => new(
        _started,
        typeof(StartupSession).Assembly.GetName().Version?.ToString() ?? "1.0.0",
        Environment.OSVersion.VersionString,
        CloudModz.Infrastructure.Security.Elevation.IsElevated,
        Math.Round(_total.Elapsed.TotalMilliseconds, 1),
        Failure,
        Steps);

    /// <summary>Escribe el informe de esta ejecución. Nunca lanza: un fallo al guardar no debe tumbar el arranque.</summary>
    public string? Write()
    {
        try
        {
            Directory.CreateDirectory(DataDirectory);
            var json = JsonSerializer.Serialize(Snapshot(), JsonOptions);
            File.WriteAllText(SnapshotPath, json);

            var line = $"{DateTimeOffset.Now:O}\t{(Failure is null ? "OK" : "ERROR")}\t{_total.Elapsed.TotalMilliseconds:0} ms\t{Failure}";
            File.AppendAllText(Path.Combine(DataDirectory, "startup-history.log"), line + Environment.NewLine);
            return SnapshotPath;
        }
        catch
        {
            return null;
        }
    }

    public static StartupSnapshot? LoadLast()
    {
        try
        {
            var path = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "CloudModz", "Optimizer", "startup.json");
            if (!File.Exists(path)) return null;
            return JsonSerializer.Deserialize<StartupSnapshot>(File.ReadAllText(path), JsonOptions);
        }
        catch
        {
            return null;
        }
    }

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };
}
