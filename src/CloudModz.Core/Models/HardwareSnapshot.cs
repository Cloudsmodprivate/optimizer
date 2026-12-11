namespace CloudModz.Core.Models;

public sealed record CpuInfo(
    DetectedValue<string> Name,
    DetectedValue<int> Cores,
    DetectedValue<int> Threads,
    DetectedValue<int> MaxClockMhz);

public sealed record GpuInfo(
    string Name,
    GpuVendor Vendor,
    DetectedValue<string> DriverVersion,
    DetectedValue<long> MemoryBytes);

public sealed record MemoryModule(
    DetectedValue<long> CapacityBytes,
    DetectedValue<int> SpeedMhz,
    DetectedValue<string> Manufacturer,
    DetectedValue<string> PartNumber);

public sealed record DiskInfo(
    string Model,
    StorageMedia Media,
    DetectedValue<long> SizeBytes,
    DetectedValue<long> FreeBytes,
    bool IsSystemDisk);

public sealed record MonitorInfo(
    DetectedValue<string> Name,
    DetectedValue<int> Width,
    DetectedValue<int> Height,
    DetectedValue<int> CurrentRefreshHz,
    DetectedValue<int> MaxRefreshHz);

public sealed record OperatingSystemInfo(
    DetectedValue<string> Caption,
    DetectedValue<string> Version,
    DetectedValue<int> BuildNumber,
    DetectedValue<string> Architecture);

public sealed record HardwareSnapshot
{
    public required CpuInfo Cpu { get; init; }
    public required IReadOnlyList<GpuInfo> Gpus { get; init; }
    public required DetectedValue<long> TotalMemoryBytes { get; init; }
    public DetectedValue<int> MemorySpeedMhz { get; init; } = DetectedValue<int>.Unavailable("No reportado");
    public required IReadOnlyList<MemoryModule> Modules { get; init; }
    public DetectedValue<string> Motherboard { get; init; } = DetectedValue<string>.Unavailable("No disponible");
    public DetectedValue<string> Bios { get; init; } = DetectedValue<string>.Unavailable("No disponible");
    public required IReadOnlyList<DiskInfo> Disks { get; init; }
    public required IReadOnlyList<MonitorInfo> Monitors { get; init; }
    public required OperatingSystemInfo Os { get; init; }
    public required bool HasBattery { get; init; }
    public required bool IsElevated { get; init; }
    public required DateTimeOffset CapturedAt { get; init; }

    public GpuVendor PrimaryGpuVendor => Gpus.Count > 0 ? Gpus[0].Vendor : GpuVendor.Unknown;
    public bool SystemDiskIsSsd => Disks.Any(d => d.IsSystemDisk && d.Media == StorageMedia.Ssd);
    public string PrimaryGpuName => Gpus.Count > 0 ? Gpus[0].Name : "No detectada";
}
