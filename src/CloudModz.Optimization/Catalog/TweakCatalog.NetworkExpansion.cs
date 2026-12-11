using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private const string TcpipParameters = @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters";
    private const string KernelKey = @"SYSTEM\CurrentControlSet\Control\Session Manager\kernel";

    private static IEnumerable<TweakDefinition> NetworkExpansion()
    {
        yield return TweakBuilder.Create("net.window-scaling", "Escalado de ventana TCP activado", TweakCategory.NetworkOptimization)
            .Why("Permite ventanas de recepción grandes y mejor velocidad en conexiones de alta latencia.")
            .About("Tcp1323Opts en 3 activa escalado de ventana y marcas de tiempo en el protocolo TCP.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Balanced)
            .DwordMachine(TcpipParameters, "Tcp1323Opts", 3)
            .Build();

        yield return TweakBuilder.Create("net.sack", "Confirmaciones selectivas activadas", TweakCategory.NetworkOptimization)
            .Why("Recupera antes los paquetes perdidos en lugar de reenviar la ventana completa.")
            .About("SackOpts en 1 activa SACK, la base de la recuperación rápida de pérdidas en TCP.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Balanced)
            .DwordMachine(TcpipParameters, "SackOpts", 1)
            .Build();

        yield return TweakBuilder.Create("net.default-ttl", "TTL de paquetes en 64", TweakCategory.NetworkOptimization)
            .Why("Mantiene un valor estándar que evita problemas de fragmentación en algunas redes.")
            .About("DefaultTTL en 64 es el valor recomendado para redes modernas.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Balanced)
            .DwordMachine(TcpipParameters, "DefaultTTL", 64)
            .Build();

        yield return TweakBuilder.Create("net.dup-acks", "Respuesta rápida a paquetes duplicados", TweakCategory.NetworkOptimization)
            .Why("Acelera la retransmisión cuando llegan ACK duplicados.")
            .About("TcpMaxDupAcks en 2 reduce el tiempo de espera antes de retransmitir.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive)
            .DwordMachine(TcpipParameters, "TcpMaxDupAcks", 2)
            .Build();

        yield return TweakBuilder.Create("net.qos-reserve", "Reserva de ancho de banda QoS liberada", TweakCategory.NetworkOptimization)
            .Why("Recupera el 20 % que Windows reserva por defecto para QoS.")
            .About("NonBestEffortLimit en 0 libera el ancho de banda reservado cuando no hay tráfico con prioridad.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\Psched", "NonBestEffortLimit", 0)
            .Build();

        yield return TweakBuilder.Create("net.smb-throttling", "Limitación de ancho de banda SMB desactivada", TweakCategory.NetworkOptimization)
            .Why("Las copias por red local dejan de estar limitadas artificialmente.")
            .About("DisableBandwidthThrottling en 1 evita que SMB limite la transferencia en conexiones de latencia alta.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Performance)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "DisableBandwidthThrottling", 1)
            .Build();

        yield return TweakBuilder.Create("net.tcp-keepalive", "Mantenimiento de conexión TCP ajustado", TweakCategory.NetworkOptimization)
            .Why("Mantiene vivas las conexiones sin enviar paquetes innecesarios cada hora.")
            .About("KeepAliveTime en 300000 (5 minutos) reduce la detección tardía de conexiones caídas.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Balanced)
            .DwordMachine(TcpipParameters, "KeepAliveTime", 300000)
            .Build();

        yield return TweakBuilder.Create("net.ipv6-off", "IPv6 desactivado", TweakCategory.NetworkOptimization)
            .Why("Evita resoluciones y túneles IPv6 en redes que no los usan.")
            .About("DisabledComponents en 0xFF desactiva todos los componentes de IPv6. Algunos operadores y aplicaciones lo necesitan: si algo deja de conectar, revierte este ajuste.")
            .WithRisk(RiskLevel.High)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Services\Tcpip6\Parameters", "DisabledComponents", 0xFF)
            .RestartRequired()
            .Build();

        yield return TweakBuilder.Create("net.wifi-sense", "Wi-Fi Sense desactivado", TweakCategory.NetworkOptimization)
            .Why("Impide compartir credenciales de redes y sugerir redes abiertas.")
            .About("Desactiva el uso compartido de contraseñas Wi-Fi y la conexión automática a redes sugeridas.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\WcmSvc\wifinetworkmanager\config", "WiFiSenseCredShared", 0)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\WcmSvc\wifinetworkmanager\config", "WiFiSenseOpen", 0)
            .Build();
    }

    private static IEnumerable<TweakDefinition> InternetExpansion()
    {
        yield return TweakBuilder.Create("inet.max-connections", "Más conexiones simultáneas por servidor", TweakCategory.InternetOptimization)
            .Why("Las páginas con muchos recursos cargan en menos tandas.")
            .About("MaxConnectionsPerServer en 16 permite hasta dieciséis conexiones por servidor en WinINET.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings", "MaxConnectionsPerServer", 16)
            .Build();

        yield return TweakBuilder.Create("inet.proxy-autodetect-off", "Detección automática de proxy desactivada", TweakCategory.InternetOptimization)
            .Why("Elimina la consulta WPAD que retrasa la primera petición en algunas redes.")
            .About("AutoDetect en 0 desactiva la detección automática de configuración de proxy.")
            .WithRisk(RiskLevel.Moderate)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings", "AutoDetect", 0)
            .Build();

        yield return TweakBuilder.Create("inet.http11", "HTTP/1.1 activado en WinINET", TweakCategory.InternetOptimization)
            .Why("Permite conexiones persistentes y descargas en paralelo.")
            .About("EnableHttp1_1 en 1 asegura el uso de HTTP/1.1 en las aplicaciones que usan WinINET.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Internet Settings", "EnableHttp1_1", 1)
            .Build();
    }

    private static IEnumerable<TweakDefinition> CpuExpansion()
    {
        yield return TweakBuilder.Create("cpu.critical-workers", "Más hilos de trabajo críticos", TweakCategory.CpuOptimization)
            .Why("Evita bloqueos cuando varias aplicaciones piden E/S al mismo tiempo.")
            .About("AdditionalCriticalWorkerThreads en 8 amplía el grupo de hilos críticos del ejecutivo de Windows.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Executive", "AdditionalCriticalWorkerThreads", 8)
            .Build();

        yield return TweakBuilder.Create("cpu.delayed-workers", "Más hilos de trabajo diferido", TweakCategory.CpuOptimization)
            .Why("Reduce la latencia de tareas en segundo plano sin competir con las críticas.")
            .About("AdditionalDelayedWorkerThreads en 8 amplía el grupo de hilos diferidos.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Executive", "AdditionalDelayedWorkerThreads", 8)
            .Build();

        yield return TweakBuilder.Create("cpu.dpc-threading", "DPC en hilos independientes", TweakCategory.CpuOptimization)
            .Why("Los controladores de interrupción dejan de bloquear el hilo principal del procesador.")
            .About("ThreadDpcEnable en 1 ejecuta las llamadas diferidas de los controladores en hilos de trabajo.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance)
            .DwordMachine(KernelKey, "ThreadDpcEnable", 1)
            .RestartRequired()
            .Build();

        yield return TweakBuilder.Create("cpu.timer-distribution", "Distribución de temporizadores entre núcleos", TweakCategory.CpuOptimization)
            .Why("Reparte los temporizadores y evita que un solo núcleo atienda todos los avisos.")
            .About("DistributeTimers en 1 distribuye los temporizadores entre los procesadores disponibles.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Competitive, TweakProfile.Performance)
            .DwordMachine(KernelKey, "DistributeTimers", 1)
            .Build();
    }

    private static IEnumerable<TweakDefinition> GpuExpansion()
    {
        yield return TweakBuilder.Create("gpu.tdr-delay", "Margen de recuperación de la GPU ampliado", TweakCategory.GpuOptimization)
            .Why("Evita que un pico de carga reinicie el controlador gráfico antes de tiempo.")
            .About("TdrDelay en 10 segundos da más margen al controlador antes de declarar un bloqueo. No aumenta los FPS: evita reinicios del driver.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "TdrDelay", 10)
            .RestartRequired()
            .Build();

        yield return TweakBuilder.Create("gpu.flip-model", "Modelo de presentación moderno en DirectX", TweakCategory.DirectXOptimization)
            .Why("Reduce el retraso entre el fotograma y su presentación en pantalla.")
            .About("SwapEffectUpgradeEnable en 1 hace que los juegos con DirectX 11 usen el modelo de presentación de volteo, el mismo de DirectX 12.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive)
            .StringCurrentUser(@"SOFTWARE\Microsoft\DirectX\UserGpuPreferences", "DirectXUserGlobalSettings", "SwapEffectUpgradeEnable=1;")
            .Build();

        yield return TweakBuilder.Create("gpu.mpo-off", "Superposiciones múltiples del escritorio desactivadas", TweakCategory.GpuOptimization)
            .Why("Elimina parpadeos y tirones en algunos equipos con dos pantallas.")
            .About("OverlayTestMode en 5 desactiva las superposiciones multiplano del compositor. Se usa para corregir parpadeos; puede reducir la eficiencia energética del vídeo.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\Dwm", "OverlayTestMode", 5)
            .RestartRequired()
            .Build();
    }

    private static IEnumerable<TweakDefinition> CompetitiveExpansion()
    {
        yield return TweakBuilder.Create("competitive.timer-resolution", "Temporizador de alta resolución para aplicaciones", TweakCategory.CompetitiveGaming)
            .Why("Permite que los juegos pidan un temporizador de 0,5 ms sin afectar al resto del sistema.")
            .About("GlobalTimerResolutionRequests en 1 habilita solicitudes de temporizador de alta resolución por proceso.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Competitive)
            .DwordMachine(KernelKey, "GlobalTimerResolutionRequests", 1)
            .Build();

        yield return TweakBuilder.Create("competitive.win-key", "Tecla Windows desactivada en juegos", TweakCategory.CompetitiveGaming)
            .Why("Evita salir del juego al pulsar la tecla Windows por error.")
            .About("NoWinKeys en 1 desactiva los atajos de la tecla Windows para todos los usuarios del equipo.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Competitive)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoWinKeys", 1)
            .Build();

        yield return TweakBuilder.Create("competitive.input-queues", "Colas de entrada del ratón y el teclado reducidas", TweakCategory.CompetitiveGaming)
            .Why("Disminuye el almacenamiento en búfer de eventos de entrada.")
            .About("Reduce MouseDataQueueSize y KeyboardDataQueueSize a 20. Con cargas extremas pueden perderse eventos; es un ajuste de competición.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Competitive)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Services\mouclass\Parameters", "MouseDataQueueSize", 20)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Services\kbdclass\Parameters", "KeyboardDataQueueSize", 20)
            .RestartRequired()
            .Build();
    }

    private static IEnumerable<TweakDefinition> StorageExpansion()
    {
        yield return TweakBuilder.Create("disk.ntfs-memory-usage", "NTFS con más memoria para metadatos", TweakCategory.DiskOptimization)
            .Why("Acelera el acceso a carpetas con muchos archivos.")
            .About("NtfsMemoryUsage en 2 permite que NTFS use más memoria para caché de metadatos.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsMemoryUsage", 2)
            .Build();

        yield return TweakBuilder.Create("hdd.prefetch-complete", "Prefetch completo en discos mecánicos", TweakCategory.HddOptimization)
            .Why("Windows precarga aplicaciones y arranque en discos tradicionales.")
            .About("EnablePrefetcher en 3 activa la captura previa de aplicaciones y del arranque. En SSD modernos este ajuste apenas aporta y gasta escrituras.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnablePrefetcher", 3)
            .Build();
    }

    private static IEnumerable<TweakDefinition> InputExpansion()
    {
        yield return TweakBuilder.Create("input.hover-time", "Retardo de información emergente reducido", TweakCategory.MouseOptimization)
            .Why("Las descripciones aparecen casi al instante al dejar el puntero encima.")
            .About("MouseHoverTime en 10 milisegundos reduce el tiempo de espera antes de mostrar la ayuda contextual.")
            .WithRisk(RiskLevel.Safe)
            .StringCurrentUser(@"Control Panel\Mouse", "MouseHoverTime", "10")
            .Build();
    }

    private static IEnumerable<TweakDefinition> MultimediaExpansion()
    {
        yield return TweakBuilder.Create("media.ducking-off", "Atenuación automática de audio desactivada", TweakCategory.MultimediaOptimization)
            .Why("La música y el juego dejan de bajar el volumen cuando se activa el micrófono.")
            .About("UserDuckingPreference en 3 desactiva la reducción automática del volumen durante comunicaciones.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Gaming, TweakProfile.Competitive)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Multimedia\Audio", "UserDuckingPreference", 3)
            .Build();
    }

    private static IEnumerable<TweakDefinition> ResponsivenessExpansion()
    {
        yield return TweakBuilder.Create("resp.auto-end-tasks", "Cierre automático de aplicaciones bloqueadas", TweakCategory.WindowsResponsiveness)
            .Why("El apagado no se queda esperando a un programa colgado.")
            .About("AutoEndTasks en 1 cierra las aplicaciones que no responden durante el apagado.")
            .WithRisk(RiskLevel.Low)
            .StringCurrentUser(@"Control Panel\Desktop", "AutoEndTasks", "1")
            .Build();

        yield return TweakBuilder.Create("resp.wait-kill-app", "Espera de cierre de aplicaciones reducida", TweakCategory.WindowsResponsiveness)
            .Why("El sistema tarda menos en apagarse o cerrar sesión.")
            .About("WaitToKillAppTimeout en 2000 milisegundos reduce la espera antes de forzar el cierre.")
            .WithRisk(RiskLevel.Low)
            .StringMachine(@"SYSTEM\CurrentControlSet\Control", "WaitToKillAppTimeout", "2000")
            .Build();

        yield return TweakBuilder.Create("resp.hung-app-timeout", "Detección rápida de aplicaciones bloqueadas", TweakCategory.WindowsResponsiveness)
            .Why("Windows marca antes una ventana que no responde y permite cerrarla.")
            .About("HungAppTimeout en 1000 milisegundos reduce el tiempo para declarar una aplicación bloqueada.")
            .WithRisk(RiskLevel.Safe)
            .StringCurrentUser(@"Control Panel\Desktop", "HungAppTimeout", "1000")
            .Build();

        yield return TweakBuilder.Create("resp.explorer-separate-process", "Explorador en proceso independiente", TweakCategory.WindowsResponsiveness)
            .Why("Si una carpeta se bloquea, el resto del escritorio sigue funcionando.")
            .About("SeparateProcess en 1 ejecuta cada ventana del Explorador en su propio proceso.")
            .WithRisk(RiskLevel.Low)
            .DwordCurrentUser(ExplorerAdvancedKey, "SeparateProcess", 1)
            .Build();
    }

    private static IEnumerable<TweakDefinition> StartupExpansion()
    {
        yield return TweakBuilder.Create("startup.restart-apps", "No reabrir aplicaciones al iniciar sesión", TweakCategory.StartupOptimization)
            .Why("El inicio de sesión es más rápido y no recarga programas que cerraste.")
            .About("RestartApps en 0 impide que Windows reabra las aplicaciones que estaban abiertas al cerrar sesión.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Winlogon", "RestartApps", 0)
            .Build();
    }

    private static IEnumerable<TweakDefinition> MaintenanceExpansion()
    {
        yield return TweakBuilder.Create("maint.automatic-maintenance", "Mantenimiento automático desactivado", TweakCategory.SystemMaintenance)
            .Why("Evita que Windows desfragmente y aplique tareas de mantenimiento en mitad de una sesión.")
            .About("MaintenanceDisabled en 1 detiene el mantenimiento automático programado. La limpieza manual sigue disponible.")
            .WithRisk(RiskLevel.Moderate)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Schedule\Maintenance", "MaintenanceDisabled", 1)
            .Build();

        yield return TweakBuilder.Create("perf.no-boot-logo", "Logo de arranque desactivado", TweakCategory.WindowsPerformance)
            .Why("El arranque muestra menos trabajo gráfico y suele ser algo más rápido.")
            .About("Desactiva la animación del logo de arranque mediante bcdedit. Requiere reinicio.")
            .WithRisk(RiskLevel.Low)
            .BootConfiguration("bootux", "Disabled")
            .RestartRequired()
            .Build();
    }
}