using System.Management;
using System.Runtime.InteropServices;
using CloudModz.Hardware;
using CloudModz.Hardware.Cooling;
using CloudModz.Infrastructure.Persistence;
using Microsoft.Win32;

namespace CloudModz.App.Services;

public sealed record CpuHardwareInfo(
    string Model,
    int? PhysicalCores,
    int? LogicalThreads,
    int? MaxClockMhz);

public sealed record CpuCoreReading(int Index, double UsagePercent);

public sealed record CpuMonitorSnapshot(
    CpuHardwareInfo Hardware,
    IReadOnlyList<CpuCoreReading> CoreUsage,
    double? OverallPercent,
    int? CurrentClockMhz,
    double? TemperatureCelsius,
    string? TemperatureZone,
    string PowerPlanName,
    string PowerPlanGuid)
{
    public bool PerCoreAvailable => CoreUsage.Count > 0;
}

/// <summary>
/// Lectura real del procesador: uso por hilo lógico con los contadores de rendimiento de Windows,
/// frecuencia actual, temperatura de la zona más cercana al CPU y plan de energía activo del sistema.
/// Si WMI no expone los contadores por núcleo se devuelve la media global; nunca se inventan valores.
/// </summary>
public sealed class CpuMonitorService
{
    private static readonly TimeSpan HardwareCacheLifetime = TimeSpan.FromMinutes(5);

    private readonly IHardwareDetector _hardware;
    private readonly CoolingService _cooling;
    private readonly LiveMetricsService _live;
    private readonly SemaphoreSlim _hardwareGate = new(1, 1);
    private CpuHardwareInfo? _hardwareInfo;
    private DateTimeOffset _hardwareCapturedAt = DateTimeOffset.MinValue;

    public CpuMonitorService(IHardwareDetector hardware, CoolingService cooling, LiveMetricsService live)
    {
        _hardware = hardware;
        _cooling = cooling;
        _live = live;
    }

