using System.Runtime.InteropServices;

namespace CloudModz.Optimization.Maintenance;

public sealed record SystemSnapshot(
    long TotalPhysicalBytes,
    long AvailablePhysicalBytes,
    int MemoryLoadPercent,
    long SystemDiskTotalBytes,
    long SystemDiskFreeBytes)
{
    public double AvailableMemoryRatio => TotalPhysicalBytes == 0 ? 0 : (double)AvailablePhysicalBytes / TotalPhysicalBytes;
    public double FreeDiskRatio => SystemDiskTotalBytes == 0 ? 0 : (double)SystemDiskFreeBytes / SystemDiskTotalBytes;
}

/// <summary>Métricas reales del sistema, sin estimaciones.</summary>
public static class SystemMetrics
{
    public static SystemSnapshot Capture()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        var ok = GlobalMemoryStatusEx(ref status);

        long total = ok ? (long)status.ullTotalPhys : 0;
        long available = ok ? (long)status.ullAvailPhys : 0;
        var load = ok ? (int)status.dwMemoryLoad : 0;

        long diskTotal = 0;
        long diskFree = 0;

        try
        {
            var root = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
            var drive = new DriveInfo(root);
            if (drive.IsReady)
            {
                diskTotal = drive.TotalSize;
                diskFree = drive.AvailableFreeSpace;
            }
        }
        catch
        {
            // Sin acceso a la unidad del sistema: se informa 0 y la UI lo marca como no disponible.
        }

        return new SystemSnapshot(total, available, load, diskTotal, diskFree);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);
}
