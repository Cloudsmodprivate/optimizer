using System.Collections.Concurrent;
using System.Diagnostics;

namespace CloudModz.Server.Services;

/// <summary>
/// Métricas reales del proceso HTTP (desde el arranque): solicitudes, errores 5xx, latencia media/máxima y
/// solicitudes por minuto en una ventana deslizante de dos horas. No persiste datos entre reinicios.
/// </summary>
public sealed class MetricsService
{
    private const int WindowMinutes = 120;

    private readonly ConcurrentDictionary<long, MinuteBucket> _minutes = new();
    private readonly TimeProvider _clock;
    private long _total;
    private long _errors;
    private long _totalMs;
    private long _maxMs;
    private long _lastMinuteStart;

    public MetricsService(TimeProvider clock)
    {
        _clock = clock;
        StartedUtc = clock.GetUtcNow();
        _lastMinuteStart = clock.GetUtcNow().ToUnixTimeSeconds() / 60;
    }

    public DateTimeOffset StartedUtc { get; }

    public void Record(int statusCode, double elapsedMs)
    {
        Interlocked.Increment(ref _total);
        if (statusCode >= 500) Interlocked.Increment(ref _errors);
        Interlocked.Add(ref _totalMs, (long)elapsedMs);
        UpdateMax((long)elapsedMs);

        var now = _clock.GetUtcNow();
        var minute = now.ToUnixTimeSeconds() / 60;
        var bucket = _minutes.GetOrAdd(minute, _ => new MinuteBucket());
        lock (bucket)
        {
            bucket.Count++;
            bucket.SumMs += (long)elapsedMs;
            if (statusCode >= 500) bucket.Errors++;
        }

        if (minute != _lastMinuteStart) _lastMinuteStart = minute;

        if (_minutes.Count > WindowMinutes * 2)
        {
            var cutoff = now.AddMinutes(-WindowMinutes).ToUnixTimeSeconds() / 60;
            foreach (var entry in _minutes)
                if (entry.Key < cutoff) _minutes.TryRemove(entry.Key, out _);
        }
    }

    private void UpdateMax(long value)
    {
        long current;
        do
        {
            current = Interlocked.Read(ref _maxMs);
            if (value <= current) return;
        } while (Interlocked.CompareExchange(ref _maxMs, value, current) != current);
    }

    public object Snapshot()
    {
        var now = _clock.GetUtcNow();
        var minute = now.ToUnixTimeSeconds() / 60;
        var lastMinute = _minutes.TryGetValue(minute, out var bucket) ? bucket.Count : 0;
        var total = Interlocked.Read(ref _total);
        var errors = Interlocked.Read(ref _errors);
        var totalMs = Interlocked.Read(ref _totalMs);

        var recent = _minutes.Where(entry => entry.Key >= minute - 5 && entry.Key <= minute)
            .Sum(entry => entry.Value.Count);
        var peakMinute = 0;
        foreach (var entry in _minutes.Where(entry => entry.Key >= minute - WindowMinutes))
            peakMinute = Math.Max(peakMinute, entry.Value.Count);

        return new
        {
            startedUtc = Hosting.TimeText.FormatUtc(StartedUtc),
            uptimeSeconds = (long)Math.Max(0, (now - StartedUtc).TotalSeconds),
            totalRequests = total,
            serverErrors = errors,
            averageMs = total == 0 ? 0 : Math.Round((double)totalMs / total, 1),
            maxMs = Interlocked.Read(ref _maxMs),
            requestsLastMinute = lastMinute,
            requestsLast5Minutes = recent,
            peakPerMinute = peakMinute
        };
    }

    private sealed class MinuteBucket
    {
        public int Count;
        public int Errors;
        public long SumMs;
    }
}

/// <summary>Middleware que mide cada petición HTTP para el panel de rendimiento.</summary>
public sealed class RequestMetricsMiddleware
{
    private readonly RequestDelegate _next;

    public RequestMetricsMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, MetricsService metrics)
    {
        var started = Stopwatch.GetTimestamp();
        try
        {
            await _next(context).ConfigureAwait(false);
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
            metrics.Record(context.Response.StatusCode, elapsed);
        }
    }
}
