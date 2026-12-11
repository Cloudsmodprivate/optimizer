using System.IO;
using System.Text.Json;

namespace CloudModz.Benchmark;

/// <summary>
/// Guarda cada medición en el almacenamiento del usuario, nunca junto al ejecutable.
/// </summary>
public sealed class BenchmarkStore
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public BenchmarkStore(string? root = null)
    {
        Folder = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudModz", "Optimizer", "benchmarks");
        Directory.CreateDirectory(Folder);
    }

    public string Folder { get; }

    public async Task SaveAsync(BenchmarkRun run, CancellationToken ct)
    {
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"bench-{run.Id}.json");
        var json = JsonSerializer.Serialize(run, Options);
        await File.WriteAllTextAsync(path, json, ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<BenchmarkRun>> LoadAsync(int limit, CancellationToken ct)
    {
        if (!Directory.Exists(Folder)) return [];

        var runs = new List<BenchmarkRun>();
        var files = Directory.EnumerateFiles(Folder, "bench-*.json")
            .OrderByDescending(File.GetLastWriteTimeUtc)
            .Take(limit);

        foreach (var file in files)
        {
            try
            {
                var json = await File.ReadAllTextAsync(file, ct).ConfigureAwait(false);
                var run = JsonSerializer.Deserialize<BenchmarkRun>(json, Options);
                if (run is not null) runs.Add(run);
            }
            catch (Exception ex) when (ex is IOException or JsonException)
            {
                // Un archivo corrupto no invalida el resto del historial de pruebas.
            }
        }

        return runs;
    }
}
