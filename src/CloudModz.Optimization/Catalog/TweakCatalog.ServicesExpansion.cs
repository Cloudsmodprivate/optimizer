using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    /// <summary>
    /// Servicios que se pasan a manual o se desactivan. Ninguno es una protección del sistema:
    /// Defender, firewall, actualizaciones y red base quedan intactos.
    /// </summary>
    private static IEnumerable<TweakDefinition> ServiceExpansion()
    {
        yield return TweakBuilder.Create("svc.delivery-optimization", "Optimización de entrega en manual", TweakCategory.WindowsServices)
            .Why("Evita que el equipo suba y descargue actualizaciones de otros equipos en segundo plano.")
            .About("DoSvc se usa para compartir actualizaciones entre equipos. En manual solo funciona cuando Windows lo pide expresamente.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming)
            .ManualService("DoSvc")
            .Build();

        yield return TweakBuilder.Create("svc.media-sharing", "Uso compartido multimedia en manual", TweakCategory.WindowsServices)
            .Why("Libera memoria y elimina un proceso que abre puertos del reproductor sin usarse.")
            .About("WMPNetworkSvc transmite bibliotecas multimedia a otros equipos de la red local.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .ManualService("WMPNetworkSvc")
            .Build();

        yield return TweakBuilder.Create("svc.remote-access", "Acceso remoto desactivado", TweakCategory.WindowsServices)
            .Why("Cierra un servicio de red que ningún equipo doméstico necesita.")
            .About("RemoteAccess habilita el enrutamiento y acceso remoto de Windows. Desactivado no afecta a la conexión a internet.")
            .WithRisk(RiskLevel.Low)
            .ManualService("RemoteAccess")
            .Build();

        yield return TweakBuilder.Create("svc.distributed-link-tracking", "Seguimiento de vínculos en manual", TweakCategory.WindowsServices)
            .Why("Reduce actividad de disco en segundo plano.")
            .About("TrkWks mantiene la pista de accesos directos y archivos movidos entre volúmenes. En manual solo arranca si algo lo solicita.")
            .WithRisk(RiskLevel.Moderate)
            .ManualService("TrkWks")
            .Build();

        yield return TweakBuilder.Create("svc.smart-card", "Tarjetas inteligentes desactivadas", TweakCategory.WindowsServices)
            .Why("Elimina un servicio inactivo en equipos sin lector de tarjetas.")
            .About("SCardSvr solo es necesario con lectores de tarjeta o tarjetas criptográficas.")
            .WithRisk(RiskLevel.Safe)
            .ManualService("SCardSvr")
            .Build();

        yield return TweakBuilder.Create("svc.tablet-input", "Entrada táctil en manual", TweakCategory.WindowsServices)
            .Why("Ahorra memoria en equipos de sobremesa sin pantalla táctil.")
            .About("TabletInputService gestiona teclado táctil y escritura a mano. En manual arranca cuando se usa.")
            .WithRisk(RiskLevel.Moderate)
            .ManualService("TabletInputService")
            .Build();

        yield return TweakBuilder.Create("svc.network-connectivity-assistant", "Asistente de conectividad en manual", TweakCategory.WindowsServices)
            .Why("Evita comprobaciones periódicas de conectividad en segundo plano.")
            .About("NcaSvc comprueba si hay internet para algunas aplicaciones. En manual se inicia bajo demanda.")
            .WithRisk(RiskLevel.Moderate)
            .ManualService("NcaSvc")
            .Build();

        yield return TweakBuilder.Create("svc.diagnostic-policy", "Directiva de diagnóstico en manual", TweakCategory.WindowsServices)
            .Why("Corta la recogida de trazas de diagnóstico cuando no se está usando.")
            .About("DPS ejecuta el servicio de directiva de diagnóstico. En manual solo arranca si otra herramienta lo pide.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .ManualService("DPS")
            .Build();

        yield return TweakBuilder.Create("svc.wallet", "Cartera de Windows en manual", TweakCategory.WindowsServices)
            .Why("Quita un servicio que solo sirve para pagos y tarjetas guardadas.")
            .About("WalletService atiende la cartera de Windows. En manual permanece dormido.")
            .WithRisk(RiskLevel.Safe)
            .ManualService("WalletService")
            .Build();

        yield return TweakBuilder.Create("svc.phone-service", "Servicio de telefonía en manual", TweakCategory.WindowsServices)
            .Why("Elimina un proceso pensado para telefonía móvil en equipos sin módem.")
            .About("PhoneSvc gestiona llamadas y datos móviles. En un equipo sin módem no tiene uso.")
            .WithRisk(RiskLevel.Safe)
            .ManualService("PhoneSvc")
            .Build();

        yield return TweakBuilder.Create("svc.sensor-service", "Servicio de sensores en manual", TweakCategory.WindowsServices)
            .Why("Ahorra memoria en equipos sin sensores de orientación o luz.")
            .About("SensorService da soporte a sensores de tablets y convertibles.")
            .WithRisk(RiskLevel.Moderate)
            .ManualService("SensorService")
            .Build();

        yield return TweakBuilder.Create("svc.wdi-hosts", "Hosts de diagnóstico en manual", TweakCategory.WindowsServices)
            .Why("Impide que se lancen diagnósticos de soporte sin que nadie los pida.")
            .About("WdiServiceHost y WdiSystemHost resuelven problemas automáticamente. En manual se activan a demanda.")
            .WithRisk(RiskLevel.Low)
            .ManualService("WdiServiceHost")
            .ManualService("WdiSystemHost")
            .Build();

        yield return TweakBuilder.Create("svc.wap-push", "Mensajería WAP desactivada", TweakCategory.WindowsServices)
            .Why("Elimina un servicio heredado de telefonía que Windows mantiene por compatibilidad.")
            .About("dmwappushservice gestiona mensajes WAP push. Ningún equipo de escritorio lo necesita.")
            .WithRisk(RiskLevel.Safe)
            .DisableService("dmwappushservice")
            .Build();

        yield return TweakBuilder.Create("bg.background-apps-off", "Aplicaciones en segundo plano desactivadas", TweakCategory.BackgroundProcesses)
            .Why("Evita que las aplicaciones de la Tienda sigan ejecutándose tras cerrarlas.")
            .About("GlobalUserDisabled impide que las aplicaciones de la Tienda se ejecuten en segundo plano.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\BackgroundAccessApplications", "GlobalUserDisabled", 1)
            .Build();

        yield return TweakBuilder.Create("bg.search-background", "Búsqueda en segundo plano desactivada", TweakCategory.BackgroundProcesses)
            .Why("El indexador deja de mantener la búsqueda activa cuando la ventana está cerrada.")
            .About("BackgroundAppToggle desactiva la actividad de la búsqueda en segundo plano.")
            .WithRisk(RiskLevel.Low)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "BackgroundAppToggle", 0)
            .Build();
    }

    private static IEnumerable<TweakDefinition> PowerExpansion()
    {
        yield return TweakBuilder.Create("power.processor-max-100", "Procesador al 100 % como máximo", TweakCategory.PowerManagement)
            .Why("Impide que el plan recorte la frecuencia máxima del procesador.")
            .About("Ajusta PROCTHROTTLEMAX al 100 % en todos los planes activos.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance)
            .Power(ProcessorGroup, ProcessorMax, 100, 100, "Estado máximo del procesador")
            .Build();

        yield return TweakBuilder.Create("power.processor-min-100", "Procesador siempre a máxima frecuencia", TweakCategory.PowerManagement)
            .Why("Elimina el retardo de subida de frecuencia en juegos y aplicaciones exigentes.")
            .About("Fija PROCTHROTTLEMIN al 100 %. El equipo consume más y calienta más; no lo uses en portátiles con batería.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .Power(ProcessorGroup, ProcessorMin, 100, 100, "Estado mínimo del procesador")
            .Build();

        yield return TweakBuilder.Create("power.boost-aggressive", "Impulso del procesador agresivo", TweakCategory.PowerManagement)
            .Why("La frecuencia sube antes cuando la carga aumenta de golpe.")
            .About("Pone PERFBOOSTMODE en agresivo. Aumenta el consumo puntual.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive)
            .Power(ProcessorGroup, ProcessorBoost, 2, 2, "Modo de impulso del procesador")
            .Build();

        yield return TweakBuilder.Create("power.disable-idle-states", "Estados de reposo del procesador desactivados", TweakCategory.PowerManagement)
            .Why("Reduce el tiempo de reacción del procesador en cargas intermitentes.")
            .About("Desactiva los estados C del procesador. Es un ajuste de consumo alto: úsalo solo en equipos de sobremesa conectados a la corriente.")
            .WithRisk(RiskLevel.High)
            .InProfiles(TweakProfile.Performance)
            .Power(ProcessorGroup, ProcessorIdleDisable, 1, 1, "Desactivar estados de reposo")
            .Build();

        yield return TweakBuilder.Create("power.never-sleep", "El equipo nunca suspende", TweakCategory.PowerManagement)
            .Why("Evita suspensiones que interrumpen descargas, juegos o tareas largas.")
            .About("Pone el tiempo de suspensión en 0 (nunca). La pantalla puede seguir apagándose según el plan.")
            .WithRisk(RiskLevel.Low)
            .Power(SleepGroup, StandbyIdle, 0, 0, "Suspender después de")
            .Build();

        yield return TweakBuilder.Create("power.never-hibernate", "El equipo nunca hiberna", TweakCategory.PowerManagement)
            .Why("Evita hibernaciones inesperadas y escrituras grandes en disco.")
            .About("Pone el tiempo de hibernación en 0 (nunca).")
            .WithRisk(RiskLevel.Safe)
            .Power(SleepGroup, HibernateIdle, 0, 0, "Hibernar después de")
            .Build();

        yield return TweakBuilder.Create("power.adaptive-brightness-off", "Brillo adaptativo desactivado", TweakCategory.PowerManagement)
            .Why("El brillo deja de cambiar solo y la imagen se mantiene estable.")
            .About("Desactiva el ajuste automático de brillo según la luz ambiental.")
            .WithRisk(RiskLevel.Safe)
            .Power(VideoGroup, AdaptiveBrightness, 0, 0, "Brillo adaptativo")
            .Build();

        yield return TweakBuilder.Create("power.energy-estimation-off", "Estimación de energía desactivada", TweakCategory.PowerManagement)
            .Why("Quita una tarea de análisis de consumo que corre en segundo plano.")
            .About("EnergyEstimationEnabled en 0 evita el cálculo continuo de estimaciones de energía.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Power", "EnergyEstimationEnabled", 0)
            .Build();
    }

    private static readonly Guid ProcessorGroup = new("54533251-82be-4824-96c1-47b60b740d00");
    private static readonly Guid ProcessorMin = new("893dee8e-2bef-41e0-89c6-b55d0929964c");
    private static readonly Guid ProcessorMax = new("bc5038f7-23e0-4960-96da-33abaf5935ec");
    private static readonly Guid ProcessorBoost = new("be337238-0d82-4146-a960-4f3749d470c7");
    private static readonly Guid ProcessorIdleDisable = new("5d76a2ca-e8c0-402f-a133-2158492d58ad");
    private static readonly Guid SleepGroup = new("238c9fa8-0aad-41ed-83f4-97be242c8f20");
    private static readonly Guid StandbyIdle = new("29f6c1db-86da-48c5-9fdb-f2b67b1f44da");
    private static readonly Guid HibernateIdle = new("9d7815a6-7ee4-497e-8888-515a05f02364");
    private static readonly Guid VideoGroup = new("7516b95f-f776-4464-8c53-06167f40cc99");
    private static readonly Guid AdaptiveBrightness = new("aded5e82-b909-4619-9949-f5d71dac0bcb");
}
