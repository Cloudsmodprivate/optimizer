using System.Runtime.InteropServices;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Security;
using Microsoft.Extensions.Logging;

namespace CloudModz.Hardware;

public interface IHardwareDetector
{
    Task<HardwareSnapshot> DetectAsync(CancellationToken ct);
}

/// <summary>
/// Detección de hardware por WMI y API de Windows. Cada dato lleva su procedencia:
/// detectado, estimado o no disponible. Nunca se inventa un valor.
/// </summary>
public sealed class HardwareDetector : IHardwareDetector
{
    private readonly ILogger<HardwareDetector> _logger;

    public HardwareDetector(ILogger<HardwareDetector> logger) => _logger = logger;

    public Task<HardwareSnapshot> DetectAsync(CancellationToken ct) => Task.Run(() => Detect(ct), ct);

    private HardwareSnapshot Detect(CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();

        var cpu = DetectCpu();
        var gpus = DetectGpus();
        var (total, modules, speed) = DetectMemory();
        var disks = DetectDisks();
        var monitors = DetectMonitors();
        var os = DetectOs();

        _logger.LogInformation("Hardware detectado: CPU={Cpu} GPU={Gpu} RAM={Ram}MB Discos={Disks}",
            cpu.Name.Display, gpus.Count > 0 ? gpus[0].Name : "?", total.HasValue ? total.Value / 1024 / 1024 : 0, disks.Count);

        return new HardwareSnapshot
        {
            Cpu = cpu,
            Gpus = gpus,
            TotalMemoryBytes = total,
            MemorySpeedMhz = speed,
            Modules = modules,
            Motherboard = DetectMotherboard(),
            Bios = DetectBios(),
            Disks = disks,
            Monitors = monitors,
            Os = os,
            HasBattery = DetectBattery(),
            IsElevated = Elevation.IsElevated,
            CapturedAt = DateTimeOffset.Now
        };
    }

    private static CpuInfo DetectCpu()
    {
        var raw = Wmi.Query("SELECT Name, NumberOfCores, NumberOfLogicalProcessors, MaxClockSpeed FROM Win32_Processor").FirstOrDefault();
        if (raw is null)
        {
            return new CpuInfo(
                DetectedValue<string>.Unavailable("WMI no devolvió procesador"),
                DetectedValue<int>.Unavailable("WMI no disponible"),
                DetectedValue<int>.Unavailable("WMI no disponible"),
                DetectedValue<int>.Unavailable("WMI no disponible"));
        }

        var name = Wmi.Str(raw, "Name")?.Trim();
        var cores = Wmi.Num(raw, "NumberOfCores") is { } c ? (int)c : (int?)null;
        var threads = Wmi.Num(raw, "NumberOfLogicalProcessors") is { } t ? (int)t : (int?)null;
        var clock = Wmi.Num(raw, "MaxClockSpeed") is { } m ? (int)m : (int?)null;
        raw.Dispose();

        return new CpuInfo(
            name is null ? DetectedValue<string>.Unavailable("Sin nombre") : DetectedValue<string>.Detected(name),
            cores is { } cv ? DetectedValue<int>.Detected(cv) : DetectedValue<int>.Unavailable("No reportado"),
            threads is { } tv ? DetectedValue<int>.Detected(tv) : DetectedValue<int>.Unavailable("No reportado"),
            clock is { } mv ? DetectedValue<int>.Detected(mv) : DetectedValue<int>.Unavailable("No reportado"));
    }

    private static IReadOnlyList<GpuInfo> DetectGpus()
    {
        var list = new List<GpuInfo>();
        foreach (var mo in Wmi.Query("SELECT Name, AdapterRAM, DriverVersion, PNPDeviceID FROM Win32_VideoController"))
        {
            var name = Wmi.Str(mo, "Name")?.Trim() ?? "GPU desconocida";
            var driver = Wmi.Str(mo, "DriverVersion")?.Trim();
            var ram = Wmi.Num(mo, "AdapterRAM");
            var pnp = Wmi.Str(mo, "PNPDeviceID") ?? string.Empty;
            mo.Dispose();

            list.Add(new GpuInfo(
                name,
                ClassifyVendor(name, pnp),
                string.IsNullOrWhiteSpace(driver) ? DetectedValue<string>.Unavailable("No reportado") : DetectedValue<string>.Detected(driver),
                ram is > 0 ? DetectedValue<long>.Estimated(ram.Value, "AdapterRAM está limitado a 4 GB en WMI") : DetectedValue<long>.Unavailable("No reportado")));
        }
        return list;
    }

