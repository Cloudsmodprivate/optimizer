using System.Diagnostics;
using System.IO;
using Microsoft.Extensions.Logging;

namespace CloudModz.Benchmark;

/// <summary>Procedencia de una métrica: medida de verdad, estimada o no disponible.</summary>
public enum MetricSource
{
    Measured,
    Estimated,
    Unavailable
}

public sealed record BenchmarkMetric(
    string Id,
    string Name,
    string Unit,
    double Value,
    MetricSource Source,
    string Detail)
{
    public bool HasValue => Source != MetricSource.Unavailable;
}

public sealed record BenchmarkRun(
    string Id,
    DateTimeOffset Timestamp,
    string Machine,
    IReadOnlyList<BenchmarkMetric> Metrics);

public sealed record MetricDelta(
    string Id,
    string Name,
    string Unit,
    double Before,
    double After,
    double PercentChange,
    bool HigherIsBetter,
    bool Improved);

/// <summary>
/// Batería de mediciones reales y reproducibles. No inventa cifras: lo que no se puede
/// medir sin instrumentación externa se marca como no disponible.
/// </summary>
public sealed class BenchmarkSuite
{
    private const int CpuIterations = 40_000_000;
    private const long MemoryBytes = 32L * 1024 * 1024;
    private const int DiskChunkBytes = 1024 * 1024;
    private const int DiskChunks = 64;

    private readonly ILogger<BenchmarkSuite> _logger;

    public BenchmarkSuite(ILogger<BenchmarkSuite> logger) => _logger = logger;

    public async Task<BenchmarkRun> RunAsync(string machine, IProgress<string>? progress, CancellationToken ct)
    {
        var metrics = new List<BenchmarkMetric>();

        progress?.Report("Calentando el procesador…");
        _ = MeasureCpu(Math.Min(CpuIterations, 5_000_000));

        progress?.Report("Midiendo 1 núcleo…");
        ct.ThrowIfCancellationRequested();
        metrics.Add(MeasureCpuSingle());
        await Task.Yield();

        progress?.Report("Midiendo todos los núcleos…");
        ct.ThrowIfCancellationRequested();
        metrics.Add(await MeasureCpuMultiAsync(ct).ConfigureAwait(false));

        progress?.Report("Midiendo memoria…");
        ct.ThrowIfCancellationRequested();
        metrics.Add(MeasureMemory());

        progress?.Report("Midiendo disco…");
        ct.ThrowIfCancellationRequested();
        foreach (var metric in await MeasureDiskAsync(ct).ConfigureAwait(false)) metrics.Add(metric);

        progress?.Report("Midiendo latencia del temporizador…");
        ct.ThrowIfCancellationRequested();
        metrics.Add(MeasureTimerLatency());

        progress?.Report("Midiendo arranque de procesos…");
        ct.ThrowIfCancellationRequested();
        metrics.Add(await MeasureProcessStartAsync(ct).ConfigureAwait(false));

        metrics.Add(new BenchmarkMetric("gpu.present", "Presentación de GPU", "ms", 0, MetricSource.Unavailable,
            "No se puede medir desde el propio sistema sin instrumentación de la GPU; no se estima."));

        var run = new BenchmarkRun(DateTime.UtcNow.ToString("yyyyMMdd-HHmmss"), DateTimeOffset.Now, machine, metrics);
        _logger.LogInformation("Benchmark completado: {Count} métricas", metrics.Count);
        return run;
    }

    private static BenchmarkMetric MeasureCpuSingle()
    {
        var best = double.MaxValue;
        for (var pass = 0; pass < 3; pass++)
        {
            var ms = MeasureCpu(CpuIterations);
            if (ms < best) best = ms;
        }

        var opsPerSecond = CpuIterations / (best / 1000d) / 1_000_000d;
        return new BenchmarkMetric("cpu.single", "CPU · 1 núcleo", "Mops/s", Math.Round(opsPerSecond, 1),
            MetricSource.Measured, $"Mejor de 3 pasadas de {CpuIterations / 1_000_000} M operaciones en punto flotante.");
    }

    private static double MeasureCpu(int iterations)
    {
        var watch = Stopwatch.StartNew();
        var acc = 1.0;
        for (var i = 0; i < iterations; i++)
        {
            acc = acc * 1.0000001 + 0.5;
            if ((i & 0xFFFFF) == 0) acc += 0.000001;
        }

        watch.Stop();
        GC.KeepAlive(acc);
        return watch.Elapsed.TotalMilliseconds;
    }

