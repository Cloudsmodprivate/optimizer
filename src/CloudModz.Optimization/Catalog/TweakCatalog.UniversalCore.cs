using CloudModz.Core.Models;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    /// <summary>
    /// Ampliación universal I: servicios prescindibles, tareas programadas de telemetría,
    /// permisos de aplicaciones y contenido patrocinado. Todo es reversible valor a valor.
    /// </summary>
    private static IEnumerable<TweakDefinition> UniversalCoreExpansion()
    {
        // ── Servicios que no hacen falta para jugar, trabajar ni actualizar Windows ──
        yield return Svc("ext.svc.wmp-network", "Servicio de uso compartido multimedia",
            "Detiene WMPNetworkSvc, que comparte bibliotecas con otros equipos de la red.", "Libera memoria y sockets que nadie usa en un equipo doméstico.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "WMPNetworkSvc");
        yield return Svc("ext.svc.remote-access", "Acceso remoto heredado",
            "Desactiva RemoteAccess, encargado del enrutamiento y del acceso telefónico.", "Elimina un servicio de red antiguo que amplía la superficie expuesta.",
            RiskLevel.Moderate, [TweakProfile.Performance], "RemoteAccess");
        yield return Svc("ext.svc.ics", "Uso compartido de conexión a Internet",
            "Desactiva SharedAccess, el servicio que permite crear un punto de acceso desde el PC.", "Ahorra recursos en equipos conectados por cable; desactívalo solo si no compartes Internet.",
            RiskLevel.Moderate, [TweakProfile.Performance], "SharedAccess");
        yield return Svc("ext.svc.ssdp", "Descubrimiento SSDP",
            "Detiene SSDPSRV, que anuncia y descubre dispositivos UPnP en la red local.", "Reduce tráfico de difusión y procesos en segundo plano.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "SSDPSRV");
        yield return Svc("ext.svc.upnp", "Host de dispositivos UPnP",
            "Detiene upnphost, que permite a otros equipos controlar dispositivos de este PC.", "Cierra un servicio de red que casi ningún usuario necesita.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "upnphost");
        yield return Svc("ext.svc.trkwks", "Seguimiento de vínculos distribuidos",
            "Detiene TrkWks, que mantiene el seguimiento de accesos directos y archivos movidos.", "Evita trabajo de indexación innecesario en discos grandes.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "TrkWks");
        yield return Svc("ext.svc.tapi", "Telefonía TAPI",
            "Pone TapiSrv en manual: solo arranca si una aplicación de telefonía lo pide.", "Quita un proceso residente sin romper marcadotes modernos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "TapiSrv", disable: false);
        yield return Svc("ext.svc.w32time", "Sincronización horaria bajo demanda",
            "Pone W32Time en manual para que arranque cuando el Programador de tareas sincronice la hora.", "Recupera un proceso permanente sin perder la sincronización periódica.",
            RiskLevel.Moderate, [TweakProfile.Performance], "W32Time", disable: false);
        yield return Svc("ext.svc.themes", "Servicio de temas visuales",
            "Desactiva Themes: la interfaz pasa al estilo clásico sin composición de temas.", "Ahorra memoria gráfica en equipos extremadamente lentos; cambia la apariencia.",
            RiskLevel.High, [], "Themes");
        yield return Svc("ext.svc.font-cache", "Caché de fuentes bajo demanda",
            "Pone FontCache en manual en lugar de arrancar siempre al inicio.", "Reduce el arranque; la primera apertura de una fuente puede tardar algo más.",
            RiskLevel.Moderate, [TweakProfile.Performance], "FontCache", disable: false);
        yield return Svc("ext.svc.lmhosts", "Resolución NetBIOS lmhosts",
            "Desactiva lmhosts, usado para resolver nombres NetBIOS antiguos.", "Elimina una dependencia heredada que la mayoría de redes no utiliza.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "lmhosts");
        yield return Svc("ext.svc.dps", "Directivas de diagnóstico",
            "Pone DPS en manual: los solucionadores de problemas lo arrancan cuando se usan.", "Quita un servicio residente que solo hace trabajo de diagnóstico.",
            RiskLevel.Moderate, [TweakProfile.Performance], "DPS", disable: false);
        yield return Svc("ext.svc.wdi-system", "Host de diagnóstico de Windows",
            "Pone WdiSystemHost en manual, dependiente de los solucionadores de problemas.", "Reduce procesos en segundo plano sin desactivar el diagnóstico bajo demanda.",
            RiskLevel.Moderate, [TweakProfile.Performance], "WdiSystemHost", disable: false);
        yield return Svc("ext.svc.xbox-net-api", "Red de Xbox Live",
            "Desactiva XboxNetApiSvc; los juegos de Store que usan multijugador de Xbox dejan de conectarse.", "Ahorra un servicio de red en equipos que no usan Xbox Live.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance], "XboxNetApiSvc");
        yield return Svc("ext.svc.dmwappush", "Aprovisionamiento WAP de dispositivos",
            "Desactiva dmwappushservice, usado por la administración de dispositivos móviles empresarial.", "Quita un canal de aprovisionamiento que un PC doméstico no necesita.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "dmwappushservice");
        yield return Svc("ext.svc.license-manager", "Administrador de licencias de Store",
            "Desactiva LicenseManager; las aplicaciones de Microsoft Store pueden dejar de validar licencias.", "Solo tiene sentido en equipos sin aplicaciones de Store.",
            RiskLevel.High, [], "LicenseManager");
        yield return Svc("ext.svc.xbox-gip", "Accesorios de Xbox",
            "Desactiva XboxGipSvc, que gestiona mandos y accesorios Xbox en Windows.", "Solo si no usas mandos Xbox ni accesorios de juego.",
            RiskLevel.High, [], "XboxGipSvc");
        yield return Svc("ext.svc.imaging", "Adquisición de imágenes",
            "Desactiva stisvc, necesario para escáneres y algunas cámaras.", "Elimina un proceso residente en equipos sin escáner.",
            RiskLevel.Moderate, [TweakProfile.Performance], "stisvc");
        yield return Svc("ext.svc.shell-hardware", "Detección de hardware del Explorador",
            "Desactiva ShellHWDetection, que notifica la conexión de dispositivos extraíbles.", "Ahorra procesos, pero puede impedir que aparezcan unidades USB automáticamente.",
            RiskLevel.High, [], "ShellHWDetection");

        // ── Tareas programadas: telemetría y mantenimiento no esencial ──
        yield return Task("ext.task.compat-appraiser", "Evaluador de compatibilidad de Windows",
            TweakCategory.BackgroundProcesses,
            "Desactiva el escaneo periódico de compatibilidad de aplicaciones y controladores.",
            "Evita lecturas masivas de disco y CPU que retrasan el arranque.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Application Experience\Microsoft Compatibility Appraiser");
        yield return Task("ext.task.program-data-updater", "Actualizador de datos de programas",
            TweakCategory.BackgroundProcesses,
            "Desactiva el inventario periódico de programas instalados para telemetría.",
            "Reduce trabajo de disco en segundo plano sin afectar a actualizaciones.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Application Experience\ProgramDataUpdater");
        yield return Task("ext.task.ceip-consolidator", "Consolidación de datos CEIP",
            TweakCategory.Privacy,
            "Desactiva la recopilación del Programa de mejora de la experiencia del cliente.",
            "Menos datos enviados y menos trabajo al cerrar sesión.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Customer Experience Improvement Program\Consolidator");
        yield return Task("ext.task.feedback-dmclient", "Cliente de opinión y comentarios",
            TweakCategory.Privacy,
            "Desactiva DmClient, que pregunta y envía comentarios periódicamente.",
            "Elimina interrupciones y tráfico de telemetría.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Feedback\Siuf\DmClient");
        yield return Task("ext.task.feedback-scenario", "Descarga de escenarios de opinión",
            TweakCategory.Privacy,
            "Desactiva DmClientOnScenarioDownload, que descarga encuestas y escenarios.",
            "Sin descargas silenciosas de contenido de opinión.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Feedback\Siuf\DmClientOnScenarioDownload");
        yield return Task("ext.task.disk-diagnostic", "Recopilación de diagnóstico de disco",
            TweakCategory.SystemMaintenance,
            "Desactiva Microsoft-Windows-DiskDiagnosticDataCollector.",
            "Evita sondeos de S.M.A.R.T. que despiertan discos en reposo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\DiskDiagnostic\Microsoft-Windows-DiskDiagnosticDataCollector");
        yield return Task("ext.task.winsat", "Evaluación WinSAT",
            TweakCategory.SystemMaintenance,
            "Desactiva la evaluación periódica de la puntuación de experiencia de Windows.",
            "Quita una prueba sintética que consume CPU y disco sin beneficio diario.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Maintenance\WinSAT");
        yield return Task("ext.task.wer-queue", "Cola de informes de errores",
            TweakCategory.SystemMaintenance,
            "Desactiva QueueReporting, que empaqueta y envía volcados de errores.",
            "Evita subidas y trabajo de disco tras un fallo de aplicación.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\Windows Error Reporting\QueueReporting");
        yield return Task("ext.task.autochk-proxy", "Proxy de comprobación de disco",
            TweakCategory.SystemMaintenance,
            "Desactiva Autochk Proxy, la notificación proactiva de fallos de disco.",
            "Reduce procesos de fondo; revisa los discos manualmente cuando haga falta.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"\Microsoft\Windows\Autochk\Proxy");
        yield return Task("ext.task.power-efficiency", "Análisis de eficiencia energética",
            TweakCategory.PowerManagement,
            "Desactiva AnalyzeSystem, que genera informes de consumo periódicos.",
            "Ahorra CPU y disco en equipos que no revisan esos informes.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Power Efficiency Diagnostics\AnalyzeSystem");
        yield return Task("ext.task.ds-cleanup", "Limpieza de servicios de datos",
            TweakCategory.SystemMaintenance,
            "Desactiva DsSvcCleanup, limpieza de cachés de servicios de datos.",
            "Evita picos de E/S programados que no aportan al usuario.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\ApplicationData\DsSvcCleanup");
        yield return Task("ext.task.sqm", "Tareas SQM de inventario",
            TweakCategory.Privacy,
            "Desactiva Sqm-Tasks, que recopila métricas de uso del sistema.",
            "Menos telemetría y menos lecturas de registro.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"\Microsoft\Windows\PI\Sqm-Tasks");
        yield return Task("ext.task.settingsync-upload", "Subida de sincronización de ajustes",
            TweakCategory.BackgroundProcesses,
            "Desactiva BackgroundUploadTask, que sincroniza ajustes con la nube.",
            "Evita tráfico y procesos de sincronización en equipos locales.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\SettingSync\BackgroundUploadTask");
        yield return Task("ext.task.sysmain-db", "Sincronización de base de datos de SysMain",
            TweakCategory.BackgroundProcesses,
            "Desactiva ResPriStaticDbSync, que mantiene la base de datos de prioridades de memoria.",
            "Reduce escritura constante en sistemas con poca RAM que ya no usan SysMain.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"\Microsoft\Windows\Sysmain\ResPriStaticDbSync");
        yield return Task("ext.task.sysmain-swap", "Evaluación de intercambio de SysMain",
            TweakCategory.BackgroundProcesses,
            "Desactiva WsSwapAssessmentTask, que analiza patrones de intercambio de memoria.",
            "Menos análisis en segundo plano; útil en equipos con SSD y RAM suficiente.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"\Microsoft\Windows\Sysmain\WsSwapAssessmentTask");
        yield return Task("ext.task.storage-tiers", "Inicialización de niveles de almacenamiento",
            TweakCategory.SystemMaintenance,
            "Desactiva la inicialización periódica de Storage Tiers Management.",
            "Evita comprobaciones de almacenamiento por capas que no se usan en un PC doméstico.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Storage Tiers Management\Storage Tiers Management Initialization");
        yield return Task("ext.task.cloud-experience", "Host de experiencia en la nube",
            TweakCategory.BackgroundProcesses,
            "Desactiva CreateObjectTask del host de experiencia en la nube.",
            "Reduce el trabajo de promociones y configuración en la nube al iniciar sesión.",
            RiskLevel.Moderate, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\CloudExperienceHost\CreateObjectTask");

        // ── Permisos de aplicaciones: denegación explícita por directiva ──
        yield return RegDword("ext.priv.contacts", "Aplicaciones sin acceso a contactos", TweakCategory.Privacy,
            "Fuerza la denegación para que ninguna aplicación de la Tienda lea tus contactos.",
            "Los contactos dejan de estar expuestos a aplicaciones de terceros.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessContacts", 2);
        yield return RegDword("ext.priv.calendar", "Aplicaciones sin acceso al calendario", TweakCategory.Privacy,
            "Deniega por directiva el acceso de aplicaciones al calendario.",
            "Evita que apps de terceros lean citas y recordatorios.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessCalendar", 2);
        yield return RegDword("ext.priv.call-history", "Aplicaciones sin acceso al historial de llamadas", TweakCategory.Privacy,
            "Deniega el acceso de aplicaciones al historial de llamadas.",
            "Cierra una fuente de datos personales que casi ninguna app necesita.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessCallHistory", 2);
        yield return RegDword("ext.priv.messaging", "Aplicaciones sin acceso a mensajes", TweakCategory.Privacy,
            "Deniega el acceso de aplicaciones a mensajes y chat del sistema.",
            "Reduce la superficie de exposición de conversaciones.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessMessaging", 2);
        yield return RegDword("ext.priv.radios", "Aplicaciones sin control de radios", TweakCategory.Privacy,
            "Deniega que las aplicaciones enciendan o apaguen Wi-Fi y Bluetooth.",
            "Impide cambios de conectividad no solicitados.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessRadios", 2);
        yield return RegDword("ext.priv.account-info", "Aplicaciones sin datos de cuenta", TweakCategory.Privacy,
            "Deniega el acceso de aplicaciones al nombre, imagen y correo de la cuenta.",
            "Reduce la identificación cruzada entre aplicaciones.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessAccountInfo", 2);
        yield return RegDword("ext.priv.documents", "Aplicaciones sin acceso a Documentos", TweakCategory.Privacy,
            "Deniega el acceso directo a la biblioteca Documentos.",
            "Los archivos personales dejan de estar accesibles para apps sin permiso explícito.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessDocumentsLibrary", 2);
        yield return RegDword("ext.priv.pictures", "Aplicaciones sin acceso a Imágenes", TweakCategory.Privacy,
            "Deniega el acceso directo a la biblioteca Imágenes.",
            "Protege fotos personales frente a aplicaciones de terceros.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessPicturesLibrary", 2);
        yield return RegDword("ext.priv.videos", "Aplicaciones sin acceso a Vídeos", TweakCategory.Privacy,
            "Deniega el acceso directo a la biblioteca Vídeos.",
            "Evita lecturas masivas de archivos multimedia por apps no confiables.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessVideosLibrary", 2);
        yield return RegDword("ext.priv.filesystem", "Aplicaciones sin acceso a todo el sistema de archivos", TweakCategory.Privacy,
            "Deniega el acceso amplio al sistema de archivos; cada app debe pedir permiso.",
            "Es la barrera más fuerte contra aplicaciones que leen carpetas ajenas.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessBroadFileSystemAccess", 2);
        yield return RegDword("ext.priv.notifications", "Aplicaciones sin acceso a notificaciones", TweakCategory.Privacy,
            "Deniega que las aplicaciones lean el historial de notificaciones del sistema.",
            "Evita que apps extraigan contenido de avisos de otras aplicaciones.",
            RiskLevel.Moderate, [TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessNotifications", 2);
        yield return RegDword("ext.priv.diagnostics", "Aplicaciones sin diagnóstico ajeno", TweakCategory.Privacy,
            "Deniega el acceso de aplicaciones a información de diagnóstico de otras apps.",
            "Impide inventarios cruzados de software instalado.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsGetDiagnosticInfo", 2);
        yield return RegDword("ext.priv.trusted-devices", "Aplicaciones sin acceso a dispositivos de confianza", TweakCategory.Privacy,
            "Deniega la consulta del historial de dispositivos vinculados a la cuenta.",
            "Reduce la huella de identidad entre dispositivos.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\AppPrivacy", "LetAppsAccessTrustedDevices", 2);

        // ── Contenido patrocinado y sugerencias del sistema ──
        yield return RegDword("ext.debloat.soft-landing", "Sin soft landing de Windows", TweakCategory.WindowsDebloat,
            "Desactiva la pantalla de bienvenida promocional que Windows muestra tras una actualización.",
            "El sistema vuelve al escritorio sin anuncios de funciones.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableSoftLanding", 1);
        yield return RegDword("ext.debloat.cloud-optimized", "Sin contenido optimizado en la nube", TweakCategory.WindowsDebloat,
            "Impide que Windows descargue contenido de la nube para menús y sugerencias.",
            "Menos tráfico y menos latencia al abrir el menú Inicio.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableCloudOptimizedContent", 1);
        yield return RegDword("ext.debloat.cloud-account", "Sin estado de cuenta en la nube", TweakCategory.WindowsDebloat,
            "Desactiva el contenido que depende del estado de la cuenta Microsoft.",
            "El sistema deja de promocionar servicios vinculados a la cuenta.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableConsumerAccountStateContent", 1);
        yield return RegDword("ext.debloat.third-party-suggestions", "Sin sugerencias de terceros", TweakCategory.WindowsDebloat,
            "Impide sugerencias de aplicaciones de terceros en el menú Inicio.",
            "Menos promociones y menos descargas silenciosas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableThirdPartySuggestions", 1);
        yield return RegDword("ext.debloat.spotlight-features", "Sin características de Spotlight", TweakCategory.WindowsDebloat,
            "Desactiva las sugerencias y trucos de Windows Spotlight.",
            "Elimina globos y recomendaciones que interrumpen el trabajo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsSpotlightFeatures", 1);
        yield return RegDword("ext.debloat.spotlight-desktop", "Fondo de escritorio sin Spotlight", TweakCategory.WindowsDebloat,
            "Impide que Spotlight cambie el fondo con imágenes de Bing.",
            "Mantiene tu fondo visible y evita descargas periódicas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableSpotlightCollectionOnDesktop", 1);
        yield return RegDword("ext.debloat.sync-notifications", "Sin notificaciones de sincronización", TweakCategory.WindowsDebloat,
            "Oculta los avisos del Explorador sobre sincronización de OneDrive.",
            "Menos globos y menos distracciones en el día a día.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSyncProviderNotifications", 0, currentUser: true);
        yield return RegDword("ext.debloat.start-account", "Sin avisos de cuenta en Inicio", TweakCategory.WindowsDebloat,
            "Desactiva Start_AccountNotifications, los distintivos de la cuenta en el menú Inicio.",
            "Elimina la promoción permanente de servicios de la cuenta.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "Start_AccountNotifications", 0, currentUser: true);
        yield return RegDword("ext.debloat.search-suggestions", "Sin sugerencias en el cuadro de búsqueda", TweakCategory.WindowsDebloat,
            "Directiva DisableSearchBoxSuggestions: la búsqueda no muestra sugerencias en línea.",
            "Búsquedas locales más rápidas y menos peticiones de red.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1);
        yield return RegDword("ext.debloat.store-autodownload", "Tienda sin actualizaciones automáticas", TweakCategory.WindowsDebloat,
            "Pone AutoDownload en 2: las apps de Store no se actualizan solas.",
            "Evita descargas y escrituras en plena partida; actualiza a mano cuando quieras.",
            RiskLevel.Moderate, [TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload", 2);
        yield return RegDword("ext.debloat.recommended-section", "Sin sección Recomendado en Inicio", TweakCategory.WindowsDebloat,
            "Oculta la sección de recomendaciones del menú Inicio en Windows 11 reciente.",
            "Recupera espacio visual y elimina contenido patrocinado.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\Explorer", "HideRecommendedSection", 1,
            requirements: [CompatibilityRequirement.MinBuild(22621)]);
    }
}