    private static GpuVendor ClassifyVendor(string name, string pnp)
    {
        var text = name + " " + pnp;
        if (text.Contains("NVIDIA", StringComparison.OrdinalIgnoreCase) || pnp.Contains("VEN_10DE", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Nvidia;
        if (text.Contains("AMD", StringComparison.OrdinalIgnoreCase) || text.Contains("Radeon", StringComparison.OrdinalIgnoreCase) || pnp.Contains("VEN_1002", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Amd;
        if (text.Contains("Intel", StringComparison.OrdinalIgnoreCase) || pnp.Contains("VEN_8086", StringComparison.OrdinalIgnoreCase)) return GpuVendor.Intel;
        return GpuVendor.Other;
    }

    private static (DetectedValue<long> Total, IReadOnlyList<MemoryModule> Modules, DetectedValue<int> Speed) DetectMemory()
    {
        var modules = new List<MemoryModule>();
        long total = 0;
        int? fastest = null;

        foreach (var mo in Wmi.Query("SELECT Capacity, Speed, ConfiguredClockSpeed, Manufacturer, PartNumber FROM Win32_PhysicalMemory"))
        {
            var capacity = Wmi.Num(mo, "Capacity");
            var speed = Wmi.Num(mo, "ConfiguredClockSpeed") ?? Wmi.Num(mo, "Speed");
            var manufacturer = Wmi.Str(mo, "Manufacturer")?.Trim();
            var part = Wmi.Str(mo, "PartNumber")?.Trim();
            mo.Dispose();

            if (capacity is > 0) total += capacity.Value;
            if (speed is > 0 && (fastest is null || speed > fastest)) fastest = (int)speed.Value;

            modules.Add(new MemoryModule(
                capacity is > 0 ? DetectedValue<long>.Detected(capacity.Value) : DetectedValue<long>.Unavailable("No reportado"),
                speed is > 0 ? DetectedValue<int>.Detected((int)speed.Value) : DetectedValue<int>.Unavailable("No reportado"),
                string.IsNullOrWhiteSpace(manufacturer) ? DetectedValue<string>.Unavailable("No disponible") : DetectedValue<string>.Detected(manufacturer),
                string.IsNullOrWhiteSpace(part) ? DetectedValue<string>.Unavailable("No disponible") : DetectedValue<string>.Detected(part)));
        }

        var totalValue = total > 0
            ? DetectedValue<long>.Detected(total)
            : DetectedValue<long>.Unavailable("WMI no devolvió módulos de memoria");

        var speedValue = fastest is { } f
            ? DetectedValue<int>.Detected(f)
            : DetectedValue<int>.Unavailable("No reportado");

        return (totalValue, modules, speedValue);
    }

    private const string StorageScope = @"root\Microsoft\Windows\Storage";

    private static IReadOnlyList<DiskInfo> DetectDisks()
    {
        var systemDrive = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
        var list = new List<DiskInfo>();
        var diskNumbers = new List<int>();

        foreach (var mo in Wmi.Query("SELECT Model, Size, MediaType, InterfaceType, DeviceID, Index FROM Win32_DiskDrive"))
        {
            var model = Wmi.Str(mo, "Model")?.Trim() ?? "Disco desconocido";
            var size = Wmi.Num(mo, "Size");
            var media = Wmi.Str(mo, "MediaType") ?? string.Empty;
            var number = (int)(Wmi.Num(mo, "Index") ?? list.Count);
            mo.Dispose();

            var storage = media.Contains("SSD", StringComparison.OrdinalIgnoreCase)
                ? StorageMedia.Ssd
                : media.Contains("Fixed", StringComparison.OrdinalIgnoreCase) || media.Contains("External", StringComparison.OrdinalIgnoreCase) || media.Contains("Removable", StringComparison.OrdinalIgnoreCase)
                    ? StorageMedia.Hdd
                    : StorageMedia.Unknown;

            diskNumbers.Add(number);
            list.Add(new DiskInfo(
                model,
                storage,
                size is > 0 ? DetectedValue<long>.Detected(size.Value) : DetectedValue<long>.Unavailable("No reportado"),
                DetectedValue<long>.Unavailable("No disponible por disco"),
                IsSystemDisk: false));
        }

        // MediaType de Win32_DiskDrive no distingue SSD/NVMe. MSFT_PhysicalDisk vive en otro espacio de nombres.
        var physical = Wmi.Query("SELECT DeviceId, MediaType FROM MSFT_PhysicalDisk", StorageScope).ToList();
        for (var i = 0; i < physical.Count; i++)
        {
            var deviceId = Wmi.Num(physical[i], "DeviceId");
            var mediaType = Wmi.Num(physical[i], "MediaType");
            physical[i].Dispose();

            var index = deviceId is null ? -1 : diskNumbers.IndexOf((int)deviceId.Value);
            if (index < 0 || index >= list.Count) index = i;
            if (index >= list.Count) continue;

            var resolved = mediaType switch
            {
                3 => StorageMedia.Hdd,
                4 => StorageMedia.Ssd,
                5 => StorageMedia.Ssd,
                _ => list[index].Media
            };
            list[index] = list[index] with { Media = resolved };
        }

        // El disco del sistema se resuelve por la partición que contiene la letra de Windows.
        var systemDisk = Wmi.Query("SELECT DiskNumber, DriveLetter FROM MSFT_Partition", StorageScope)
            .Select(partition =>
            {
                var drive = Wmi.Str(partition, "DriveLetter")?.Trim();
                var number = Wmi.Num(partition, "DiskNumber");
                partition.Dispose();
                return (drive, number);
            })
            .FirstOrDefault(item =>
                item.number is not null &&
                !string.IsNullOrEmpty(item.drive) &&
                char.ToUpperInvariant(item.drive[0]) == char.ToUpperInvariant(systemDrive[0]));

        var systemIndex = systemDisk.number is null
            ? (diskNumbers.Count > 0 ? diskNumbers[0] : (int?)null)
            : (int)systemDisk.number.Value;
        var systemListIndex = systemIndex is null ? -1 : diskNumbers.IndexOf(systemIndex.Value);
        if (systemListIndex >= 0)
        {
            var free = SafeFree(systemDrive);
            list[systemListIndex] = list[systemListIndex] with
            {
                IsSystemDisk = true,
                FreeBytes = free is null
                    ? DetectedValue<long>.Unavailable("No disponible")
                    : DetectedValue<long>.Detected(free.Value)
            };
        }

        return list;
    }

    private static long? SafeFree(string drive)
    {
        try { return new DriveInfo(drive).AvailableFreeSpace; }
        catch { return null; }
    }

    private static IReadOnlyList<MonitorInfo> DetectMonitors()
    {
        var list = new List<MonitorInfo>();
        var displays = Wmi.Query("SELECT Name, CurrentHorizontalResolution, CurrentVerticalResolution, CurrentRefreshRate FROM Win32_VideoController").ToList();

        for (var i = 0; i < displays.Count; i++)
        {
            var mo = displays[i];
            var name = Wmi.Str(mo, "Name")?.Trim() ?? $"Pantalla {i + 1}";
            var w = Wmi.Num(mo, "CurrentHorizontalResolution");
            var h = Wmi.Num(mo, "CurrentVerticalResolution");
            var hz = Wmi.Num(mo, "CurrentRefreshRate");
            mo.Dispose();

            var maxHz = i == 0 ? MaxRefreshRate() : null;

            if (w is null || h is null) continue;

            list.Add(new MonitorInfo(
                DetectedValue<string>.Detected(name),
                DetectedValue<int>.Detected((int)w),
                DetectedValue<int>.Detected((int)h),
                hz is > 0 ? DetectedValue<int>.Detected((int)hz.Value) : DetectedValue<int>.Unavailable("No reportado"),
                maxHz is null
                    ? DetectedValue<int>.Unavailable("Requiere consulta de modos de pantalla")
                    : DetectedValue<int>.Detected(maxHz.Value)));
        }

        return list;
    }

    private static int? MaxRefreshRate()
    {
        var devMode = new DevMode { dmSize = (short)Marshal.SizeOf<DevMode>() };
        var max = 0;
        var index = 0;

        while (EnumDisplaySettings(null, index, ref devMode))
        {
            index++;
            if (devMode.dmPelsWidth == 0 || devMode.dmPelsHeight == 0) continue;
            if (devMode.dmPelsWidth < 1280) continue;
            if (devMode.dmDisplayFrequency > max) max = devMode.dmDisplayFrequency;
        }

        return max > 0 ? max : null;
    }

    private static DetectedValue<string> DetectMotherboard()
    {
        var mo = Wmi.Query("SELECT Manufacturer, Product FROM Win32_BaseBoard").FirstOrDefault();
        if (mo is null) return DetectedValue<string>.Unavailable("WMI no disponible");
        var manufacturer = Wmi.Str(mo, "Manufacturer")?.Trim();
        var product = Wmi.Str(mo, "Product")?.Trim();
        mo.Dispose();

        if (string.IsNullOrWhiteSpace(product)) return DetectedValue<string>.Unavailable("No reportado");
        return DetectedValue<string>.Detected($"{manufacturer} {product}".Trim());
    }

    private static DetectedValue<string> DetectBios()
    {
        var mo = Wmi.Query("SELECT Manufacturer, SMBIOSBIOSVersion, ReleaseDate FROM Win32_BIOS").FirstOrDefault();
        if (mo is null) return DetectedValue<string>.Unavailable("WMI no disponible");
        var manufacturer = Wmi.Str(mo, "Manufacturer")?.Trim();
        var version = Wmi.Str(mo, "SMBIOSBIOSVersion")?.Trim();
        var date = Wmi.Str(mo, "ReleaseDate")?.Trim();
        mo.Dispose();

        if (string.IsNullOrWhiteSpace(version)) return DetectedValue<string>.Unavailable("No reportado");
        var text = $"{manufacturer} {version}".Trim();
        if (date is not null && date.Length >= 8 && DateTime.TryParseExact(date[..8], "yyyyMMdd", null,
                System.Globalization.DateTimeStyles.None, out var parsed))
        {
            text += $" ({parsed:yyyy-MM-dd})";
        }
        return DetectedValue<string>.Detected(text);
    }

    private static OperatingSystemInfo DetectOs()
    {
        var mo = Wmi.Query("SELECT Caption, Version, BuildNumber, OSArchitecture FROM Win32_OperatingSystem").FirstOrDefault();
        if (mo is null)
        {
            return new OperatingSystemInfo(
                DetectedValue<string>.Detected(RuntimeInformation.OSDescription),
                DetectedValue<string>.Unavailable("No disponible"),
                DetectedValue<int>.Detected(Environment.OSVersion.Version.Build),
                DetectedValue<string>.Detected(RuntimeInformation.OSArchitecture.ToString()));
        }

        var caption = Wmi.Str(mo, "Caption")?.Trim();
        var version = Wmi.Str(mo, "Version")?.Trim();
        var build = Wmi.Num(mo, "BuildNumber");
        var arch = Wmi.Str(mo, "OSArchitecture")?.Trim();
        mo.Dispose();

        return new OperatingSystemInfo(
            caption is null ? DetectedValue<string>.Unavailable("No disponible") : DetectedValue<string>.Detected(caption),
            version is null ? DetectedValue<string>.Unavailable("No disponible") : DetectedValue<string>.Detected(version),
            build is not null ? DetectedValue<int>.Detected((int)build.Value) : DetectedValue<int>.Detected(Environment.OSVersion.Version.Build),
            arch is null ? DetectedValue<string>.Unavailable("No disponible") : DetectedValue<string>.Detected(arch));
    }

    private static bool DetectBattery()
    {
        var mo = Wmi.Query("SELECT DeviceID FROM Win32_Battery").FirstOrDefault();
        var hasBattery = mo is not null;
        mo?.Dispose();
        return hasBattery;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DevMode
    {
        private const int CchDeviceName = 32;
        private const int CchFormName = 32;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchDeviceName)]
        public string dmDeviceName;
        public short dmSpecVersion;
        public short dmDriverVersion;
        public short dmSize;
        public short dmDriverExtra;
        public int dmFields;
        public int dmPositionX;
        public int dmPositionY;
        public int dmDisplayOrientation;
        public int dmDisplayFixedOutput;
        public short dmColor;
        public short dmDuplex;
        public short dmYResolution;
        public short dmTTOption;
        public short dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = CchFormName)]
        public string dmFormName;
        public short dmLogPixels;
        public int dmBitsPerPel;
        public int dmPelsWidth;
        public int dmPelsHeight;
        public int dmDisplayFlags;
        public int dmDisplayFrequency;
        public int dmICMMethod;
        public int dmICMIntent;
        public int dmMediaType;
        public int dmDitherType;
        public int dmReserved1;
        public int dmReserved2;
        public int dmPanningWidth;
        public int dmPanningHeight;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool EnumDisplaySettings(string? deviceName, int modeNum, ref DevMode devMode);
}