    public async Task<CpuHardwareInfo> GetHardwareAsync(CancellationToken ct)
    {
        if (_hardwareInfo is not null && DateTimeOffset.UtcNow - _hardwareCapturedAt < HardwareCacheLifetime)
            return _hardwareInfo;

        await _hardwareGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (_hardwareInfo is not null && DateTimeOffset.UtcNow - _hardwareCapturedAt < HardwareCacheLifetime)
                return _hardwareInfo;

            var snapshot = await _hardware.DetectAsync(ct).ConfigureAwait(false);
            _hardwareInfo = new CpuHardwareInfo(
                string.IsNullOrWhiteSpace(snapshot.Cpu.Name.Value) ? "Procesador no identificado" : snapshot.Cpu.Name.Value!,
                snapshot.Cpu.Cores.HasValue ? snapshot.Cpu.Cores.Value : null,
                snapshot.Cpu.Threads.HasValue ? snapshot.Cpu.Threads.Value : null,
                snapshot.Cpu.MaxClockMhz.HasValue ? snapshot.Cpu.MaxClockMhz.Value : null);
            _hardwareCapturedAt = DateTimeOffset.UtcNow;
            return _hardwareInfo;
        }
        finally
        {
            _hardwareGate.Release();
        }
    }

    public async Task<CpuMonitorSnapshot> SampleAsync(CancellationToken ct)
    {
        var hardware = await GetHardwareAsync(ct).ConfigureAwait(false);

        var (cores, currentClock) = await Task.Run(() => ReadPerformanceCounters(ct), ct).ConfigureAwait(false);
        var power = ReadActivePowerPlan();

        double? overall = cores.Count > 0
            ? Math.Round(cores.Average(core => core.UsagePercent), 0)
            : await ReadOverallFallbackAsync(ct).ConfigureAwait(false);

        var (temperature, zone) = await ReadCpuTemperatureAsync(ct).ConfigureAwait(false);

        return new CpuMonitorSnapshot(
            hardware,
            cores,
            overall,
            currentClock,
            temperature,
            zone,
            power.Name,
            power.Guid);
    }

    private async Task<double?> ReadOverallFallbackAsync(CancellationToken ct)
    {
        try
        {
            var sample = await _live.SampleAsync(ct).ConfigureAwait(false);
            return sample.CpuPercent;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private async Task<(double? Celsius, string? Zone)> ReadCpuTemperatureAsync(CancellationToken ct)
    {
        try
        {
            var snapshot = await _cooling.RefreshAsync(ct).ConfigureAwait(false);
            var readings = snapshot.Temperatures
                .Where(reading => reading.Celsius.HasValue)
                .Select(reading => (reading.Zone, Celsius: reading.Celsius!.Value))
                .ToList();
            if (readings.Count == 0) return (null, null);

            // Las lecturas "GPU" o "NVMe" no son del procesador: si el equipo no expone la zona del CPU
            // (habitual sin WinRing0) se devuelve N/D en lugar de etiquetar la temperatura de la GPU como CPU.
            var preferred = readings.FirstOrDefault(reading =>
                (reading.Zone.Contains("CPU", StringComparison.OrdinalIgnoreCase)
                 || reading.Zone.Contains("Package", StringComparison.OrdinalIgnoreCase)
                 || reading.Zone.Contains("Core", StringComparison.OrdinalIgnoreCase)
                 || reading.Zone.Contains("Tctl", StringComparison.OrdinalIgnoreCase)
                 || reading.Zone.Contains("Procesador", StringComparison.OrdinalIgnoreCase))
                && !reading.Zone.Contains("GPU", StringComparison.OrdinalIgnoreCase)
                && !reading.Zone.Contains("NVMe", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(preferred.Zone)) return (Math.Round(preferred.Celsius, 1), preferred.Zone);

            return (null, null);
        }
        catch (Exception)
        {
            return (null, null);
        }
    }

    private static (IReadOnlyList<CpuCoreReading> Cores, int? CurrentClockMhz) ReadPerformanceCounters(CancellationToken ct)
    {
        var cores = new List<CpuCoreReading>();
        int? currentClock = null;

        try
        {
            using var processorSearcher = new ManagementObjectSearcher(
                new ObjectQuery("SELECT CurrentClockSpeed FROM Win32_Processor"));
            processorSearcher.Options.Timeout = TimeSpan.FromSeconds(3);
            foreach (ManagementObject item in processorSearcher.Get())
            {
                using (item)
                {
                    var raw = item["CurrentClockSpeed"];
                    if (raw is not null)
                    {
                        var value = Convert.ToInt32(raw);
                        if (value > 0) currentClock = value;
                    }
                    break;
                }
            }
        }
        catch (Exception)
        {
            // La frecuencia actual no siempre está expuesta; se mostrará la máxima detectada.
        }

        try
        {
            using var searcher = new ManagementObjectSearcher(
                new ObjectQuery("SELECT Name, PercentProcessorTime FROM Win32_PerfFormattedData_PerfOS_Processor"));
            searcher.Options.Timeout = TimeSpan.FromSeconds(3);
            foreach (ManagementObject item in searcher.Get())
            {
                ct.ThrowIfCancellationRequested();
                using (item)
                {
                    var name = item["Name"]?.ToString();
                    if (!int.TryParse(name, out var index)) continue;

                    var raw = item["PercentProcessorTime"];
                    if (raw is null) continue;
                    var usage = Math.Clamp(Convert.ToDouble(raw), 0, 100);
                    cores.Add(new CpuCoreReading(index, usage));
                }
            }
        }
        catch (Exception)
        {
            // Los contadores de rendimiento pueden estar deshabilitados; el llamador usa la media global.
        }

        cores.Sort((left, right) => left.Index.CompareTo(right.Index));
        return (cores, currentClock);
    }

    private static (string Name, string Guid) ReadActivePowerPlan()
    {
        const string schemesPath = @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes";
        try
        {
            using var schemes = Registry.LocalMachine.OpenSubKey(schemesPath);
            var active = schemes?.GetValue("ActivePowerScheme") as string;
            if (string.IsNullOrWhiteSpace(active)) return (DefaultPlanName(Guid.Empty.ToString()), string.Empty);

            var guid = active.Trim();
            var mapped = DefaultPlanName(guid);
            if (!string.IsNullOrEmpty(mapped)) return (mapped, guid);

            using var scheme = Registry.LocalMachine.OpenSubKey($@"{schemesPath}\{guid}");
            var friendly = scheme?.GetValue("FriendlyName") as string;
            var resolved = ResolveIndirectString(friendly);
            if (string.IsNullOrWhiteSpace(resolved))
            {
                var description = scheme?.GetValue("Description") as string;
                resolved = ResolveIndirectString(description);
            }

            return (string.IsNullOrWhiteSpace(resolved) ? "Plan personalizado" : resolved, guid);
        }
        catch (Exception)
        {
            return ("No disponible", string.Empty);
        }
    }

    private static string DefaultPlanName(string guid) => guid.Trim().ToLowerInvariant() switch
    {
        "381b4222-f694-41f0-9685-ff5bb260df2e" => "Equilibrado",
        "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c" => "Alto rendimiento",
        "a1841308-3541-4fab-bc81-f71556f20b4a" => "Economizador",
        "e9a42b02-d5df-448d-aa00-03f14749eb61" => "Rendimiento máximo",
        _ => string.Empty
    };

    private static string ResolveIndirectString(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        var value = raw.Trim();
        if (value.StartsWith('@'))
        {
            var buffer = new System.Text.StringBuilder(512);
            if (SHLoadIndirectString(value, buffer, buffer.Capacity, IntPtr.Zero) == 0 && buffer.Length > 0)
                return buffer.ToString();
        }

        // Recurso sin resolver: "…\powrprof.dll,-13,Alto rendimiento" → última parte legible.
        var lastComma = value.LastIndexOf(',');
        if (lastComma >= 0 && lastComma < value.Length - 1) return value[(lastComma + 1)..].Trim();
        return value;
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int SHLoadIndirectString(string pszSource, System.Text.StringBuilder pszOutBuf, int cchOutBuf, IntPtr ppvReserved);
}
