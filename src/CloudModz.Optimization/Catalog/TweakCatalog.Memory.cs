using CloudModz.Core.Models;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> MemoryTweaks()
    {
        yield return TweakBuilder.Create("mem.large-system-cache", "Cache de sistema ampliada", TweakCategory.RamOptimization)
            .About("Activa LargeSystemCache: el sistema usa más RAM como caché de archivos.")
            .Why("Acelera la carga repetida de archivos grandes. Solo tiene sentido con 16 GB o más de RAM.")
            .WithRisk(RiskLevel.High)
            .InProfiles(TweakProfile.Performance)
            .Requires(CompatibilityRequirement.DesktopOnly)
            .Tagged("requiere confirmación")
            .RestartRequired()
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "LargeSystemCache", 1)
            .Build();

        yield return TweakBuilder.Create("mem.paging-executive", "Mantener el kernel en RAM", TweakCategory.RamOptimization)
            .About("Activa DisablePagingExecutive: el código del kernel y los controladores no se paginan a disco.")
            .Why("Menos tirones cuando hay actividad de disco. Consume más RAM no paginable.")
            .WithRisk(RiskLevel.High)
            .InProfiles(TweakProfile.Performance)
            .Requires(CompatibilityRequirement.DesktopOnly)
            .Tagged("requiere confirmación")
            .RestartRequired()
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "DisablePagingExecutive", 1)
            .Build();

        yield return TweakBuilder.Create("mem.clear-pagefile-off", "No borrar el archivo de paginación al apagar", TweakCategory.RamOptimization)
            .About("Pone ClearPageFileAtShutdown en 0 para que el apagado no sobrescriba la memoria virtual.")
            .Why("Reduce el tiempo de apagado en equipos con archivo de paginación grande.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management", "ClearPageFileAtShutdown", 0)
            .Build();
    }
}
