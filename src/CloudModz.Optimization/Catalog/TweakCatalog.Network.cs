using CloudModz.Core.Models;
using CloudModz.Infrastructure.Changes;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private const string MultimediaProfile = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile";
    private const string GamesTask = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Games";

    private static IEnumerable<TweakDefinition> NetworkTweaks()
    {
        yield return TweakBuilder.Create("net.tcp-nagle", "Desactivar algoritmo de Nagle", TweakCategory.NetworkOptimization)
            .About("Escribe TcpAckFrequency=1 y TCPNoDelay=1 en cada interfaz de red. Reduce el agrupado de paquetes TCP.")
            .Why("Menor latencia en juegos en línea que usan TCP. No afecta a la velocidad de descarga.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .RestartRequired()
            .Tagged("latencia")
            .Custom(new TcpInterfaceTweakChange())
            .Build();

        yield return TweakBuilder.Create("net.network-throttling", "Quitar límite de red multimedia", TweakCategory.NetworkOptimization)
            .About("Pone NetworkThrottlingIndex en 0xFFFFFFFF para desactivar la limitación de red de 10 paquetes por milisegundo.")
            .Why("Evita picos de latencia cuando suena audio o vídeo mientras juegas.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(MultimediaProfile, "NetworkThrottlingIndex", unchecked((int)0xFFFFFFFF))
            .Build();

        yield return TweakBuilder.Create("net.system-responsiveness", "Priorizar multimedia frente a tareas de fondo", TweakCategory.NetworkOptimization)
            .About("Pone SystemResponsiveness en 10, el valor recomendado para equipos de juegos.")
            .Why("Windows dedica menos CPU a tareas multimedia de fondo y más a lo que tienes delante.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(MultimediaProfile, "SystemResponsiveness", 10)
            .Build();

        yield return TweakBuilder.Create("net.games-task-profile", "Perfil multimedia de juegos en prioridad alta", TweakCategory.GamingOptimization)
            .About("Ajusta la tarea Games de MMCSS: prioridad de GPU 8, prioridad 6, categoría High.")
            .Why("Windows reserva más recursos de planificación de CPU y GPU para el juego en curso.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(GamesTask, "GPU Priority", 8)
            .DwordMachine(GamesTask, "Priority", 6)
            .StringMachine(GamesTask, "Scheduling Category", "High")
            .StringMachine(GamesTask, "SFIO Priority", "High")
            .Build();

        yield return TweakBuilder.Create("net.llmnr-off", "Desactivar LLMNR", TweakCategory.Privacy)
            .About("Pone EnableMulticast en 0 para desactivar Link-Local Multicast Name Resolution.")
            .Why("LLMNR es un vector clásico de suplantación en redes locales. Windows puede resolver por DNS.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("seguridad")
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "EnableMulticast", 0)
            .Build();

        yield return TweakBuilder.Create("net.smb1-off", "Desactivar SMBv1", TweakCategory.Privacy)
            .About("Marca SMB1=0 en el servidor LanmanServer para que no se anuncie ni acepte el protocolo heredado.")
            .Why("SMBv1 es el protocolo explotado por WannaCry. Ningún equipo moderno lo necesita.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .RestartRequired()
            .Tagged("seguridad")
            .DwordMachine(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "SMB1", 0)
            .Build();

        yield return TweakBuilder.Create("net.delivery-optimization-off", "Desactivar Optimización de entrega", TweakCategory.NetworkOptimization)
            .About("Pone DODownloadMode en 0: las actualizaciones se descargan solo desde Microsoft, sin compartirlas con otros equipos.")
            .Why("Evita subir datos a otros PCs usando tu conexión.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 0)
            .Build();
    }
}
