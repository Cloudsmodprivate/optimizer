using CloudModz.Core.Models;
using CloudModz.Infrastructure.Changes;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> DisplayTweaks()
    {
        yield return TweakBuilder.Create("display.max-refresh", "Frecuencia de refresco máxima", TweakCategory.MultimediaOptimization)
            .About("Consulta los modos que reporta Windows para tu resolución actual y selecciona la frecuencia más alta disponible.")
            .Why("Un monitor a 60 Hz cuando soporta 144 Hz pierde fluidez de forma muy visible. Es una de las mejoras más tangibles.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("monitor")
            .Custom(new DisplayModeChange())
            .Build();
    }
}
