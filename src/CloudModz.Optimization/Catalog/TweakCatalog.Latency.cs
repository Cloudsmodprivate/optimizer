using CloudModz.Core.Models;
using CloudModz.Infrastructure.Power;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> LatencyTweaks()
    {
        yield return TweakBuilder.Create("latency.core-parking", "Desactivar aparcado de núcleos", TweakCategory.InputLatency)
            .About("Pone CPMINCORES al 100 %: todos los núcleos permanecen activos y disponibles.")
            .Why("Evita microtirones cuando Windows despierta un núcleo aparcado en mitad del juego.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("latencia")
            .Power(PowerIds.SubProcessor, PowerIds.CoreParkingMinCores, 100, 100, "Núcleos mínimos")
            .Build();

        yield return TweakBuilder.Create("latency.proc-throttle-min", "Estado mínimo del procesador al 100 %", TweakCategory.InputLatency)
            .About("Pone PROCTHROTTLEMIN en 100: la CPU no baja de su frecuencia máxima.")
            .Why("Elimina el retardo de subida de frecuencia. Sube el consumo y la temperatura.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .Tagged("latencia")
            .Requires(CompatibilityRequirement.DesktopOnly)
            .Power(PowerIds.SubProcessor, PowerIds.ProcThrottleMin, 100, 5, "Estado mínimo del procesador")
            .Build();

        yield return TweakBuilder.Create("latency.proc-throttle-max", "Estado máximo del procesador al 100 %", TweakCategory.InputLatency)
            .About("Pone PROCTHROTTLEMAX en 100 para que ningún límite de energía recorte la frecuencia.")
            .Why("La CPU puede alcanzar su frecuencia turbo sostenida.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .Power(PowerIds.SubProcessor, PowerIds.ProcThrottleMax, 100, 100, "Estado máximo del procesador")
            .Build();

        yield return TweakBuilder.Create("latency.dynamic-tick", "Desactivar tic dinámico del kernel", TweakCategory.InputLatency)
            .About("Aplica disabledynamictick yes con bcdedit para que el temporizador del kernel no se agrupe.")
            .Why("Puede reducir el jitter de temporización en juegos sensibles.")
            .WithRisk(RiskLevel.Extreme)
            .InProfiles(TweakProfile.Performance)
            .RestartRequired()
            .Tagged("avanzado", "requiere confirmación")
            .BootConfiguration("disabledynamictick", "yes")
            .Build();
    }
}
