using CloudModz.Core.Models;
using CloudModz.Infrastructure.Changes;
using CloudModz.Infrastructure.Power;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private static IEnumerable<TweakDefinition> PowerTweaks()
    {
        yield return TweakBuilder.Create("power.high-performance", "Plan de energía Alto rendimiento", TweakCategory.PowerManagement)
            .About("Activa el plan Alto rendimiento en lugar de Equilibrado.")
            .Why("Evita que Windows baje la frecuencia del procesador para ahorrar energía.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .PowerPlan(PowerIds.HighPerformance, "Alto rendimiento")
            .Build();

        yield return TweakBuilder.Create("power.ultimate-performance", "Plan de energía Rendimiento máximo", TweakCategory.PowerManagement)
            .About("Activa el plan Rendimiento máximo. Si el equipo no lo tiene creado, el cambio falla sin dejar rastro.")
            .Why("Elimina por completo la gestión agresiva de energía del procesador.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .Requires(CompatibilityRequirement.DesktopOnly)
            .PowerPlan(PowerIds.UltimatePerformance, "Rendimiento máximo")
            .Build();

        yield return TweakBuilder.Create("power.hibernate-off", "Desactivar hibernación", TweakCategory.PowerManagement)
            .About("Ejecuta powercfg /h off y elimina hiberfil.sys, que puede ocupar varios GB.")
            .Why("Recupera espacio en disco y desactiva el arranque rápido. Inicio rápido también se pierde.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .Tagged("espacio")
            .Custom(new HibernateChange(enable: false))
            .Build();

        yield return TweakBuilder.Create("power.fast-startup-off", "Desactivar inicio rápido", TweakCategory.PowerManagement)
            .About("Pone HiberbootEnabled en 0.")
            .Why("El apagado es real y completo: desaparecen fallos raros de controladores tras reiniciar.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Performance)
            .RestartRequired()
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("power.usb-suspend-off", "Desactivar suspensión selectiva USB", TweakCategory.PowerManagement)
            .About("Impide que Windows suspenda los dispositivos USB por inactividad.")
            .Why("Evita desconexiones y microcortes en ratón, teclado y auriculares USB.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Power(PowerIds.SubUsb, PowerIds.UsbSelectiveSuspend, 0, 0, "Suspensión selectiva USB")
            .Build();

        yield return TweakBuilder.Create("power.pcie-aspm-off", "Desactivar ahorro PCI Express", TweakCategory.PowerManagement)
            .About("Pone la administración de energía del enlace PCI Express en 'desactivada'.")
            .Why("Mantiene la GPU y el NVMe a plena velocidad de enlace. Aumenta ligeramente el consumo.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .Power(PowerIds.SubPciExpress, PowerIds.PciAspm, 0, 0, "Administración de energía PCI Express")
            .Build();

        yield return TweakBuilder.Create("power.disk-sleep-off", "Evitar que los discos se apaguen", TweakCategory.PowerManagement)
            .About("Pone el tiempo de apagado del disco en 0 (nunca).")
            .Why("Elimina el retardo de arranque en frío del disco al volver de inactividad.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Power(PowerIds.SubDisk, PowerIds.DiskIdleTimeout, 0, 0, "Apagar disco tras")
            .Build();

        yield return TweakBuilder.Create("power.monitor-sleep-off", "Evitar que el monitor se apague", TweakCategory.PowerManagement)
            .About("Pone el apagado de pantalla en 0 (nunca) para el plan activo.")
            .Why("Evita el parpadeo del monitor y el reajuste de frecuencia durante el juego.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .Power(PowerIds.SubVideo, PowerIds.VideoIdle, 0, 0, "Apagar pantalla tras")
            .Build();

        yield return TweakBuilder.Create("power.wireless-power-saving", "Desactivar ahorro de energía inalámbrico", TweakCategory.PowerManagement)
            .About("Pone el modo de ahorro de energía de la tarjeta inalámbrica en máximo rendimiento.")
            .Why("Reduce picos de latencia y microcortes en Wi-Fi durante el juego.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Power(PowerIds.SubWireless, PowerIds.WirelessPowerSaving, 0, 0, "Modo de ahorro inalámbrico")
            .Build();
    }
}
