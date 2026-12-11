using System.Runtime.InteropServices;

namespace CloudModz.Gaming.Monitoring;

public sealed record LoadSample(
    double CpuPercent,
    double MemoryPercent,
    ulong AvailableBytes,
    ulong TotalBytes,
    double GpuPercent,
    DateTimeOffset At);

/// <summary>
/// Lectura real de carga del sistema con contadores nativos de Windows.
/// La primera muestra de CPU es 0 porque necesita dos lecturas para calcular la diferencia.
/// </summary>
public sealed class SystemLoadSampler
{
    private ulong _idle;
    private ulong _kernel;
    private ulong _user;
    private bool _hasBaseline;

    public LoadSample Sample(double gpuPercent)
    {
        var memory = new MemoryStatusEx { Length = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        var memoryOk = GlobalMemoryStatusEx(ref memory);

        var cpu = ReadCpuPercent();

        return new LoadSample(
            cpu,
            memoryOk ? memory.MemoryLoad : 0,
            memoryOk ? memory.AvailablePhysical : 0,
            memoryOk ? memory.TotalPhysical : 0,
            Math.Clamp(gpuPercent, 0, 100),
            DateTimeOffset.Now);
    }

    private double ReadCpuPercent()
    {
        if (!GetSystemTimes(out var idleTime, out var kernelTime, out var userTime))
        {
            return 0;
        }

        var idle = ToUInt64(idleTime);
        var kernel = ToUInt64(kernelTime);
        var user = ToUInt64(userTime);

        if (!_hasBaseline)
        {
            _idle = idle;
            _kernel = kernel;
            _user = user;
            _hasBaseline = true;
            return 0;
        }

        var idleDelta = idle - _idle;
        var totalDelta = (kernel - _kernel) + (user - _user);

        _idle = idle;
        _kernel = kernel;
        _user = user;

        if (totalDelta == 0)
        {
            return 0;
        }

        var busy = totalDelta > idleDelta ? totalDelta - idleDelta : 0;
        return Math.Clamp(busy * 100.0 / totalDelta, 0, 100);
    }

    private static ulong ToUInt64(FileTime value) => ((ulong)value.High << 32) | value.Low;

    [StructLayout(LayoutKind.Sequential)]
    private struct FileTime
    {
        public uint Low;
        public uint High;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint Length;
        public uint MemoryLoad;
        public ulong TotalPhysical;
        public ulong AvailablePhysical;
        public ulong TotalPageFile;
        public ulong AvailablePageFile;
        public ulong TotalVirtual;
        public ulong AvailableVirtual;
        public ulong AvailableExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetSystemTimes(out FileTime idleTime, out FileTime kernelTime, out FileTime userTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx buffer);
}
