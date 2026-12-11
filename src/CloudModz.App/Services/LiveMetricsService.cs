using System.Runtime.InteropServices;
using CloudModz.Gaming.Monitoring;
using CloudModz.Optimization.Maintenance;

namespace CloudModz.App.Services;

public sealed record LiveMetrics(
    DateTime CapturedAt,
    double? CpuPercent,
    double? GpuPercent,
    int MemoryLoadPercent,
    long TotalMemoryBytes,
    long AvailableMemoryBytes,
    double? DiskUsedPercent,
    long FreeDiskBytes)
{
    public double MemoryUsedPercent => Math.Clamp(MemoryLoadPercent, 0, 100);
}

/// <summary>
/// Muestreo ligero de CPU, RAM, GPU y disco. La CPU se calcula por diferencias de
/// GetSystemTimes; la GPU usa el contador de Windows. Si un dato no existe, se
/// devuelve null y la interfaz muestra No disponible en lugar de inventar un cero.
/// </summary>
public sealed class LiveMetricsService
{
    private readonly GpuUsageReader _gpu = new();
    private ulong _previousIdle;
    private ulong _previousKernel;
    private ulong _previousUser;
    private bool _hasCpuBaseline;

    public LiveMetricsService() => CaptureCpuTimes();

    public async Task<LiveMetrics> SampleAsync(CancellationToken ct)
    {
        var snapshot = SystemMetrics.Capture();
        var gpu = await _gpu.TryReadAsync(ct).ConfigureAwait(false);
        var cpu = ReadCpu();

        double? diskUsed = snapshot.SystemDiskTotalBytes > 0
            ? Math.Clamp((1d - snapshot.FreeDiskRatio) * 100d, 0, 100)
            : null;

        return new LiveMetrics(
            DateTime.Now,
            cpu,
            gpu,
            snapshot.MemoryLoadPercent,
            snapshot.TotalPhysicalBytes,
            snapshot.AvailablePhysicalBytes,
            diskUsed,
            snapshot.SystemDiskFreeBytes);
    }

    private double? ReadCpu()
    {
        var times = CaptureCpuTimes();
        if (!_hasCpuBaseline) return null;

        var idleDelta = times.Idle - _previousIdle;
        var kernelDelta = times.Kernel - _previousKernel;
        var userDelta = times.User - _previousUser;
        var total = kernelDelta + userDelta;

        _previousIdle = times.Idle;
        _previousKernel = times.Kernel;
        _previousUser = times.User;

        if (total == 0) return null;
        var busy = total > idleDelta ? total - idleDelta : 0;
        return Math.Clamp(busy * 100d / total, 0, 100);
    }

    private (ulong Idle, ulong Kernel, ulong User) CaptureCpuTimes()
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user))
        {
            _hasCpuBaseline = false;
            return (0, 0, 0);
        }

        var current = (ToUInt64(idle), ToUInt64(kernel), ToUInt64(user));
        if (!_hasCpuBaseline)
        {
            _previousIdle = current.Item1;
            _previousKernel = current.Item2;
            _previousUser = current.Item3;
            _hasCpuBaseline = true;
        }
        return current;
    }

    private static ulong ToUInt64(FileTime value) => ((ulong)value.High << 32) | value.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);
}