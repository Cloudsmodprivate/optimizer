using CloudModz.Core.Models;
using CloudModz.Infrastructure.Power;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    /// <summary>
    /// Ampliación universal III: directivas de privacidad, servicios secundarios,
    /// tareas de mantenimiento, endurecimiento y ajustes finos del Explorador.
    /// </summary>
    private static IEnumerable<TweakDefinition> UniversalPolicyExpansion()
    {
        const string DataCollection = @"SOFTWARE\Policies\Microsoft\Windows\DataCollection";
        const string SearchPolicy = @"SOFTWARE\Policies\Microsoft\Windows\Windows Search";
        const string ExplorerPolicy = @"SOFTWARE\Policies\Microsoft\Windows\Explorer";
        const string PrivacyAdvanced = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
        const string Lsa = @"SYSTEM\CurrentControlSet\Control\Lsa";
        const string Msv = @"SYSTEM\CurrentControlSet\Control\Lsa\MSV1_0";
        const string PoliciesSystem = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System";

        // ── Privacidad: telemetría, búsqueda y rastros locales ──
        yield return RegDword("ext.priv.feedback-notifications", "Sin solicitudes de comentarios", TweakCategory.Privacy,
            "Aplica DoNotShowFeedbackNotifications=1 en la directiva de datos.",
            "Windows deja de pedir opinión con avisos periódicos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], DataCollection, "DoNotShowFeedbackNotifications", 1);
        yield return RegDword("ext.priv.limit-log-collection", "Recogida de registros limitada", TweakCategory.Privacy,
            "Limita la recopilación de registros de diagnóstico adicionales.",
            "Menos archivos leídos y empaquetados para soporte.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "LimitDiagnosticLogCollection", 1);
        yield return RegDword("ext.priv.limit-dump-collection", "Recogida de volcados limitada", TweakCategory.Privacy,
            "Impide que se recopilen volcados completos de memoria para diagnóstico.",
            "Evita copiar cientos de MB tras un fallo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "LimitDumpCollection", 1);
        yield return RegDword("ext.priv.device-name-telemetry", "Nombre del equipo fuera de la telemetría", TweakCategory.Privacy,
            "Pone AllowDeviceNameInTelemetry en 0.",
            "Los datos de diagnóstico dejan de incluir el nombre del equipo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], DataCollection, "AllowDeviceNameInTelemetry", 0);
        yield return RegDword("ext.priv.onesettings-off", "Sin descargas de OneSettings", TweakCategory.Privacy,
            "Desactiva DisableOneSettingsDownloads, la configuración dinámica que Windows descarga.",
            "Menos conexiones y cambios de configuración no solicitados.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "DisableOneSettingsDownloads", 1);
        yield return RegDword("ext.priv.commercial-pipeline", "Sin canal comercial de datos", TweakCategory.Privacy,
            "Pone AllowCommercialDataPipeline en 0.",
            "El equipo no participa en la recogida comercial de datos de diagnóstico.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "AllowCommercialDataPipeline", 0);
        yield return RegDword("ext.priv.update-compliance", "Sin procesamiento de cumplimiento", TweakCategory.Privacy,
            "Desactiva el procesamiento de datos de cumplimiento de actualizaciones.",
            "Evita inventarios de estado del sistema con fines de telemetría.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "AllowUpdateComplianceProcessing", 0);
        yield return RegDword("ext.priv.build-preview", "Sin vista previa de compilaciones", TweakCategory.Privacy,
            "Pone AllowBuildPreview en 0.",
            "El equipo no recibe compilaciones de vista previa ni su telemetría asociada.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "AllowBuildPreview", 0);
        yield return RegDword("ext.priv.inventory", "Sin inventario de aplicaciones", TweakCategory.Privacy,
            "Desactiva DisableInventory, el inventario de software enviado a Microsoft.",
            "Menos escaneos de programas instalados.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], DataCollection, "DisableInventory", 1);
        yield return RegDword("ext.priv.sensors", "Sensores del sistema bloqueados", TweakCategory.Privacy,
            "Deniega por directiva el acceso a sensores genéricos.",
            "Las apps no pueden leer acelerómetro, luz ambiental ni sensores similares.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableSensors", 1);
        yield return RegDword("ext.priv.location-provider", "Proveedor de ubicación de Windows bloqueado", TweakCategory.Privacy,
            "Desactiva el proveedor de ubicación del sistema, distinto del interruptor general.",
            "Ninguna aplicación recibe posición del servicio de Windows.",
            RiskLevel.High, [],
            @"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableWindowsLocationProvider", 1);
        yield return RegDword("ext.priv.message-sync", "Sin sincronización de mensajes", TweakCategory.Privacy,
            "Pone AllowMessageSync en 0.",
            "Los SMS y mensajes vinculados no se sincronizan con el PC.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\Messaging", "AllowMessageSync", 0);
        yield return RegDword("ext.priv.cloud-search", "Búsqueda en la nube desactivada", TweakCategory.Privacy,
            "Impide que la búsqueda consulte servicios en la nube.",
            "Resultados locales al instante y sin tráfico asociado.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], SearchPolicy, "AllowCloudSearch", 0);
        yield return RegDword("ext.priv.search-location", "Búsqueda sin ubicación", TweakCategory.Privacy,
            "Pone AllowSearchToUseLocation en 0.",
            "El índice de búsqueda no ajusta resultados según tu posición.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], SearchPolicy, "AllowSearchToUseLocation", 0);
        yield return RegDword("ext.priv.connected-search", "Sin búsqueda conectada", TweakCategory.Privacy,
            "Pone ConnectedSearchUseWeb en 0 para el cliente de búsqueda.",
            "La búsqueda no envía la consulta a Internet.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], SearchPolicy, "ConnectedSearchUseWeb", 0);
        yield return RegDword("ext.priv.dynamic-search", "Sin contenido dinámico en búsqueda", TweakCategory.Privacy,
            "Desactiva EnableDynamicContentInWSB.",
            "El cuadro de búsqueda deja de descargar tarjetas y sugerencias.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], SearchPolicy, "EnableDynamicContentInWSB", 0);
        yield return RegDword("ext.priv.websearch-policy", "Búsqueda web bloqueada por directiva", TweakCategory.Privacy,
            "Pone DisableWebSearch en 1 en la directiva de búsqueda.",
            "Refuerza el bloqueo de Bing a nivel de equipo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], SearchPolicy, "DisableWebSearch", 1);
        yield return RegDword("ext.priv.store-openwith", "Sin abrir con la Tienda", TweakCategory.Privacy,
            "Pone NoUseStoreOpenWith en 1.",
            "El menú Abrir con no consulta la Tienda para buscar aplicaciones.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], ExplorerPolicy, "NoUseStoreOpenWith", 1);
        yield return RegDword("ext.priv.instrumentation", "Sin instrumentación del Explorador", TweakCategory.Privacy,
            "Desactiva NoInstrumentation en las directivas del Explorador.",
            "Se dejan de registrar eventos de uso de la interfaz.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoInstrumentation", 1);
        yield return RegDword("ext.priv.graph-recent", "Sin elementos recientes en la nube", TweakCategory.Privacy,
            "Pone DisableGraphRecentItems en 1.",
            "Los accesos recientes no se publican en Microsoft Graph.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "DisableGraphRecentItems", 1);
        yield return RegDword("ext.priv.recent-docs-history", "Sin historial de documentos recientes", TweakCategory.Privacy,
            "Pone NoRecentDocsHistory en 1.",
            "El Explorador deja de guardar la lista de documentos abiertos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoRecentDocsHistory", 1);
        yield return RegDword("ext.priv.recent-docs-menu", "Sin menú de documentos recientes", TweakCategory.Privacy,
            "Pone NoRecentDocsMenu en 1.",
            "Quita la lista de recientes del menú Inicio y del Explorador.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoRecentDocsMenu", 1);
        yield return RegDword("ext.priv.clear-recent-docs", "Borrar recientes al cerrar sesión", TweakCategory.Privacy,
            "Pone ClearRecentDocsOnExit en 1.",
            "Cada cierre de sesión limpia el historial de documentos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "ClearRecentDocsOnExit", 1);
        yield return RegDword("ext.priv.no-recent-templates", "Sin plantillas recientes", TweakCategory.Privacy,
            "Pone NoRecentTemplates en 1.",
            "Los programas dejan de listar plantillas usadas recientemente.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoRecentTemplates", 1);
        yield return RegDword("ext.priv.start-notify-apps", "Sin avisos de nuevas aplicaciones", TweakCategory.Privacy,
            "Pone Start_NotifyNewApps en 0.",
            "Inicio no muestra distintivos de aplicaciones recién instaladas.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance], PrivacyAdvanced, "Start_NotifyNewApps", 0, currentUser: true);
        yield return RegDword("ext.priv.suggested-actions", "Sin acciones sugeridas al copiar", TweakCategory.Privacy,
            "Desactiva ShowSuggestedActions en el Explorador.",
            "Al copiar texto no aparece la burbuja de acciones sugeridas.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance], PrivacyAdvanced, "ShowSuggestedActions", 0, currentUser: true);
        yield return RegDword("ext.priv.tailored-policy", "Sin experiencias personalizadas por directiva", TweakCategory.Privacy,
            "Aplica DisableTailoredExperiencesWithDiagnosticData=1.",
            "Microsoft no usa los datos de diagnóstico para personalizar contenido.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableTailoredExperiencesWithDiagnosticData", 1);

        // ── Limpieza: fuentes de contenido y sincronización ──
        yield return RegDword("ext.debloat.feeds", "Panel de noticias desactivado", TweakCategory.WindowsDebloat,
            "Pone EnableFeeds en 0 en la directiva de fuentes de Windows.",
            "El panel de noticias deja de descargar titulares.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\Windows Feeds", "EnableFeeds", 0);
        yield return RegDword("ext.debloat.onedrive-sync", "OneDrive sin sincronización de archivos", TweakCategory.WindowsDebloat,
            "Pone DisableFileSyncNGSC en 1.",
            "OneDrive no arranca con Windows ni sincroniza carpetas.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\OneDrive", "DisableFileSyncNGSC", 1);
        yield return RegDword("ext.debloat.skydrive-legacy", "OneDrive heredado bloqueado", TweakCategory.WindowsDebloat,
            "Aplica DisableFileSync en la clave heredada de SkyDrive.",
            "Cierra la vía antigua de sincronización en equipos que la conservan.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\Skydrive", "DisableFileSync", 1);
        yield return RegDword("ext.debloat.copilot-button", "Botón de Copilot oculto", TweakCategory.WindowsDebloat,
            "Pone ShowCopilotButton en 0.",
            "Quita el botón de Copilot de la barra de tareas.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            PrivacyAdvanced, "ShowCopilotButton", 0, currentUser: true, requirements: [CompatibilityRequirement.MinBuild(22621)]);
        yield return RegDword("ext.debloat.tips", "Sugerencias de Windows desactivadas", TweakCategory.WindowsDebloat,
            "Desactiva SubscribedContent-338387Enabled, las tarjetas de consejos.",
            "Menos contenido promocional en el sistema.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338387Enabled", 0, currentUser: true);
        yield return RegDword("ext.debloat.lockscreen-tips", "Sin consejos en pantalla de bloqueo", TweakCategory.WindowsDebloat,
            "Desactiva SubscribedContent-338393Enabled.",
            "La pantalla de bloqueo no muestra sugerencias ni enlaces.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338393Enabled", 0, currentUser: true);
        yield return RegDword("ext.debloat.no-internet-openwith", "Sin búsqueda en Internet al abrir archivos", TweakCategory.WindowsDebloat,
            "Pone NoInternetOpenWith en 1.",
            "El diálogo Abrir con no consulta la web para identificar programas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            ExplorerPolicy, "NoInternetOpenWith", 1);
        yield return RegDword("ext.debloat.hide-recently-added", "Sin lista de añadidos recientemente", TweakCategory.WindowsDebloat,
            "Pone HideRecentlyAddedApps en 1 en la directiva del Explorador.",
            "El menú Inicio no muestra la lista de aplicaciones recién instaladas.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            ExplorerPolicy, "HideRecentlyAddedApps", 1);

        // ── Servicios secundarios ──
        yield return Svc("ext.svc.wec", "Recopilador de eventos de Windows",
            "Pone Wecsvc en manual; solo arranca si se reenvían eventos.",
            "Elimina un proceso residente de administración de eventos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "Wecsvc", disable: false);
        yield return Svc("ext.svc.session-env", "Configuración de Escritorio Remoto",
            "Desactiva SessionEnv, necesario para configurar sesiones RDP.",
            "Ahorra recursos si no usas Escritorio Remoto; rompe esa función.",
            RiskLevel.High, [], "SessionEnv");
        yield return Svc("ext.svc.umrdp", "Redirección de dispositivos RDP",
            "Desactiva UmRdpService, que redirige discos e impresoras a sesiones remotas.",
            "Solo tiene sentido si no usas Escritorio Remoto.",
            RiskLevel.High, [], "UmRdpService");
        yield return Svc("ext.svc.ikeext", "Extensiones IKE de IPsec",
            "Pone IKEEXT en manual: arranca cuando se configura IPsec o un VPN que lo use.",
            "Quita un servicio de red residente en equipos sin VPN IPsec.",
            RiskLevel.Moderate, [TweakProfile.Performance], "IKEEXT", disable: false);
        yield return Svc("ext.svc.policy-agent", "Agente de directivas IPsec",
            "Pone PolicyAgent en manual.",
            "Evita trabajo de directivas de red que no se usan.",
            RiskLevel.Moderate, [TweakProfile.Performance], "PolicyAgent", disable: false);
        yield return Svc("ext.svc.winhttp-proxy", "Proxy automático WinHTTP",
            "Pone WinHttpAutoProxySvc en manual; la detección automática de proxy deja de estar disponible.",
            "Reduce un proceso de red, pero puede romper la detección de proxy corporativo.",
            RiskLevel.Moderate, [TweakProfile.Performance], "WinHttpAutoProxySvc", disable: false);
        yield return Svc("ext.svc.sc-policy", "Directiva de tarjetas inteligentes",
            "Desactiva SCPolicySvc.",
            "Elimina la gestión de tarjetas inteligentes en equipos sin lector.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "SCPolicySvc");
        yield return Svc("ext.svc.srm", "Administrador de recursos de almacenamiento",
            "Desactiva SrmSvc, usado para cuotas y filtros de archivos en servidores.",
            "Quita un servicio de administración que un PC doméstico no usa.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], "SrmSvc");
        yield return Svc("ext.svc.wec-host", "Host de cifrado de Windows",
            "Pone WEPHOSTSVC en manual.",
            "El cifrado se activa solo cuando una aplicación lo solicita.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "WEPHOSTSVC", disable: false);
        yield return Svc("ext.svc.management", "Servicio de administración de Windows",
            "Pone WManSvc en manual; la administración móvil arranca bajo demanda.",
            "Reduce procesos en equipos que no están gestionados por una empresa.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], "WManSvc", disable: false);
        yield return Svc("ext.svc.app-management", "Administración de aplicaciones",
            "Pone AppMgmt en manual; solo se usa con directivas de instalación de dominio.",
            "Elimina un servicio heredado en equipos fuera de dominio.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "AppMgmt", disable: false);
        yield return Svc("ext.svc.branch-cache", "Caché distribuida BranchCache",
            "Desactiva PeerDistSvc.",
            "Quita la caché de contenido entre equipos, inútil en una red doméstica.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], "PeerDistSvc");
        yield return Svc("ext.svc.parental-controls", "Controles parentales",
            "Desactiva WpcMonSvc.",
            "Ahorra recursos si no se usan cuentas infantiles supervisadas.",
            RiskLevel.Moderate, [TweakProfile.Performance], "WpcMonSvc");
        yield return Svc("ext.svc.device-setup", "Configuración de dispositivos",
            "Pone DsmSvc en manual; la configuración de hardware arranca bajo demanda.",
            "Reduce un proceso de fondo y la descarga de metadatos de dispositivos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], "DsmSvc", disable: false);
        yield return Svc("ext.svc.diagnostics-hub", "Recopilador de diagnóstico de Visual Studio",
            "Desactiva diagnosticshub.standardcollector.service.",
            "Solo afecta a la recogida de trazas de herramientas de desarrollo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "diagnosticshub.standardcollector.service");
        yield return Svc("ext.svc.rasman", "Administrador de conexiones remotas",
            "Pone RasMan en manual; las conexiones VPN arrancan el servicio cuando se usan.",
            "Quita un proceso de red residente en equipos sin VPN.",
            RiskLevel.Moderate, [TweakProfile.Performance], "RasMan", disable: false);

        // ── Tareas de mantenimiento y telemetría secundarias ──
        yield return Task("ext.task.aitagent", "Agente de experiencia de aplicaciones", TweakCategory.BackgroundProcesses,
            "Desactiva AitAgent, el agente de inventario de experiencia de aplicaciones.",
            "Menos análisis de programas en segundo plano.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Application Experience\AitAgent");
        yield return Task("ext.task.startup-app-task", "Evaluación de aplicaciones de inicio", TweakCategory.StartupOptimization,
            "Desactiva StartupAppTask, que evalúa aplicaciones de arranque para telemetría.",
            "Evita trabajo de inventario en cada inicio de sesión.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Application Experience\StartupAppTask");
        yield return Task("ext.task.file-history", "Mantenimiento del Historial de archivos", TweakCategory.SystemMaintenance,
            "Desactiva la tarea de mantenimiento de File History.",
            "Evita copias de seguridad periódicas si no usas Historial de archivos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\FileHistory\File History (maintenance mode)");
        yield return Task("ext.task.mno-parser", "Análisis de operadores móviles", TweakCategory.BackgroundProcesses,
            "Desactiva MNOMetadataParser, que descarga metadatos de operadores móviles.",
            "Sin descargas de perfiles de banda ancha móvil en equipos sin módem.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Mobile Broadband Accounts\MNO Metadata Parser");
        yield return Task("ext.task.disk-footprint", "Diagnóstico de huella de disco", TweakCategory.SystemMaintenance,
            "Desactiva DiskFootprint Diagnostics.",
            "Reduce sondeos periódicos de espacio y archivos temporales.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\DiskFootprint\Diagnostics");
        yield return Task("ext.task.storage-sense", "Sensor de almacenamiento programado", TweakCategory.DiskOptimization,
            "Desactiva la ejecución programada de StorageSense.",
            "Evita análisis y limpiezas automáticas que compiten con el uso normal.",
            RiskLevel.Moderate, [TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\DiskFootprint\StorageSense");
        yield return Task("ext.task.location-notifications", "Notificaciones de ubicación", TweakCategory.Privacy,
            "Desactiva Location Notifications.",
            "Sin avisos ni comprobaciones de servicios de localización.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Location\Notifications");
        yield return Task("ext.task.maps-toast", "Avisos de Mapas", TweakCategory.BackgroundProcesses,
            "Desactiva MapsToastTask.",
            "La aplicación Mapas deja de mostrar avisos en segundo plano.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Maps\MapsToastTask");
        yield return Task("ext.task.maps-update", "Actualización de mapas sin conexión", TweakCategory.BackgroundProcesses,
            "Desactiva MapsUpdateTask, que descarga mapas regionales.",
            "Evita descargas de varios cientos de MB.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Maps\MapsUpdateTask");
        yield return Task("ext.task.media-sharing", "Actualización de biblioteca multimedia", TweakCategory.BackgroundProcesses,
            "Desactiva UpdateLibrary del uso compartido multimedia.",
            "Evita escaneos de la biblioteca para compartir por red.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Windows Media Sharing\UpdateLibrary");
        yield return Task("ext.task.settingsync-network", "Sincronización ante cambio de red", TweakCategory.BackgroundProcesses,
            "Desactiva NetworkStateChangeTask de SettingSync.",
            "Evita intentos de sincronización cada vez que cambia la red.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\SettingSync\NetworkStateChangeTask");
        yield return Task("ext.task.speech-download", "Descarga de modelos de voz", TweakCategory.BackgroundProcesses,
            "Desactiva SpeechModelDownloadTask.",
            "Sin descargas de paquetes de voz en segundo plano.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Speech\SpeechModelDownloadTask");

        // ── Seguridad: endurecimiento sin desactivar protecciones ──
        yield return RegDword("ext.sec.runasppl", "Protección de proceso de LSA", TweakCategory.Security,
            "Activa RunAsPPL para que LSA se ejecute como proceso protegido.",
            "Dificulta el volcado de credenciales desde el sistema.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance], Lsa, "RunAsPPL", 1, restart: true);
        yield return RegDword("ext.sec.blank-passwords", "Bloquear cuentas sin contraseña", TweakCategory.Security,
            "Pone LimitBlankPasswordUse en 1.",
            "Las cuentas locales vacías no pueden iniciar sesión por red.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], Lsa, "LimitBlankPasswordUse", 1);
        yield return RegDword("ext.sec.anonymous", "Restringir sesiones anónimas", TweakCategory.Security,
            "Pone RestrictAnonymous en 1.",
            "Reduce la enumeración anónima de recursos y cuentas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], Lsa, "RestrictAnonymous", 1);
        yield return RegDword("ext.sec.anonymous-sam", "SAM no accesible de forma anónima", TweakCategory.Security,
            "Pone RestrictAnonymousSAM en 1.",
            "Los usuarios anónimos no pueden listar cuentas locales.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], Lsa, "RestrictAnonymousSAM", 1);
        yield return RegDword("ext.sec.ntlm-client", "NTLM mínimo del cliente", TweakCategory.Security,
            "Exige cifrado NTLM de 128 bits en el cliente.",
            "Impide autenticaciones NTLM débiles hacia servidores antiguos.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance], Msv, "NTLMMinClientSec", 537395200);
        yield return RegDword("ext.sec.ntlm-server", "NTLM mínimo del servidor", TweakCategory.Security,
            "Exige cifrado NTLM de 128 bits en el servidor.",
            "Rechaza clientes que negocian sesiones NTLM débiles.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance], Msv, "NTLMMinServerSec", 537395200);
        yield return RegDword("ext.sec.smb-client-signing", "Firma SMB obligatoria en el cliente", TweakCategory.Security,
            "Pone RequireSecuritySignature en 1 para LanmanWorkstation.",
            "Evita ataques de intermediario en recursos compartidos.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\LanmanWorkstation\Parameters", "RequireSecuritySignature", 1, restart: true);
        yield return RegDword("ext.sec.autoplay-nonvolume", "Sin reproducción automática de contenido", TweakCategory.Security,
            "Pone NoAutoplayfornonVolume en 1.",
            "Bloquea la ejecución automática de contenido al insertar medios.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            ExplorerPolicy, "NoAutoplayfornonVolume", 1);
        yield return RegDword("ext.sec.ps-script-logging", "Registro de bloques de PowerShell", TweakCategory.Security,
            "Activa EnableScriptBlockLogging.",
            "Registra el código ejecutado para poder auditar incidentes.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\PowerShell\ScriptBlockLogging", "EnableScriptBlockLogging", 1);
        yield return RegDword("ext.sec.filter-admin", "UAC para la cuenta Administrador integrada", TweakCategory.Security,
            "Pone FilterAdministratorToken en 1.",
            "La cuenta de Administrador integrada también pasa por UAC.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance], PoliciesSystem, "FilterAdministratorToken", 1, restart: true);
        yield return RegDword("ext.sec.secure-desktop", "Escritorio seguro para UAC", TweakCategory.Security,
            "Pone PromptOnSecureDesktop en 1.",
            "El aviso de UAC no puede ser manipulado por otras ventanas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], PoliciesSystem, "PromptOnSecureDesktop", 1);

        // ── Escritorio y entrada ──
        yield return RegDword("ext.desk.listview-shadow", "Sin sombras en iconos del escritorio", TweakCategory.DesktopOptimization,
            "Desactiva ListviewShadow en los efectos visuales.",
            "Menos trabajo de composición al dibujar iconos.",
            RiskLevel.Safe, [TweakProfile.Performance], @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "ListviewShadow", 0);
        yield return RegDword("ext.desk.combo-animation", "Sin animación al desplegar menús", TweakCategory.DesktopOptimization,
            "Desactiva ComboBoxAnimation.",
            "Los menús se dibujan sin transición y responden antes.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance], @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\VisualEffects", "ComboBoxAnimation", 0);
        yield return RegDword("ext.desk.taskbar-preview-delay", "Vistas previas de la barra de tareas con retardo", TweakCategory.DesktopOptimization,
            "Sube ExtendedUIHoverTime a 10 segundos para que las miniaturas no aparezcan al pasar el ratón.",
            "Evita componer miniaturas cada vez que el cursor cruza la barra de tareas.",
            RiskLevel.Low, [TweakProfile.Performance], @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ExtendedUIHoverTime", 10000, currentUser: true);
        yield return RegString("ext.input.snap-off", "Sin saltar al botón predeterminado", TweakCategory.MouseOptimization,
            "Pone SnapToDefaultButton en 0.",
            "El cursor no se desplaza solo al botón activo de un diálogo.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], @"Control Panel\Mouse", "SnapToDefaultButton", "0", currentUser: true);
        yield return RegString("ext.input.mouse-beep-off", "Sin pitido del ratón", TweakCategory.MouseOptimization,
            "Pone Beep en No para el ratón.",
            "Elimina el sonido del sistema en eventos de puntero compatibles.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], @"Control Panel\Mouse", "Beep", "No", currentUser: true);
        yield return RegString("ext.input.hover-time", "Retardo de selección por puntero", TweakCategory.MouseOptimization,
            "Baja MouseHoverTime a 100 ms.",
            "Los elementos que se activan al pasar el ratón responden antes.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], @"Control Panel\Mouse", "MouseHoverTime", "100", currentUser: true);

        // ── Energía y audio adicionales ──
        yield return Pwr("ext.power.video-quality-bias", "Sesgo de calidad de vídeo", TweakCategory.PowerManagement,
            "Pone el sesgo de reproducción de vídeo en calidad, no en ahorro.",
            "Evita que la reproducción reduzca calidad para consumir menos.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Performance], new Guid("7516b95f-f776-4464-8c53-06167f40cc99"),
            new Guid("10778347-1370-4ee0-8bbd-33bdacea9c5f"), 0, 0, "Sesgo de calidad de vídeo");
        yield return Pwr("ext.power.slideshow-paused", "Fondo de diapositivas en pausa", TweakCategory.DesktopOptimization,
            "Pausa la presentación de diapositivas del escritorio.",
            "Evita decodificar imágenes nuevas cada cierto tiempo.",
            RiskLevel.Safe, [TweakProfile.Gaming, TweakProfile.Performance], PowerIds.SubVideo,
            new Guid("0d7dbae2-4294-402a-ba8e-26777e8488cd"), 1, 1, "Presentación de diapositivas");
        yield return RegString("ext.audio.pro-scheduling", "Audio profesional con planificación alta", TweakCategory.AudioOptimization,
            "Pone Scheduling Category en High para el perfil Pro Audio.",
            "Reduce la latencia de búfer en estaciones de audio digital.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Pro Audio", "Scheduling Category", "High");
        yield return RegDword("ext.audio.pro-priority", "Prioridad del perfil Pro Audio", TweakCategory.AudioOptimization,
            "Sube Priority del perfil Pro Audio a 8.",
            "El hilo de audio profesional gana prioridad frente a procesos normales.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Pro Audio", "Priority", 8);

        // ── Arranque y red ──
        yield return RegDword("ext.startup.autologon-restart", "Sin inicio de sesión automático tras reinicio", TweakCategory.StartupOptimization,
            "Pone DisableAutomaticRestartSignOn en 1.",
            "Tras una actualización hay que iniciar sesión de forma manual.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], PoliciesSystem, "DisableAutomaticRestartSignOn", 1);
        yield return RegDword("ext.startup.onedrive-ngsc", "OneDrive fuera del arranque", TweakCategory.StartupOptimization,
            "Aplica DisableFileSyncNGSC desde la directiva de OneDrive.",
            "OneDrive deja de cargarse al iniciar sesión.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\OneDrive", "DisableFileSyncNGSC", 1);
        yield return RegDword("ext.net.connect-retries", "Reintentos de conexión TCP reducidos", TweakCategory.NetworkOptimization,
            "Pone TcpMaxConnectRetransmissions en 2.",
            "Un servidor que no responde se descarta antes, sin esperas de 20 segundos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Tcpip\Parameters", "TcpMaxConnectRetransmissions", 2, restart: true);

        // ── Mantenimiento del Explorador ──
        yield return RegDword("ext.maint.no-low-disk", "Sin avisos de poco espacio", TweakCategory.SystemMaintenance,
            "Pone NoLowDiskSpaceChecks en 1.",
            "Windows deja de mostrar el globo de poco espacio en disco.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoLowDiskSpaceChecks", 1);
        yield return RegDword("ext.maint.no-resolve-track", "Sin seguimiento de accesos directos", TweakCategory.SystemMaintenance,
            "Pone NoResolveTrack en 1.",
            "El Explorador no sigue el rastro de accesos directos movidos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoResolveTrack", 1);
        yield return RegDword("ext.maint.no-resolve-search", "Sin búsqueda al resolver accesos directos", TweakCategory.SystemMaintenance,
            "Pone NoResolveSearch en 1.",
            "Evita búsquedas de disco al abrir un acceso directo roto.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "NoResolveSearch", 1);
        yield return RegDword("ext.maint.ignore-link-info", "No usar información de vínculos", TweakCategory.SystemMaintenance,
            "Pone LinkResolveIgnoreLinkInfo en 1.",
            "El Explorador no consulta metadatos de vínculos al resolver accesos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ExplorerPolicy, "LinkResolveIgnoreLinkInfo", 1);

        // ── Almacenamiento ──
        yield return RegDword("ext.storage.mft-zone", "Zona MFT ampliada", TweakCategory.DiskOptimization,
            "Pone NtfsMftZoneReservation en 2.",
            "Reserva más espacio para la tabla maestra de archivos en volúmenes con muchos archivos.",
            RiskLevel.Low, [TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Control\FileSystem", "NtfsMftZoneReservation", 2, restart: true);
        yield return RegDword("ext.storage.disk-timeout", "Tiempo de espera de disco ampliado", TweakCategory.DiskOptimization,
            "Pone TimeOutValue en 60 segundos para el servicio Disk.",
            "Da margen a discos externos lentos antes de marcarlos como desconectados.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Services\Disk", "TimeOutValue", 60, restart: true);
        yield return RegDword("ext.storage.boot-trace", "Sin traza de arranque", TweakCategory.DiskOptimization,
            "Pone EnableBootTrace en 0.",
            "Evita registrar trazas de arranque que añaden escrituras.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SYSTEM\CurrentControlSet\Control\Session Manager\Memory Management\PrefetchParameters", "EnableBootTrace", 0);
    }
}
