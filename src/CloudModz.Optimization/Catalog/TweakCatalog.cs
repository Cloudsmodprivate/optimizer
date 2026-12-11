using CloudModz.Core.Models;

namespace CloudModz.Optimization.Catalog;

/// <summary>
/// Biblioteca de optimizaciones reales. Cada entrada es una modificación independiente,
/// reversible y con su propio registro. No se cuentan variantes de un mismo ajuste.
/// </summary>
public static partial class TweakCatalog
{
    public static IReadOnlyList<TweakDefinition> Build()
    {
        var all = new List<TweakDefinition>();

        all.AddRange(GamingTweaks());
        all.AddRange(PerformanceTweaks());
        all.AddRange(MemoryTweaks());
        all.AddRange(NetworkTweaks());
        all.AddRange(PrivacyTweaks());
        all.AddRange(InterfaceTweaks());
        all.AddRange(InputTweaks());
        all.AddRange(LatencyTweaks());
        all.AddRange(PowerTweaks());
        all.AddRange(StorageTweaks());
        all.AddRange(DisplayTweaks());
        all.AddRange(ServiceExpansion());
        all.AddRange(PowerExpansion());
        all.AddRange(PrivacyExpansion());
        all.AddRange(DebloatExpansion());
        all.AddRange(SecurityExpansion());
        all.AddRange(SystemConfigurationExpansion());
        all.AddRange(NetworkExpansion());
        all.AddRange(InternetExpansion());
        all.AddRange(CpuExpansion());
        all.AddRange(GpuExpansion());
        all.AddRange(CompetitiveExpansion());
        all.AddRange(StorageExpansion());
        all.AddRange(InputExpansion());
        all.AddRange(MultimediaExpansion());
        all.AddRange(ResponsivenessExpansion());
        all.AddRange(StartupExpansion());
        all.AddRange(MaintenanceExpansion());
        all.AddRange(FinalExpansion());
        all.AddRange(UniversalCoreExpansion());
        all.AddRange(UniversalTuningExpansion());
        all.AddRange(UniversalPolicyExpansion());
        all.AddRange(UniversalCapabilityExpansion());

        var duplicates = all.GroupBy(t => t.Id).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicates.Count > 0)
        {
            throw new InvalidOperationException($"Identificadores de tweak duplicados: {string.Join(", ", duplicates)}");
        }

        return all
            .OrderBy(t => t.Category)
            .ThenBy(t => t.Risk)
            .ThenBy(t => t.Name)
            .ToList();
    }
}
