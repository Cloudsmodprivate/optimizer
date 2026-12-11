using System.Runtime.InteropServices;
using Microsoft.Extensions.Logging;

namespace CloudModz.Optimization.Maintenance;

public sealed record MemoryReport(long AvailableBefore, long AvailableAfter, bool Success, string Message)
{
    public long ReclaimedBytes => Math.Max(0, AvailableAfter - AvailableBefore);
}

/// <summary>
/// Libera la lista de espera (standby list) de Windows mediante NtSetSystemInformation,
/// el mismo mecanismo que usa RAMMap. No es magia: convierte memoria en caché en memoria disponible.
/// Requiere administrador y el privilegio SeProfileSingleProcessPrivilege.
/// </summary>
public sealed class MemoryOptimizer
{
    private const int SystemMemoryListInformation = 80;
    private const int MemoryPurgeStandbyList = 4;

    private readonly ILogger<MemoryOptimizer> _logger;

    public MemoryOptimizer(ILogger<MemoryOptimizer> logger) => _logger = logger;

    public Task<MemoryReport> ReleaseStandbyListAsync(CancellationToken ct) => Task.Run(() =>
    {
        var before = AvailableBytes();

        if (!TryEnablePrivilege("SeProfileSingleProcessPrivilege"))
        {
            return new MemoryReport(before, before, false,
                "Se requieren permisos de administrador para liberar la memoria en espera.");
        }

        var command = MemoryPurgeStandbyList;
        var status = NtSetSystemInformation(SystemMemoryListInformation, ref command, sizeof(int));

        if (status != 0)
        {
            _logger.LogWarning("NtSetSystemInformation devolvió {Status}.", status);
            return new MemoryReport(before, AvailableBytes(), false,
                $"Windows rechazó la purga de memoria (código 0x{status:X8}).");
        }

        var after = AvailableBytes();
        _logger.LogInformation("Lista de espera purgada: {Before} MB -> {After} MB.", before / 1048576, after / 1048576);

        var freed = after - before;
        var message = freed > 0
            ? $"Se liberaron {Maintenance.Format(freed)} de memoria en espera."
            : "Windows no tenía memoria en espera que liberar en este momento.";

        return new MemoryReport(before, after, true, message);
    }, ct);

    private static long AvailableBytes()
    {
        var status = new MemoryStatusEx { dwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
        return GlobalMemoryStatusEx(ref status) ? (long)status.ullAvailPhys : 0;
    }

    private static bool TryEnablePrivilege(string privilege)
    {
        if (!OpenProcessToken(GetCurrentProcess(), TokenAdjustPrivileges | TokenQuery, out var token))
        {
            return false;
        }

        try
        {
            if (!LookupPrivilegeValue(null, privilege, out var luid)) return false;

            var tp = new TokenPrivileges
            {
                PrivilegeCount = 1,
                Luid = luid,
                Attributes = SePrivilegeEnabled
            };

            return AdjustTokenPrivileges(token, false, ref tp, 0, IntPtr.Zero, IntPtr.Zero)
                   && Marshal.GetLastWin32Error() == 0;
        }
        finally
        {
            CloseHandle(token);
        }
    }

    private const uint TokenAdjustPrivileges = 0x0020;
    private const uint TokenQuery = 0x0008;
    private const uint SePrivilegeEnabled = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct Luid
    {
        public uint LowPart;
        public int HighPart;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TokenPrivileges
    {
        public uint PrivilegeCount;
        public Luid Luid;
        public uint Attributes;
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

    [DllImport("ntdll.dll")]
    private static extern int NtSetSystemInformation(int infoClass, ref int info, int length);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GlobalMemoryStatusEx(ref MemoryStatusEx status);

    [DllImport("kernel32.dll")]
    private static extern IntPtr GetCurrentProcess();

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool LookupPrivilegeValue(string? system, string name, out Luid luid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool AdjustTokenPrivileges(IntPtr token, bool disableAll, ref TokenPrivileges state,
        int bufferLength, IntPtr previousState, IntPtr returnLength);
}
