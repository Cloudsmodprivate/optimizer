using CloudModz.Core.Models;
using CloudModz.Infrastructure.Changes;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private const string GameDvrKey = @"System\GameConfigStore";
    private const string GameDvrSettings = @"SOFTWARE\Microsoft\Windows\CurrentVersion\GameDVR";
    private const string GameBarKey = @"SOFTWARE\Microsoft\GameBar";

    private static IEnumerable<TweakDefinition> GamingTweaks()
    {
        yield return TweakBuilder.Create("gaming.game-dvr-off", "Desactivar Game DVR", TweakCategory.GamingOptimization)
            .About("Apaga la grabación en segundo plano de Xbox Game DVR, que reserva recursos de GPU y disco mientras juegas.")
            .Why("Elimina la captura constante en segundo plano. La ganancia depende del juego y del equipo.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(GameDvrKey, "GameDVR_Enabled", 0)
            .DwordCurrentUser(GameDvrSettings, "AppCaptureEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("gaming.game-dvr-policy", "Bloquear Game DVR por directiva", TweakCategory.GamingOptimization)
            .About("Aplica la directiva de equipo que impide reactivar la grabación de Game DVR desde la app de Xbox.")
            .Why("Refuerza el ajuste anterior para que no se reactive solo tras una actualización.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\GameDVR", "AllowGameDVR", 0)
            .Build();

        yield return TweakBuilder.Create("gaming.historical-capture", "Desactivar captura histórica", TweakCategory.GamingOptimization)
            .About("Evita que Game DVR mantenga un búfer de vídeo con los últimos segundos de juego.")
            .Why("El búfer histórico consume memoria y ancho de banda de disco de forma continua.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(GameDvrSettings, "HistoricalCaptureEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("gaming.game-bar-off", "Desactivar Xbox Game Bar", TweakCategory.GamingOptimization)
            .About("Quita el panel de superposición de la barra de juegos y su arranque automático.")
            .Why("Menos procesos en segundo plano mientras juegas.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("xbox")
            .DwordCurrentUser(GameBarKey, "UseNexusForGameBarEnabled", 0)
            .DwordCurrentUser(GameBarKey, "ShowStartupPanel", 0)
            .Build();

        yield return TweakBuilder.Create("gaming.game-mode-on", "Activar Modo Juego", TweakCategory.GamingOptimization)
            .About("Activa el Modo Juego de Windows, que prioriza el juego en primer plano y reduce tareas de fondo.")
            .Why("Windows da más CPU al juego activo. El efecto varía mucho según el título.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(GameBarKey, "AutoGameModeEnabled", 1)
            .DwordCurrentUser(GameBarKey, "AllowAutoGameMode", 1)
            .Build();

        yield return TweakBuilder.Create("gaming.fullscreen-optimizations", "Desactivar optimizaciones de pantalla completa", TweakCategory.GamingOptimization)
            .About("Fuerza el modo exclusivo real en juegos que lo soportan, en lugar de la composición de Windows.")
            .Why("Reduce la latencia añadida por el compositor en juegos con presentación exclusiva.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming)
            .Tagged("latencia")
            .DwordCurrentUser(GameDvrKey, "GameDVR_FSEBehaviorMode", 2)
            .DwordCurrentUser(GameDvrKey, "GameDVR_HonorUserFSEBehaviorMode", 1)
            .DwordCurrentUser(GameDvrKey, "GameDVR_DXGIHonorFSEWindowsCompatible", 1)
            .DwordCurrentUser(GameDvrKey, "GameDVR_EFSEFeatureFlags", 0)
            .Build();

        yield return TweakBuilder.Create("gaming.hags", "Planificación de GPU acelerada por hardware", TweakCategory.DirectXOptimization)
            .About("Activa HAGS (Hardware-Accelerated GPU Scheduling) cuando el controlador lo soporta.")
            .Why("Puede reducir la latencia de presentación en GPU compatibles. En algunas configuraciones no cambia nada.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .RestartRequired()
            .Requires(CompatibilityRequirement.MinBuild(19041))
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)
            .Build();

        yield return TweakBuilder.Create("gaming.power-throttling-off", "Desactivar limitación de energía de procesos", TweakCategory.PowerManagement)
            .About("Impide que Windows reduzca la frecuencia de procesos en segundo plano por ahorro de energía.")
            .Why("Mantiene el rendimiento sostenido en cargas largas. Consume más batería.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.DesktopOnly)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Power\PowerThrottling", "PowerThrottlingOff", 1)
            .Build();

        yield return TweakBuilder.Create("gaming.xbox-services", "Desactivar servicios de Xbox", TweakCategory.WindowsServices)
            .About("Deshabilita XblAuthManager, XblGameSave y XboxNetApiSvc. Rompe el inicio de sesión de Xbox y Xbox Game Pass.")
            .Why("Libera memoria en equipos que no usan Game Pass ni funciones online de Xbox.")
            .WithRisk(RiskLevel.High)
            .InProfiles(TweakProfile.Performance)
            .Tagged("xbox", "requiere confirmación")
            .DisableService("XblAuthManager")
            .DisableService("XblGameSave")
            .DisableService("XboxNetApiSvc")
            .Build();

        yield return TweakBuilder.Create("gaming.xbox-accessories", "Desactivar servicio de accesorios Xbox", TweakCategory.WindowsServices)
            .About("Detiene el servicio de accesorios de Xbox (mandos y auriculares de consola).")
            .Why("Solo tiene sentido si no usas mandos de Xbox en el PC.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .ManualService("XboxGipSvc")
            .Build();
    }
}