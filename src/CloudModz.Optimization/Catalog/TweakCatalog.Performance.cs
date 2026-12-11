using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> PerformanceTweaks()
    {
        yield return TweakBuilder.Create("perf.menu-show-delay", "Quitar retardo de menús", TweakCategory.WindowsPerformance)
            .About("El menú contextual y los submenús aparecen sin la espera de 400 ms por defecto.")
            .Why("Respuesta percibida inmediata en el Explorador y en el escritorio.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Desktop", "MenuShowDelay", "0")
            .Build();

        yield return TweakBuilder.Create("perf.startup-delay", "Eliminar retardo de inicio de aplicaciones", TweakCategory.WindowsPerformance)
            .About("Quita el retraso artificial que Windows aplica a los programas del arranque automático.")
            .Why("Las aplicaciones de inicio aparecen antes, sin esperas en cadena.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Serialize", "StartupDelayInMSec", 0)
            .Build();

        yield return TweakBuilder.Create("perf.hung-app-timeout", "Reducir tiempo de espera de aplicaciones colgadas", TweakCategory.WindowsPerformance)
            .About("Baja HungAppTimeout a 1 s y WaitToKillAppTimeout a 2 s.")
            .Why("Windows deja de parecer congelado cuando un programa no responde.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringCurrentUser(@"Control Panel\Desktop", "HungAppTimeout", "1000")
            .StringCurrentUser(@"Control Panel\Desktop", "WaitToKillAppTimeout", "2000")
            .Build();

        yield return TweakBuilder.Create("perf.wait-kill-service", "Reducir espera al detener servicios", TweakCategory.WindowsPerformance)
            .About("Baja WaitToKillServiceTimeout de 5000 ms a 2000 ms.")
            .Why("El apagado del equipo termina antes.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .StringMachine(@"SYSTEM\CurrentControlSet\Control", "WaitToKillServiceTimeout", "2000")
            .Build();

        yield return TweakBuilder.Create("perf.win32-priority-separation", "Priorizar el programa en primer plano", TweakCategory.WindowsPerformance)
            .About("Ajusta Win32PrioritySeparation a 26: quanta largos y prioridad al primer plano (valor de estación de trabajo).")
            .Why("El juego o la aplicación activa recibe más tiempo de CPU que los procesos de fondo.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .RestartRequired()
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\PriorityControl", "Win32PrioritySeparation", 26)
            .Build();

        yield return TweakBuilder.Create("perf.sysmain-off", "Desactivar SysMain (Superfetch)", TweakCategory.WindowsServices)
            .About("Detiene el servicio SysMain, que precarga aplicaciones en memoria.")
            .Why("En SSD el precargado aporta poco y consume I/O de fondo. En disco mecánico puede empeorar los tiempos.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .Requires(CompatibilityRequirement.SsdOnly)
            .DisableService("SysMain")
            .Build();

        yield return TweakBuilder.Create("perf.search-index-off", "Desactivar la indexación de búsqueda", TweakCategory.WindowsServices)
            .About("Detiene Windows Search (WSearch). La búsqueda del menú Inicio deja de encontrar archivos por contenido.")
            .Why("Elimina la indexación constante de disco. El uso de CPU baja de forma medible.")
            .WithRisk(RiskLevel.High)
            .InProfiles(TweakProfile.Performance)
            .Tagged("requiere confirmación")
            .DisableService("WSearch")
            .Build();

        yield return TweakBuilder.Create("perf.error-reporting-off", "Desactivar informes de errores de Windows", TweakCategory.WindowsServices)
            .About("Pone WerSvc en manual: los cierres inesperados ya no generan ni envían informes.")
            .Why("Evita la recolección de volcados y el envío en segundo plano.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .ManualService("WerSvc")
            .Build();

        yield return TweakBuilder.Create("perf.diagtrack-off", "Desactivar telemetría (DiagTrack)", TweakCategory.Privacy)
            .About("Detiene Connected User Experiences and Telemetry, el servicio que recopila datos de uso.")
            .Why("Reduce CPU, disco y red en segundo plano.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DisableService("DiagTrack")
            .Build();

        yield return TweakBuilder.Create("perf.remote-registry-off", "Desactivar Registro remoto", TweakCategory.WindowsServices)
            .About("Deshabilita RemoteRegistry, que permite modificar el registro desde la red.")
            .Why("Superficie de ataque cerrada; ningún uso doméstico lo necesita.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("seguridad")
            .DisableService("RemoteRegistry")
            .Build();

        yield return TweakBuilder.Create("perf.maps-broker-off", "Desactivar descargas de mapas sin conexión", TweakCategory.WindowsServices)
            .About("Deshabilita MapsBroker, el servicio que descarga mapas para la app Mapas.")
            .Why("Sin descargas de fondo. La app Mapas deja de funcionar sin conexión.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DisableService("MapsBroker")
            .Build();

        yield return TweakBuilder.Create("perf.retail-demo-off", "Desactivar modo demostración", TweakCategory.WindowsServices)
            .About("Deshabilita RetailDemo, el servicio de modo tienda para equipos en exposición.")
            .Why("Nunca se usa en un equipo doméstico y ocupa memoria.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DisableService("RetailDemo")
            .Build();

        yield return TweakBuilder.Create("perf.fax-off", "Desactivar servicio de fax", TweakCategory.WindowsServices)
            .About("Deshabilita el servicio Fax de Windows.")
            .Why("Servicio heredado sin uso en equipos domésticos.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DisableService("Fax")
            .Build();

        yield return TweakBuilder.Create("perf.insider-off", "Desactivar servicio de Windows Insider", TweakCategory.WindowsServices)
            .About("Deshabilita wisvc, el servicio que gestiona la participación en el programa Insider.")
            .Why("Evita comprobaciones de canal en segundo plano.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DisableService("wisvc")
            .Build();

        yield return TweakBuilder.Create("perf.compatibility-assistant-off", "Desactivar asistente de compatibilidad", TweakCategory.WindowsServices)
            .About("Pone PcaSvc en manual: deja de vigilar aplicaciones para aplicar correcciones de compatibilidad automáticas.")
            .Why("Menos monitorización de procesos en segundo plano.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .ManualService("PcaSvc")
            .Build();

        yield return TweakBuilder.Create("perf.alljoyn-off", "Desactivar enrutador AllJoyn", TweakCategory.WindowsServices)
            .About("Deshabilita AJRouter, usado para compartir impresoras y dispositivos IoT en red.")
            .Why("Servicio de descubrimiento de red que no se usa en la mayoría de equipos.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .DisableService("AJRouter")
            .Build();

        yield return TweakBuilder.Create("perf.background-apps-off", "Bloquear aplicaciones en segundo plano", TweakCategory.Privacy)
            .About("Impide que las aplicaciones de la Tienda se ejecuten en segundo plano para todos los usuarios.")
            .Why("Corta procesos de fondo que consumen CPU, RAM y red sin que los veas.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"Software\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)
            .Build();

        yield return TweakBuilder.Create("perf.prefetch-off-ssd", "Desactivar precarga en SSD", TweakCategory.DiskOptimization)
            .About("Pone EnablePrefetcher y EnableSuperfetch en 0. Solo tiene sentido con el sistema en SSD.")
            .Why("Con SSD la precarga aporta poco y genera lecturas extra al arrancar.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .Requires(CompatibilityRequirement.SsdOnly)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher", 0)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnableSuperfetch", 0)
            .Build();

        yield return TweakBuilder.Create("perf.crash-dump-off", "Desactivar volcados de memoria", TweakCategory.DiskOptimization)
            .About("Pone CrashDumpEnabled en 0: Windows no escribe volcados al fallar.")
            .Why("Libera espacio y evita escrituras grandes en el peor momento. Se pierde el análisis posterior de fallos.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\CrashControl", "CrashDumpEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("perf.boot-menu-timeout", "Reducir espera del menú de arranque", TweakCategory.InputLatency)
            .About("Baja a 3 segundos el tiempo de espera del menú de arranque con bcdedit.")
            .Why("Recorta segundos en cada reinicio sin quitar la posibilidad de elegir sistema.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .BootConfiguration("timeout", "3")
            .Build();
    }
}