    private static async Task<BenchmarkMetric> MeasureCpuMultiAsync(CancellationToken ct)
    {
        var workers = Environment.ProcessorCount;
        var total = CpuIterations * workers / 2;
        var perWorker = total / workers;

        var watch = Stopwatch.StartNew();
        var tasks = new Task[workers];
        for (var i = 0; i < workers; i++)
        {
            tasks[i] = Task.Run(() => MeasureCpu(perWorker), ct);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        watch.Stop();

        var opsPerSecond = (double)perWorker * workers / watch.Elapsed.TotalSeconds / 1_000_000d;
        return new BenchmarkMetric("cpu.multi", "CPU · todos los núcleos", "Mops/s", Math.Round(opsPerSecond, 1),
            MetricSource.Measured, $"{workers} hilos en paralelo, {perWorker / 1_000_000} M operaciones por hilo.");
    }

    private static BenchmarkMetric MeasureMemory()
    {
        var source = new long[MemoryBytes / sizeof(long)];
        var destination = new long[source.Length];
        for (var i = 0; i < source.Length; i += 4096) source[i] = i;

        Buffer.BlockCopy(source, 0, destination, 0, (int)MemoryBytes);

        var best = 0d;
        for (var pass = 0; pass < 5; pass++)
        {
            var watch = Stopwatch.StartNew();
            Buffer.BlockCopy(source, 0, destination, 0, (int)MemoryBytes);
            watch.Stop();

            var gbs = MemoryBytes / (1024d * 1024d * 1024d) / watch.Elapsed.TotalSeconds;
            if (gbs > best) best = gbs;
        }

        GC.KeepAlive(destination);
        return new BenchmarkMetric("mem.copy", "Memoria · copia", "GB/s", Math.Round(best, 2),
            MetricSource.Measured, "Mejor de 5 copias de 32 MB con Buffer.BlockCopy (excluye asignación).");
    }

    private static async Task<IReadOnlyList<BenchmarkMetric>> MeasureDiskAsync(CancellationToken ct)
    {
        var path = Path.Combine(Path.GetTempPath(), $"cloudmodz-bench-{Guid.NewGuid():N}.bin");
        var buffer = new byte[DiskChunkBytes];
        Random.Shared.NextBytes(buffer);

        try
        {
            var writeWatch = Stopwatch.StartNew();
            await using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                             DiskChunkBytes, FileOptions.SequentialScan))
            {
                for (var i = 0; i < DiskChunks; i++)
                {
                    await stream.WriteAsync(buffer, ct).ConfigureAwait(false);
                }

                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            writeWatch.Stop();

            var readWatch = Stopwatch.StartNew();
            await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read,
                             DiskChunkBytes, FileOptions.SequentialScan))
            {
                var sink = new byte[DiskChunkBytes];
                for (var i = 0; i < DiskChunks; i++)
                {
                    await stream.ReadExactlyAsync(sink, ct).ConfigureAwait(false);
                }
            }

            readWatch.Stop();

            var megabytes = DiskChunks;
            return
            [
                new BenchmarkMetric("disk.write", "Disco · escritura", "MB/s",
                    Math.Round(megabytes / writeWatch.Elapsed.TotalSeconds, 1), MetricSource.Measured,
                    "64 MB en bloques de 1 MB en la carpeta temporal del sistema."),
                new BenchmarkMetric("disk.read", "Disco · lectura", "MB/s",
                    Math.Round(megabytes / readWatch.Elapsed.TotalSeconds, 1), MetricSource.Measured,
                    "Lectura de los mismos 64 MB con caché del sistema (FS caché incluida).")
            ];
        }
        catch (Exception ex)
        {
            return
            [
                new BenchmarkMetric("disk.write", "Disco · escritura", "MB/s", 0, MetricSource.Unavailable,
                    "No se pudo escribir el archivo de prueba: " + ex.Message),
                new BenchmarkMetric("disk.read", "Disco · lectura", "MB/s", 0, MetricSource.Unavailable,
                    "No se pudo leer el archivo de prueba: " + ex.Message)
            ];
        }
        finally
        {
            try { File.Delete(path); } catch { /* el archivo temporal queda para el limpiador del sistema */ }
        }
    }

    private static BenchmarkMetric MeasureTimerLatency()
    {
        var stop = Stopwatch.StartNew();
        for (var i = 0; i < 50; i++) Thread.Sleep(1);
        stop.Stop();

        var average = stop.Elapsed.TotalMilliseconds / 50d;
        return new BenchmarkMetric("latency.timer", "Latencia de temporizador", "ms", Math.Round(average, 2),
            MetricSource.Measured, "Media real de 50 esperas de 1 ms; valores altos indican un temporizador de 15,6 ms.");
    }

    private static async Task<BenchmarkMetric> MeasureProcessStartAsync(CancellationToken ct)
    {
        const int Samples = 5;
        var total = 0d;
        var completed = 0;

        try
        {
            for (var i = 0; i < Samples; i++)
            {
                var watch = Stopwatch.StartNew();
                var info = new ProcessStartInfo("cmd.exe", "/c exit")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                };
                using var process = Process.Start(info);
                if (process is null) continue;
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
                watch.Stop();
                total += watch.Elapsed.TotalMilliseconds;
                completed++;
            }
        }
        catch (Exception ex)
        {
            return new BenchmarkMetric("proc.start", "Arranque de proceso", "ms", 0, MetricSource.Unavailable,
                "No se pudo medir: " + ex.Message);
        }

        if (completed == 0)
        {
            return new BenchmarkMetric("proc.start", "Arranque de proceso", "ms", 0, MetricSource.Unavailable,
                "No se pudo lanzar ningún proceso de prueba.");
        }

        return new BenchmarkMetric("proc.start", "Arranque de proceso", "ms", Math.Round(total / completed, 1),
            MetricSource.Measured, $"Media de {completed} arranques de cmd.exe /c exit.");
    }

    public static bool HigherIsBetter(string id) => id is not ("latency.timer" or "proc.start");

    public static IReadOnlyList<MetricDelta> Compare(BenchmarkRun before, BenchmarkRun after)
    {
        var deltas = new List<MetricDelta>();

        foreach (var current in after.Metrics)
        {
            var previous = before.Metrics.FirstOrDefault(m => m.Id == current.Id);
            if (previous is null || !previous.HasValue || !current.HasValue) continue;
            if (previous.Value <= 0) continue;

            var change = (current.Value - previous.Value) / previous.Value * 100d;
            var higherIsBetter = HigherIsBetter(current.Id);
            var improved = higherIsBetter ? change > 1 : change < -1;

            deltas.Add(new MetricDelta(current.Id, current.Name, current.Unit, previous.Value, current.Value,
                Math.Round(change, 1), higherIsBetter, improved));
        }

        return deltas;
    }
}
