using System.Management;

namespace CloudModz.Gaming.Monitoring;

/// <summary>
/// Uso de GPU a partir del contador de rendimiento de Windows. Se toma el motor más
/// cargado de cada adaptador (si se suman todos los motores el valor supera el 100 %).
/// </summary>
public sealed class GpuUsageReader
{
    private const string Query =
        "SELECT Name, UtilizationPercentage FROM Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine";

    public async Task<double> ReadAsync(CancellationToken ct)
        => await TryReadAsync(ct).ConfigureAwait(false) ?? 0;

    /// <summary>
    /// Devuelve null cuando el contador de GPU no existe o no se puede leer.
    /// Un cero real y una lectura ausente no son lo mismo.
    /// </summary>
    public Task<double?> TryReadAsync(CancellationToken ct) => Task.Run(() => TryRead(ct), ct);

    private static double? TryRead(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        try
        {
            using var searcher = new ManagementObjectSearcher("root\\cimv2", Query);
            var perAdapter = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);

            foreach (var item in searcher.Get())
            {
                ct.ThrowIfCancellationRequested();

                var name = item["Name"] as string;
                if (string.IsNullOrWhiteSpace(name)) continue;

                var value = Convert.ToDouble(item["UtilizationPercentage"] ?? 0);
                var adapter = AdapterKey(name);

                if (!perAdapter.TryGetValue(adapter, out var current) || value > current)
                {
                    perAdapter[adapter] = value;
                }
            }

            return perAdapter.Count == 0 ? null : Math.Clamp(perAdapter.Values.Sum(), 0, 100);
        }
        catch
        {
            // El contador no existe en algunos equipos; se informa ausencia, no un cero falso.
            return null;
        }
    }

    private static string AdapterKey(string instanceName)
    {
        const string marker = "luid_";
        var start = instanceName.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
        if (start < 0) return instanceName;

        var end = instanceName.IndexOf("_phys", start, StringComparison.OrdinalIgnoreCase);
        return end > start ? instanceName[start..end] : instanceName[start..];
    }
}