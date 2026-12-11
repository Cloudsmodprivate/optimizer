using CloudModz.Core.Models;

namespace CloudModz.Optimization.Compatibility;

/// <summary>
/// Decide si un tweak puede aplicarse en este equipo concreto. Nunca se aplica
/// un ajuste de NVIDIA en AMD ni un ajuste de SSD en un disco mecánico.
/// </summary>
public sealed class CompatibilityEvaluator
{
    public IReadOnlyList<RequirementVerdict> Evaluate(TweakDefinition tweak, HardwareSnapshot hardware)
    {
        var verdicts = new List<RequirementVerdict>(tweak.Compatibility.Count);

        foreach (var requirement in tweak.Compatibility)
        {
            verdicts.Add(EvaluateOne(requirement, hardware));
        }

        return verdicts;
    }

    private static RequirementVerdict EvaluateOne(CompatibilityRequirement requirement, HardwareSnapshot hardware)
    {
        switch (requirement.Kind)
        {
            case RequirementKind.Always:
                return new RequirementVerdict("Sin condiciones", true, "Compatible con cualquier equipo.");

            case RequirementKind.MinWindowsBuild:
            {
                if (!hardware.Os.BuildNumber.HasValue)
                {
                    return new RequirementVerdict("Build de Windows", false,
                        "No se pudo leer la compilación de Windows.");
                }
                var required = int.Parse(requirement.Value);
                var actual = hardware.Os.BuildNumber.Value;
                return new RequirementVerdict($"Windows build >= {required}", actual >= required,
                    actual >= required ? $"Build {actual}." : $"Tu build es {actual}; requiere {required} o superior.");
            }

            case RequirementKind.MaxWindowsBuild:
            {
                if (!hardware.Os.BuildNumber.HasValue)
                {
                    return new RequirementVerdict("Build de Windows", true, "Sin dato; se permite.");
                }
                var max = int.Parse(requirement.Value);
                var actual = hardware.Os.BuildNumber.Value;
                return new RequirementVerdict($"Windows build <= {max}", actual <= max,
                    actual <= max ? $"Build {actual}." : $"Tu build es {actual}; compatible solo hasta {max}.");
            }

            case RequirementKind.GpuVendor:
            {
                if (hardware.Gpus.Count == 0)
                {
                    return new RequirementVerdict("GPU", false, "No se detectó ninguna GPU.");
                }
                var vendor = Enum.Parse<GpuVendor>(requirement.Value);
                var match = hardware.Gpus.Any(g => g.Vendor == vendor);
                return new RequirementVerdict($"GPU {vendor}", match,
                    match ? $"Detectada {hardware.Gpus.First(g => g.Vendor == vendor).Name}."
                          : $"Se requiere GPU {vendor}; la detectada es {hardware.Gpus[0].Name}.");
            }

            case RequirementKind.SystemDiskIsSsd:
                return new RequirementVerdict("Disco del sistema SSD", hardware.SystemDiskIsSsd,
                    hardware.SystemDiskIsSsd ? "El sistema está en SSD." : "El disco del sistema no es SSD.");

            case RequirementKind.RequiresDesktop:
                return new RequirementVerdict("Equipo de sobremesa", !hardware.HasBattery,
                    hardware.HasBattery ? "Equipo con batería: el ajuste se omite por seguridad." : "Equipo de sobremesa.");

            case RequirementKind.RequiresElevation:
                return new RequirementVerdict("Permisos de administrador", hardware.IsElevated,
                    hardware.IsElevated ? "Sesión elevada." : "Se requiere reiniciar la aplicación como administrador.");

            case RequirementKind.RequiresBattery:
                return new RequirementVerdict("Equipo portátil con batería", hardware.HasBattery,
                    hardware.HasBattery ? "Batería detectada." : "Equipo de sobremesa: el ajuste no aplica.");

            case RequirementKind.MinMemoryGb:
            {
                var requiredGb = int.Parse(requirement.Value);
                if (!hardware.TotalMemoryBytes.HasValue)
                {
                    return new RequirementVerdict($"RAM >= {requiredGb} GB", false,
                        "No se pudo leer la memoria instalada; se omite por seguridad.");
                }
                var actualGb = hardware.TotalMemoryBytes.Value / 1024d / 1024d / 1024d;
                return new RequirementVerdict($"RAM >= {requiredGb} GB", actualGb >= requiredGb,
                    $"Memoria instalada: {actualGb:0.#} GB.");
            }

            default:
                return new RequirementVerdict(requirement.Kind.ToString(), true, "Sin datos de compatibilidad.");
        }
    }
}
