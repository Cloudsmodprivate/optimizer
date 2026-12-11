using CloudModz.Core.Models;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    /// <summary>
    /// Últimos ajustes de biblioteca: servicios de ubicación y navegadores que arrancan solos.
    /// </summary>
    private static IEnumerable<TweakDefinition> FinalExpansion()
    {
        yield return TweakBuilder.Create("svc.geolocation", "Servicio de ubicación en manual", TweakCategory.Privacy)
            .Why("El equipo deja de calcular posición salvo que una aplicación lo pida expresamente.")
            .About("lfsvc da soporte a la ubicación. En manual solo arranca cuando una aplicación solicita posición.")
            .WithRisk(RiskLevel.Low)
            .ManualService("lfsvc")
            .Build();

        yield return TweakBuilder.Create("sys.edge-startup-boost", "Arranque acelerado de Edge desactivado", TweakCategory.StartupOptimization)
            .Why("Edge deja de precargarse al iniciar Windows.")
            .About("StartupBoostEnabled en 0 desactiva el proceso que Edge mantiene listo en segundo plano desde el arranque.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Edge", "StartupBoostEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("sys.edge-background-mode", "Modo en segundo plano de Edge desactivado", TweakCategory.BackgroundProcesses)
            .Why("Edge no sigue ejecutándose cuando cierras la última ventana.")
            .About("BackgroundModeEnabled en 0 impide que Edge permanezca en segundo plano tras cerrar sus ventanas.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Edge", "BackgroundModeEnabled", 0)
            .Build();
    }
}
