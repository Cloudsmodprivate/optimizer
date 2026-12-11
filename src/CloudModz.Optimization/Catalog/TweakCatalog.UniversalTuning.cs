using CloudModz.Core.Models;
using CloudModz.Infrastructure.Power;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    /// <summary>
    /// Ampliación universal II: energía fina, pila TCP/IP, DNS, audio MMCSS,
    /// gráficos, portátiles y respuesta visual del escritorio.
    /// </summary>
    private static IEnumerable<TweakDefinition> UniversalTuningExpansion()
    {
        // ── Energía: refrigeración y acciones de botones ──
        yield return Pwr("ext.power.cooling-active", "Refrigeración activa del procesador", TweakCategory.PowerManagement,
            "Fuerza la política de refrigeración activa: sube el ventilador antes de bajar la frecuencia.",
            "Mantiene las frecuencias altas más tiempo en cargas sostenidas; puede aumentar el ruido.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance],
            PowerIds.SubProcessor, new Guid("94d3a615-a899-4ac5-ae2b-e4d8f634367f"), 1, 1, "Política de refrigeración del sistema");
        yield return Pwr("ext.power.idle-states-off", "Estados de reposo del procesador desactivados", TweakCategory.PowerManagement,
            "Desactiva los estados de reposo C1-C3 para que ningún núcleo entre en bajo consumo.",
            "Reduce la latencia de despertar de los núcleos; sube consumo y temperatura.",
            RiskLevel.High, [TweakProfile.Performance], PowerIds.SubProcessor,
            new Guid("5d76a2ca-e8c0-402f-a133-2158492d58ad"), 1, 0, "Desactivar estados de reposo",
            restart: true, requirements: [CompatibilityRequirement.DesktopOnly]);
        yield return Pwr("ext.power.unattended-sleep-off", "Sin suspensión automática por inactividad", TweakCategory.PowerManagement,
            "Pone el tiempo de suspensión no atendida en cero para que el PC no se duerma solo.",
            "Evita cortes en descargas, compilaciones y partidas largas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            PowerIds.SubSleep, new Guid("7bc4a2f9-d8fc-4469-b07b-33eb785aaca0"), 0, 0, "Suspensión no atendida");
        yield return Pwr("ext.power.wake-timers-off", "Desactivar temporizadores de activación", TweakCategory.PowerManagement,
            "Impide que tareas programadas despierten el equipo desde suspensión.",
            "Evita despertares nocturnos que consumen batería y escriben en disco.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            PowerIds.SubSleep, new Guid("bd3b718a-0680-4d9d-8ab2-e1d2b4ac806d"), 0, 0, "Permitir temporizadores de activación");
        yield return Pwr("ext.power.sleep-button-nothing", "Botón de suspensión sin acción", TweakCategory.PowerManagement,
            "El botón físico de suspensión deja de suspender el equipo.",
            "Evita suspensiones accidentales en equipos de escritorio con ese botón.",
            RiskLevel.Low, [], new Guid("4f971e89-eebd-4455-a8de-9e59040e7347"),
            new Guid("7648efa3-dd9c-4e3e-b566-50f929386280"), 0, 0, "Acción del botón de suspensión");
        yield return Pwr("ext.power.power-button-nothing", "Botón de encendido sin apagado", TweakCategory.PowerManagement,
            "Pulsar el botón de encendido ya no apaga el equipo; hay que usar el menú Inicio.",
            "Protege trabajos largos de pulsaciones accidentales.",
            RiskLevel.Moderate, [TweakProfile.Performance], new Guid("4f971e89-eebd-4455-a8de-9e59040e7347"),
            new Guid("a7066653-8d6c-40a8-910e-a1f54b84c7e5"), 0, 0, "Acción del botón de encendido");

        // ── Pila TCP/IP: parámetros documentados que no toca el catálogo base ──
        yield return RegDword("ext.tcp.rfc1323", "Ventana TCP con escalado RFC 1323", TweakCategory.TcpIpConfiguration,
            "Activa Tcp1323Opts para permitir ventanas mayores de 64 KB.",
            "Mejora el rendimiento en conexiones de alta latencia y banda ancha.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "Tcp1323Opts", 1, restart: true);
        yield return RegDword("ext.tcp.timed-wait", "Tiempo de espera TIME_WAIT reducido", TweakCategory.TcpIpConfiguration,
            "Baja TcpTimedWaitDelay a 30 segundos.",
            "Libera puertos antes y evita agotamiento en equipos con muchas conexiones cortas.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TcpTimedWaitDelay", 30, restart: true);
        yield return RegDword("ext.tcp.max-user-port", "Rango de puertos efímeros ampliado", TweakCategory.TcpIpConfiguration,
            "Sube MaxUserPort a 65534 para que el sistema tenga más puertos salientes.",
            "Evita fallos de conexión en sesiones P2P, juegos y servidores locales.",
            RiskLevel.Moderate, [TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "MaxUserPort", 65534, restart: true);
        yield return RegDword("ext.tcp.retransmissions", "Reintentos TCP acotados", TweakCategory.TcpIpConfiguration,
            "Reduce TcpMaxDataRetransmissions de 5 por defecto a 3.",
            "Hace que una conexión caída falle antes en lugar de quedar colgada.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TcpMaxDataRetransmissions", 3);
        yield return RegDword("ext.tcp.arp-cache-life", "Vida de caché ARP ajustada", TweakCategory.TcpIpConfiguration,
            "Fija ArpCacheLife en 120 segundos.",
            "Mantiene fresca la tabla ARP en redes con cambios de dispositivo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "ArpCacheLife", 120);
        yield return RegDword("ext.tcp.arp-min-life", "Vida mínima de entradas ARP", TweakCategory.TcpIpConfiguration,
            "Fija ArpCacheMinReferencedLife en 600 segundos para entradas en uso.",
            "Reduce consultas ARP repetidas en redes domésticas estables.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "ArpCacheMinReferencedLife", 600);
        yield return RegDword("ext.tcp.icmp-redirect-off", "Ignorar redirecciones ICMP", TweakCategory.TcpIpConfiguration,
            "Pone EnableICMPRedirect en 0.",
            "Impide que un equipo de la red redirija tu tráfico a otro camino.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "EnableICMPRedirect", 0, restart: true);
        yield return RegDword("ext.tcp.source-routing-off", "Descartar enrutamiento de origen IP", TweakCategory.TcpIpConfiguration,
            "Pone DisableIPSourceRouting en 2: no se acepta enrutamiento de origen.",
            "Cierra una técnica clásica para desviar tráfico y reconocer la red.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "DisableIPSourceRouting", 2, restart: true);

        // ── DNS: caché y resolución local ──
        yield return RegDword("ext.dns.cache-max-ttl", "Caché DNS de un día", TweakCategory.DnsOptimization,
            "Fija MaxCacheTtl en 86400 segundos para conservar respuestas un día.",
            "Reduce consultas repetidas y acelera la navegación en sitios habituales.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "MaxCacheTtl", 86400);
        yield return RegDword("ext.dns.negative-cache", "Sin caché de respuestas negativas", TweakCategory.DnsOptimization,
            "Pone NegativeCacheTime en 0 para no memorizar dominios que no resuelven.",
            "Evita fallos persistentes tras corregir un registro DNS.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "NegativeCacheTime", 0);
        yield return RegDword("ext.dns.net-failure-cache", "Sin caché de fallos de red", TweakCategory.DnsOptimization,
            "Pone NetFailureCacheTime en 0.",
            "La resolución se reintenta de inmediato cuando vuelve la red.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Dnscache\Parameters", "NetFailureCacheTime", 0);
        yield return RegDword("ext.dns.smart-name-off", "Desactivar resolución de nombres inteligente", TweakCategory.DnsOptimization,
            "Aplica DisableSmartNameResolution por directiva al cliente DNS.",
            "Evita sondeos de sufijos que añaden latencia en dominios de una sola etiqueta.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows NT\DNSClient", "DisableSmartNameResolution", 1);

        // ── Audio: perfil MMCSS del motor de audio ──
        const string AudioTask = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Audio";
        yield return RegString("ext.audio.scheduling-category", "Categoría de planificación de audio alta", TweakCategory.AudioOptimization,
            "Pone Scheduling Category en High para el perfil de audio de MMCSS.",
            "El motor de audio recibe CPU antes que el trabajo de fondo.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "Scheduling Category", "High");
        yield return RegDword("ext.audio.priority", "Prioridad de hilo de audio", TweakCategory.AudioOptimization,
            "Sube la prioridad del perfil Audio de MMCSS a 6.",
            "Reduce chasquidos y cortes cuando el sistema está cargado.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "Priority", 6);
        yield return RegString("ext.audio.sfio-priority", "E/S de audio en prioridad alta", TweakCategory.AudioOptimization,
            "Pone SFIO Priority en High.",
            "Las operaciones de audio no esperan detrás de E/S de disco normales.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "SFIO Priority", "High");
        yield return RegDword("ext.audio.clock-rate", "Reloj de audio a 10 kHz de resolución", TweakCategory.AudioOptimization,
            "Fija Clock Rate en 10000 para el planificador de audio.",
            "Da al motor de audio una base de tiempo más fina.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "Clock Rate", 10000);
        yield return RegDword("ext.audio.gpu-priority", "Prioridad GPU del audio", TweakCategory.AudioOptimization,
            "Sube GPU Priority del perfil Audio a 8.",
            "Evita que la composición gráfica retrase el procesamiento de audio.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "GPU Priority", 8);
        yield return RegDword("ext.audio.affinity", "Afinidad de audio en todos los núcleos", TweakCategory.AudioOptimization,
            "Pone Affinity en 0 para no restringir el motor de audio a un núcleo.",
            "Permite repartir el audio entre núcleos y evita un cuello de botella.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "Affinity", 0);
        yield return RegString("ext.audio.background-only", "Audio no limitado a segundo plano", TweakCategory.AudioOptimization,
            "Pone Background Only en False para el perfil Audio.",
            "El audio de primer plano mantiene su prioridad completa.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Competitive, TweakProfile.Performance], AudioTask, "Background Only", "False");

        // ── Gráficos: comportamiento del controlador ──
        yield return RegDword("ext.gpu.tdr-ddi-delay", "Espera TDR ampliada para el controlador", TweakCategory.GraphicsConfiguration,
            "Fija TdrDdiDelay en 10 segundos en GraphicsDrivers.",
            "Da más margen al controlador antes de que Windows reinicie la GPU por un tirón.",
            RiskLevel.Moderate, [TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "TdrDdiDelay", 10, restart: true);
        yield return RegDword("ext.gpu.miracast-off", "Soporte Miracast desactivado", TweakCategory.GraphicsConfiguration,
            "Pone PlatformSupportMiracast en 0.",
            "Quita el soporte de proyección inalámbrica que consume recursos gráficos en equipos sin pantallas externas.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "PlatformSupportMiracast", 0, restart: true);

        // ── Portátiles: batería y pantalla ──
        yield return Pwr("ext.laptop.battery-saver-threshold", "Ahorro de batería al 25 %", TweakCategory.LaptopOptimization,
            "Activa el ahorro de energía cuando la batería baja del 25 %.",
            "Alarga la autonomía en los últimos tramos sin cambiar el rendimiento enchufado.",
            RiskLevel.Low, [TweakProfile.Balanced], new Guid("e73a048d-bf27-4f12-9731-8b2076e8891f"),
            new Guid("e69653ca-cf7f-4f05-aa73-cb833fa90ad4"), 25, 25, "Umbral de ahorro de batería",
            requirements: [CompatibilityRequirement.LaptopOnly]);
        yield return Pwr("ext.laptop.hibernate-idle-off", "Sin hibernación por inactividad", TweakCategory.LaptopOptimization,
            "Pone el temporizador de hibernación en cero.",
            "Evita guardar varios GB en disco tras un rato sin uso.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], PowerIds.SubSleep,
            new Guid("9d7815a6-7ee4-497e-8888-515a05f02364"), 0, 0, "Hibernar tras",
            requirements: [CompatibilityRequirement.LaptopOnly]);
        yield return RegString("ext.laptop.overlay-dc-efficient", "Modo de energía eficiente con batería", TweakCategory.LaptopOptimization,
            "Selecciona el modo de energía Eficiencia óptima cuando el equipo usa batería.",
            "Baja consumo y temperatura lejos del enchufe.",
            RiskLevel.Low, [TweakProfile.Balanced],
            @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActiveOverlayDcPowerScheme",
            "961cc777-2547-4f9d-8174-7d86181b8a7a", requirements: [CompatibilityRequirement.LaptopOnly]);
        yield return RegString("ext.laptop.overlay-ac-balanced", "Modo de energía equilibrado enchufado", TweakCategory.LaptopOptimization,
            "Selecciona el modo Equilibrado cuando el equipo está enchufado.",
            "Evita el modo Eficiencia óptima mientras hay corriente, que limita el boost.",
            RiskLevel.Low, [TweakProfile.Balanced],
            @"SYSTEM\CurrentControlSet\Control\Power\User\PowerSchemes", "ActiveOverlayAcPowerScheme",
            "00000000-0000-0000-0000-000000000000", requirements: [CompatibilityRequirement.LaptopOnly]);
        yield return Pwr("ext.laptop.brightness-dc", "Brillo de pantalla al 40 % con batería", TweakCategory.LaptopOptimization,
            "Fija el brillo en batería al 40 %.",
            "El panel es el mayor consumidor; bajarlo alarga la autonomía de forma medible.",
            RiskLevel.Low, [TweakProfile.Balanced], PowerIds.SubVideo,
            new Guid("aded5e82-b909-4619-9949-f5d71dac0bcb"), 100, 40, "Brillo de pantalla",
            requirements: [CompatibilityRequirement.LaptopOnly]);

        // ── Escritorio: animaciones y composición ──
        yield return RegDword("ext.desk.visual-effects-performance", "Efectos visuales orientados a rendimiento", TweakCategory.DesktopOptimization,
            "Pone VisualFXSetting en 2: Windows prioriza velocidad sobre animaciones.",
            "Reduce trabajo de composición en equipos con gráficos integrados.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "VisualFXSetting", 2, currentUser: true);
        yield return RegString("ext.desk.min-animate", "Sin animación al minimizar ventanas", TweakCategory.DesktopOptimization,
            "Pone MinAnimate en 0 en las métricas de ventana.",
            "Las ventanas se minimizan al instante, sin interpolación.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", currentUser: true);
        yield return RegDword("ext.desk.taskbar-animations", "Sin animaciones en la barra de tareas", TweakCategory.DesktopOptimization,
            "Desactiva TaskbarAnimations.",
            "Menos fotogramas que componer al abrir y cerrar aplicaciones.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "TaskbarAnimations", 0, currentUser: true);
        yield return RegDword("ext.desk.transparency-off", "Transparencias desactivadas", TweakCategory.DesktopOptimization,
            "Pone EnableTransparency en 0.",
            "Ahorra mezcla alfa en la interfaz, notable con iGPU.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Themes\Personalize", "EnableTransparency", 0, currentUser: true);
        yield return RegDword("ext.desk.aero-peek-off", "Vista previa Aero Peek desactivada", TweakCategory.DesktopOptimization,
            "Pone EnableAeroPeek en 0 en DWM.",
            "Evita renderizar miniaturas al pasar el ratón por la barra de tareas.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\DWM", "EnableAeroPeek", 0, currentUser: true);
        yield return RegString("ext.desk.drag-full-windows", "Sin contenido al arrastrar ventanas", TweakCategory.DesktopOptimization,
            "Pone DragFullWindows en 0: al arrastrar solo se mueve el marco.",
            "Reduce repintados continuos en equipos con gráficos lentos.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"Control Panel\Desktop", "DragFullWindows", "0", currentUser: true, restart: true);

        // ── Estabilidad: fallos y recuperación ──
        yield return RegDword("ext.stab.auto-reboot-off", "Sin reinicio automático tras fallo grave", TweakCategory.SystemStability,
            "Pone AutoReboot en 0 en CrashControl.",
            "Evita bucles de reinicio y deja ver el error real en pantalla.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Control\CrashControl", "AutoReboot", 0);
        yield return RegDword("ext.stab.wer-off", "Informes de errores desactivados", TweakCategory.SystemStability,
            "Pone Disabled en 1 para Windows Error Reporting.",
            "Evita que WER recopile y envíe datos tras cada fallo.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1);
        yield return RegDword("ext.stab.wer-ui-off", "Sin diálogos de error de Windows", TweakCategory.SystemStability,
            "Pone DontShowUI en 1 para Windows Error Reporting.",
            "Los fallos se registran sin interrumpir con ventanas modales.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "DontShowUI", 1);

        // ── Recursos del sistema ──
        yield return RegDword("ext.res.user-handles", "Cuota de identificadores de usuario ampliada", TweakCategory.ResourceManagement,
            "Sube USERProcessHandleQuota a 10000.",
            "Evita errores de recursos en sesiones con muchas ventanas y aplicaciones.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", "USERProcessHandleQuota", 10000, restart: true);
        yield return RegDword("ext.res.gdi-handles", "Cuota de objetos GDI ampliada", TweakCategory.ResourceManagement,
            "Sube GDIProcessHandleQuota a 10000.",
            "Reduce fallos de dibujo en programas con muchas fuentes y controles.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Windows", "GDIProcessHandleQuota", 10000, restart: true);
        yield return RegDword("ext.res.lanman-size", "Caché de archivos compartidos ampliada", TweakCategory.ResourceManagement,
            "Pone Size en 3 para el servidor Lanman, que aumenta la caché de archivos.",
            "Mejora el acceso a carpetas compartidas en equipos con RAM de sobra.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "Size", 3, restart: true);
    }
}
