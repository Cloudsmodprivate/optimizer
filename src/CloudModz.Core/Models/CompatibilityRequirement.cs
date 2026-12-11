namespace CloudModz.Core.Models;

public enum RequirementKind
{
    /// <summary>Sin condición. El tweak aplica siempre.</summary>
    Always,
    /// <summary>Build de Windows mínimo (Win11 21H2 = 22000).</summary>
    MinWindowsBuild,
    /// <summary>Build de Windows máximo.</summary>
    MaxWindowsBuild,
    /// <summary>Fabricante de GPU objetivo.</summary>
    GpuVendor,
    /// <summary>Exige que el disco del sistema sea SSD.</summary>
    SystemDiskIsSsd,
    /// <summary>Excluye equipos con batería (portátiles).</summary>
    RequiresDesktop,
    /// <summary>Exige administrador (prácticamente todos los tweaks de máquina).</summary>
    RequiresElevation,
    /// <summary>Exige batería (equipos portátiles).</summary>
    RequiresBattery,
    /// <summary>Memoria instalada mínima en GB (equipos con poca RAM se saltan el ajuste).</summary>
    MinMemoryGb
}

public sealed record CompatibilityRequirement(RequirementKind Kind, string Value = "")
{
    public static readonly CompatibilityRequirement Always = new(RequirementKind.Always);
    public static CompatibilityRequirement MinBuild(int build) => new(RequirementKind.MinWindowsBuild, build.ToString());
    public static CompatibilityRequirement MaxBuild(int build) => new(RequirementKind.MaxWindowsBuild, build.ToString());
    public static CompatibilityRequirement Gpu(GpuVendor vendor) => new(RequirementKind.GpuVendor, vendor.ToString());
    public static readonly CompatibilityRequirement SsdOnly = new(RequirementKind.SystemDiskIsSsd);
    public static readonly CompatibilityRequirement DesktopOnly = new(RequirementKind.RequiresDesktop);
    public static readonly CompatibilityRequirement Elevated = new(RequirementKind.RequiresElevation);
    public static readonly CompatibilityRequirement LaptopOnly = new(RequirementKind.RequiresBattery);
    public static CompatibilityRequirement MinRam(int gigabytes) => new(RequirementKind.MinMemoryGb, gigabytes.ToString());
}

public sealed record RequirementVerdict(string Requirement, bool Satisfied, string Detail);
