using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> InterfaceTweaks()
    {
        yield return TweakBuilder.Create("ui.min-animate", "Desactivar animación de minimizar", TweakCategory.SystemConfiguration)
            .About("Pone MinAnimate en 0: las ventanas se minimizan y restauran sin animación.")
            .Why("Respuesta visual instantánea, especialmente en equipos modestos.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0")
            .Build();

        yield return TweakBuilder.Create("ui.visual-effects", "Efectos visuales: mejor rendimiento", TweakCategory.SystemConfiguration)
            .About("Selecciona el perfil de rendimiento en Efectos visuales del sistema.")
            .Why("Quita sombras, animaciones y transparencias que consumen GPU en el escritorio.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2)
            .Build();

        yield return TweakBuilder.Create("ui.transparency", "Desactivar transparencias", TweakCategory.SystemConfiguration)
            .About("Apaga el efecto acrílico de la barra de tareas y los menús.")
            .Why("Reduce el trabajo de composición del escritorio.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0)
            .Build();

        yield return TweakBuilder.Create("ui.taskbar-animations", "Desactivar animaciones de la barra de tareas", TweakCategory.SystemConfiguration)
            .About("Pone TaskbarAnimations en 0.")
            .Why("La barra de tareas responde sin transiciones.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0)
            .Build();

        yield return TweakBuilder.Create("ui.aero-peek", "Desactivar vista previa del escritorio", TweakCategory.SystemConfiguration)
            .About("Desactiva Aero Peek en la esquina inferior derecha.")
            .Why("Evita renderizar el escritorio completo al pasar el ratón.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisablePreviewDesktop", 1)
            .Build();

        yield return TweakBuilder.Create("ui.file-extensions", "Mostrar extensiones de archivo", TweakCategory.SystemConfiguration)
            .About("Muestra la extensión real de cada archivo en el Explorador.")
            .Why("Es la mejor defensa contra ejecutables disfrazados de documento.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("seguridad")
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "HideFileExt", 0)
            .Build();

        yield return TweakBuilder.Create("ui.hidden-files", "Mostrar archivos ocultos", TweakCategory.SystemConfiguration)
            .About("Activa la visualización de elementos ocultos en el Explorador.")
            .Why("Permite ver carpetas como ProgramData y detectar archivos ocultos sospechosos.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Hidden", 1)
            .Build();

        yield return TweakBuilder.Create("ui.classic-context-menu", "Menú contextual clásico de Windows 10", TweakCategory.SystemConfiguration)
            .About("Registra una CLSID vacía sobre InprocServer32 para recuperar el menú contextual completo de Windows 10.")
            .Why("Elimina el paso extra de 'Mostrar más opciones' en Windows 11.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .RestartRequired()
            .StringCurrentUser(@"Software\Classes\CLSID\{86ca1aa0-34aa-4e8b-a509-50c905bae2a2}\InprocServer32", string.Empty, string.Empty)
            .Build();

        yield return TweakBuilder.Create("ui.snap-assist", "Desactivar sugerencias de acoplado", TweakCategory.SystemConfiguration)
            .About("Apaga Snap Assist y su panel flotante al organizar ventanas.")
            .Why("Organizar ventanas deja de abrir sugerencias encima del juego.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SnapAssist", 0)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "SnapAssistFlyout", 0)
            .Build();

        yield return TweakBuilder.Create("ui.shake-to-minimize", "Desactivar minimizar al agitar ventana", TweakCategory.SystemConfiguration)
            .About("Impide que arrastrar una ventana de lado a lado minimice el resto.")
            .Why("Evita minimizar el juego por un movimiento brusco del ratón.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "DisallowShaking", 1)
            .Build();

        yield return TweakBuilder.Create("ui.taskbar-chat", "Quitar icono de Chat de la barra de tareas", TweakCategory.SystemConfiguration)
            .About("Oculta el botón de Microsoft Teams/Chat en la barra de tareas de Windows 11.")
            .Why("Menos procesos de fondo y más espacio en la barra.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarMn", 0)
            .Build();

        yield return TweakBuilder.Create("ui.taskbar-widgets", "Quitar icono de Widgets", TweakCategory.SystemConfiguration)
            .About("Oculta el botón de Widgets de la barra de tareas de Windows 11.")
            .Why("Widgets descarga contenido y consume red en segundo plano.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarDa", 0)
            .Build();

        yield return TweakBuilder.Create("ui.start-recommendations", "Quitar recomendaciones del menú Inicio", TweakCategory.SystemConfiguration)
            .About("Desactiva la sección de recomendaciones del menú Inicio de Windows 11.")
            .Why("Inicio se abre con menos contenido dinámico.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.MinBuild(22621))
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_IrisRecommendations", 0)
            .Build();

        yield return TweakBuilder.Create("ui.search-box", "Barra de búsqueda compacta", TweakCategory.SystemConfiguration)
            .About("Cambia la caja de búsqueda de la barra de tareas al modo icono.")
            .Why("Libera espacio en la barra y evita cargar la vista de búsqueda completa.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "SearchboxTaskbarMode", 1)
            .Build();
    }
}
