using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private const string ExplorerAdvancedKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string ConsentStoreKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

    private static IEnumerable<TweakDefinition> PrivacyExpansion()
    {
        yield return TweakBuilder.Create("priv.camera-access", "Cámara bloqueada para las aplicaciones", TweakCategory.Privacy)
            .Why("Impide que cualquier aplicación use la cámara sin que tú la actives.")
            .About("Pone el acceso a la cámara en Denegado para todas las aplicaciones. Puedes revertirlo cuando la necesites.")
            .WithRisk(RiskLevel.Moderate)
            .Hkcu(ConsentStoreKey + @"\webcam", "Value", RegistryValueKind.String, "Deny")
            .Build();

        yield return TweakBuilder.Create("priv.microphone-access", "Micrófono bloqueado para las aplicaciones", TweakCategory.Privacy)
            .Why("Evita escuchas no deseadas por parte de aplicaciones.")
            .About("Pone el acceso al micrófono en Denegado. Las llamadas dejarán de funcionar hasta revertirlo.")
            .WithRisk(RiskLevel.Moderate)
            .Hkcu(ConsentStoreKey + @"\microphone", "Value", RegistryValueKind.String, "Deny")
            .Build();

        yield return TweakBuilder.Create("priv.location-policy", "Ubicación desactivada por directiva", TweakCategory.Privacy)
            .Why("Windows deja de consultar la ubicación del equipo.")
            .About("DisableLocation desactiva el servicio de ubicación para todas las aplicaciones.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation", 1)
            .Build();

        yield return TweakBuilder.Create("priv.typing-personalization", "Personalización de escritura desactivada", TweakCategory.Privacy)
            .Why("Deja de enviarse tu historial de escritura para mejorar sugerencias.")
            .About("La clave TIPC, valor Enabled en 0, desactiva la recopilación de datos de escritura y voz.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Input\TIPC", "Enabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.error-reporting-consent", "Informes de error desactivados", TweakCategory.Privacy)
            .Why("Windows deja de recopilar y enviar datos de fallos.")
            .About("Desactiva el consentimiento de Windows Error Reporting en el perfil del usuario.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\Windows Error Reporting", "Disabled", 1)
            .Build();

        yield return TweakBuilder.Create("priv.search-history", "Historial de búsquedas desactivado", TweakCategory.Privacy)
            .Why("La búsqueda deja de guardar lo que has escrito.")
            .About("HistoryViewEnabled en 0 borra el historial de la vista de búsqueda y deja de registrarlo.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Search", "HistoryViewEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.start-app-tracking", "Seguimiento de aplicaciones del menú Inicio desactivado", TweakCategory.Privacy)
            .Why("El menú Inicio deja de registrar las aplicaciones que abres.")
            .About("Start_TrackProgs en 0 desactiva el seguimiento de programas usados.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(ExplorerAdvancedKey, "Start_TrackProgs", 0)
            .Build();

        yield return TweakBuilder.Create("priv.settings-sync-off", "Sincronización de ajustes desactivada", TweakCategory.Privacy)
            .Why("Tus preferencias dejan de subirse a la nube de Microsoft.")
            .About("DisableSettingSync en 2 desactiva la sincronización de ajustes y temas entre equipos.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\SettingSync", "DisableSettingSync", 2)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\SettingSync", "DisableSettingSyncUserOverride", 1)
            .Build();
    }

    private static IEnumerable<TweakDefinition> DebloatExpansion()
    {
        yield return TweakBuilder.Create("debloat.copilot", "Copilot desactivado", TweakCategory.WindowsDebloat)
            .Why("Quita el asistente de la barra de tareas y su consumo en segundo plano.")
            .About("TurnOffWindowsCopilot desactiva Copilot en Windows 11.")
            .WithRisk(RiskLevel.Safe)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(@"SOFTWARE\Policies\Microsoft\Windows\WindowsCopilot", "TurnOffWindowsCopilot", 1)
            .Build();

        yield return TweakBuilder.Create("debloat.news-interests", "Noticias e intereses desactivados", TweakCategory.WindowsDebloat)
            .Why("Elimina el panel de noticias que Windows descarga sin pedirlo.")
            .About("AllowNewsAndInterests en 0 desactiva el widget de noticias del sistema.")
            .WithRisk(RiskLevel.Safe)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)
            .Build();

        yield return TweakBuilder.Create("debloat.content-tips", "Sugerencias de Windows desactivadas", TweakCategory.WindowsDebloat)
            .Why("Detiene los avisos y consejos que Windows muestra de forma periódica.")
            .About("SubscribedContent-338389Enabled en 0 desactiva las sugerencias de obtención de contenido.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0)
            .Build();

        yield return TweakBuilder.Create("debloat.content-suggestions", "Sugerencias del sistema desactivadas", TweakCategory.WindowsDebloat)
            .Why("Windows deja de proponer aplicaciones y contenido en la configuración.")
            .About("SubscribedContent-338388Enabled en 0 desactiva las sugerencias dentro del sistema.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-338388Enabled", 0)
            .Build();

        yield return TweakBuilder.Create("debloat.search-highlights", "Destacados de búsqueda desactivados", TweakCategory.WindowsDebloat)
            .Why("El cuadro de búsqueda deja de mostrar contenido rotativo.")
            .About("IsDynamicSearchBoxEnabled en 0 quita los destacados y la rotación del cuadro de búsqueda.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\SearchSettings", "IsDynamicSearchBoxEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("debloat.consumer-features", "Experiencias del consumidor desactivadas", TweakCategory.WindowsDebloat)
            .Why("Windows deja de instalar aplicaciones y mostrar contenido promocional.")
            .About("DisableWindowsConsumerFeatures en 1 bloquea la instalación automática de aplicaciones sugeridas.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\CloudContent", "DisableWindowsConsumerFeatures", 1)
            .Build();

        yield return TweakBuilder.Create("debloat.store-auto-update", "Actualizaciones automáticas de la Tienda desactivadas", TweakCategory.WindowsDebloat)
            .Why("La Tienda deja de descargar aplicaciones en segundo plano por su cuenta.")
            .About("AutoDownload en 2 bloquea las actualizaciones automáticas de aplicaciones de la Tienda.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\WindowsStore", "AutoDownload", 2)
            .Build();

        yield return TweakBuilder.Create("debloat.delivery-optimization-policy", "Optimización de entrega solo en la red local", TweakCategory.WindowsDebloat)
            .Why("Limita el intercambio de actualizaciones a tu propia red.")
            .About("DODownloadMode en 1 permite compartir solo dentro de la red local, sin subir nada a internet.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\DeliveryOptimization", "DODownloadMode", 1)
            .Build();

        yield return TweakBuilder.Create("debloat.widgets-button", "Botón de widgets oculto", TweakCategory.WindowsDebloat)
            .Why("Quita de la barra de tareas el botón que carga el panel de widgets.")
            .About("TaskbarDa en 0 oculta el botón de widgets en Windows 11.")
            .WithRisk(RiskLevel.Safe)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(ExplorerAdvancedKey, "TaskbarDa", 0)
            .Build();

        yield return TweakBuilder.Create("debloat.chat-button", "Botón de chat oculto", TweakCategory.WindowsDebloat)
            .Why("Elimina un acceso directo que solo abre Teams de consumo.")
            .About("TaskbarMn en 0 oculta el botón de chat de la barra de tareas.")
            .WithRisk(RiskLevel.Safe)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(ExplorerAdvancedKey, "TaskbarMn", 0)
            .Build();

        yield return TweakBuilder.Create("debloat.start-recommendations-win11", "Vista previa de recomendaciones de Inicio desactivada", TweakCategory.WindowsDebloat)
            .Why("El menú Inicio deja de proponer aplicaciones y sitios que no has instalado.")
            .About("Start_IrisRecommendations en 0 desactiva las recomendaciones del menú Inicio en Windows 11 22H2 o superior.")
            .WithRisk(RiskLevel.Safe)
            .Requires(CompatibilityRequirement.MinBuild(22621))
            .DwordCurrentUser(ExplorerAdvancedKey, "Start_IrisRecommendations", 0)
            .Build();
    }

    private static IEnumerable<TweakDefinition> SecurityExpansion()
    {
        yield return TweakBuilder.Create("security.smartscreen-enforce", "SmartScreen activado por directiva", TweakCategory.Security)
            .Why("Refuerza el filtro de aplicaciones y descargas desconocidas.")
            .About("Fuerza SmartScreen aunque el usuario lo haya desactivado en la configuración.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 1)
            .Build();

        yield return TweakBuilder.Create("security.autorun-all-drives", "Autorun bloqueado en todas las unidades", TweakCategory.Security)
            .Why("Evita que se ejecute software automáticamente desde memorias USB o discos externos.")
            .About("NoDriveTypeAutoRun en 255 bloquea la ejecución automática en todo tipo de unidad.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoDriveTypeAutoRun", 255)
            .Build();

        yield return TweakBuilder.Create("security.rdp-off", "Escritorio remoto desactivado", TweakCategory.Security)
            .Why("Cierra el puerto de entrada remota, el objetivo habitual de ataques por fuerza bruta.")
            .About("fDenyTSConnections en 1 impide acceder al equipo por Escritorio remoto.")
            .WithRisk(RiskLevel.Low)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Terminal Server", "fDenyTSConnections", 1)
            .Build();

        yield return TweakBuilder.Create("security.defender-cloud", "Nivel de protección en la nube de Defender elevado", TweakCategory.Security)
            .Why("Defender consulta la nube de Microsoft con la máxima profundidad disponible.")
            .About("SpynetReporting en 2 activa la protección en la nube avanzada de Microsoft Defender.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows Defender", "SpynetReporting", 2)
            .Build();

        yield return TweakBuilder.Create("security.defender-pup", "Detección de software potencialmente no deseado", TweakCategory.Security)
            .Why("Defender detecta barras de herramientas y adware además de virus.")
            .About("MpEnablePus en 1 activa la detección de programas potencialmente no deseados.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows Defender\MpEngine", "MpEnablePus", 1)
            .Build();

        yield return TweakBuilder.Create("security.uac-strict", "UAC en modo estricto", TweakCategory.Security)
            .Why("Hace que todo cambio crítico exija confirmación y oscurezca el escritorio.")
            .About("ConsentPromptBehaviorAdmin en 2 y PromptOnSecureDesktop en 1 impiden aprobar elevaciones con un simple sí.")
            .WithRisk(RiskLevel.Moderate)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin", 2)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop", 1)
            .Build();

        yield return TweakBuilder.Create("security.lm-compat-level", "Autenticación LAN Manager reforzada", TweakCategory.Security)
            .Why("Elimina protocolos de autenticación antiguos y débiles.")
            .About("LmCompatibilityLevel en 5 obliga a usar solo autenticación NTLMv2.")
            .WithRisk(RiskLevel.Moderate)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Lsa", "LmCompatibilityLevel", 5)
            .Build();

        yield return TweakBuilder.Create("security.smb-signing", "Firma SMB obligatoria", TweakCategory.Security)
            .Why("Impide alterar el tráfico de archivos compartidos en la red local.")
            .About("RequireSecuritySignature en 1 exige firmar los paquetes SMB del servidor.")
            .WithRisk(RiskLevel.Moderate)
            .DwordMachine(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Parameters", "RequireSecuritySignature", 1)
            .Build();

        yield return TweakBuilder.Create("security.inactivity-lock", "Bloqueo por inactividad a los 15 minutos", TweakCategory.Security)
            .Why("Cierra la sesión visible si te alejas y evita accesos ajenos.")
            .About("InactivityTimeoutSecs a 900 obliga a bloquear la sesión tras quince minutos sin actividad.")
            .WithRisk(RiskLevel.Safe)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "InactivityTimeoutSecs", 900)
            .Build();
    }

    private static IEnumerable<TweakDefinition> SystemConfigurationExpansion()
    {
        yield return TweakBuilder.Create("sys.developer-mode", "Modo desarrollador activado", TweakCategory.AdvancedConfiguration)
            .Why("Permite instalar aplicaciones sin firmar y usar paquetes de prueba.")
            .About("AllowDevelopmentWithoutDevLicense en 1 activa el modo desarrollador.")
            .WithRisk(RiskLevel.Moderate)
            .DwordMachine(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AppModelUnlock", "AllowDevelopmentWithoutDevLicense", 1)
            .Build();

        yield return TweakBuilder.Create("sys.launch-to-this-pc", "Inicio abre en Este equipo", TweakCategory.SystemConfiguration)
            .Why("Ahorra un clic y muestra las unidades al abrir el explorador.")
            .About("LaunchTo en 1 hace que el Explorador abra en Este equipo.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(ExplorerAdvancedKey, "LaunchTo", 1)
            .Build();

        yield return TweakBuilder.Create("sys.num-lock-on-boot", "Bloq Num activado al arrancar", TweakCategory.SystemConfiguration)
            .Why("El teclado numérico funciona desde el primer segundo.")
            .About("InitialKeyboardIndicators en 2 activa Bloq Num al iniciar sesión.")
            .WithRisk(RiskLevel.Safe)
            .StringCurrentUser(@"Control Panel\Keyboard", "InitialKeyboardIndicators", "2")
            .Build();

        yield return TweakBuilder.Create("sys.taskbar-small-icons", "Iconos pequeños en la barra de tareas", TweakCategory.SystemConfiguration)
            .Why("Gana espacio horizontal en pantallas pequeñas.")
            .About("TaskbarSmallIcons en 1 reduce el tamaño de los iconos de la barra.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(ExplorerAdvancedKey, "TaskbarSmallIcons", 1)
            .Build();

        yield return TweakBuilder.Create("sys.taskbar-left", "Barra de tareas alineada a la izquierda", TweakCategory.SystemConfiguration)
            .Why("Mantiene los iconos siempre en el mismo sitio, sin saltos al añadirlos.")
            .About("TaskbarAl en 0 alinea la barra a la izquierda en Windows 11.")
            .WithRisk(RiskLevel.Safe)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordCurrentUser(ExplorerAdvancedKey, "TaskbarAl", 0)
            .Build();

        yield return TweakBuilder.Create("sys.taskview-button-off", "Botón Vista de tareas oculto", TweakCategory.SystemConfiguration)
            .Why("Quita un icono que casi nadie usa y libera espacio.")
            .About("ShowTaskViewButton en 0 oculta el botón de vista de tareas.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(ExplorerAdvancedKey, "ShowTaskViewButton", 0)
            .Build();

        yield return TweakBuilder.Create("sys.onedrive-nav-off", "OneDrive oculto del Explorador", TweakCategory.SystemConfiguration)
            .Why("Elimina una entrada lateral que la mayoría no usa.")
            .About("Oculta OneDrive del panel de navegación del Explorador sin desinstalarlo.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\CLSID\{018D5C66-4533-4307-9B53-224DE2ED1FE6}", "System.IsPinnedToNameSpaceTree", 0)
            .Build();

        yield return TweakBuilder.Create("sys.explorer-info-tips", "Descripciones emergentes del Explorador desactivadas", TweakCategory.SystemConfiguration)
            .Why("Quita las ventanas que aparecen al pasar el ratón por un archivo.")
            .About("ShowInfoTip en 0 desactiva las descripciones de archivos y carpetas.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(ExplorerAdvancedKey, "ShowInfoTip", 0)
            .Build();

        yield return TweakBuilder.Create("sys.explorer-icons-only", "Explorador solo con iconos", TweakCategory.SystemConfiguration)
            .Why("Abre las carpetas con miles de archivos mucho más rápido.")
            .About("IconsOnly en 1 desactiva las miniaturas; los archivos de imagen dejan de generar vista previa.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .DwordCurrentUser(ExplorerAdvancedKey, "IconsOnly", 1)
            .Build();

        yield return TweakBuilder.Create("sys.explorer-persist-windows", "Repetir ventanas del Explorador al iniciar", TweakCategory.SystemConfiguration)
            .Why("Vuelves a encontrar las carpetas que tenías abiertas.")
            .About("PersistBrowsers en 1 restaura las ventanas del Explorador en el siguiente inicio de sesión.")
            .WithRisk(RiskLevel.Safe)
            .DwordCurrentUser(ExplorerAdvancedKey, "PersistBrowsers", 1)
            .Build();

        yield return TweakBuilder.Create("sys.lock-screen-off", "Pantalla de bloqueo desactivada", TweakCategory.SystemConfiguration)
            .Why("Va directo a la contraseña, sin una pantalla intermedia que nadie mira.")
            .About("NoLockScreen en 1 desactiva la pantalla de bloqueo decorativa; el inicio de sesión sigue pidiendo credenciales.")
            .WithRisk(RiskLevel.Moderate)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\Personalization", "NoLockScreen", 1)
            .Build();
    }
}