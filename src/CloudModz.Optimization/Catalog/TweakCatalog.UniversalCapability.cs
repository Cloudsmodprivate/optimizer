using CloudModz.Core.Models;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    /// <summary>
    /// Ampliación universal IV: capacidades de privacidad, servicios biométricos y de imagen,
    /// botones heredados y tareas de supervisión familiar.
    /// </summary>
    private static IEnumerable<TweakDefinition> UniversalCapabilityExpansion()
    {
        const string ConsentStore = @"SOFTWARE\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore";

        yield return Svc("ext.svc.biometric", "Servicio biométrico de Windows",
            "Desactiva WbioSrvc, que gestiona huellas y reconocimiento facial.",
            "Solo si no usas Windows Hello biométrico; ahorra un proceso residente.",
            RiskLevel.High, [], "WbioSrvc");
        yield return Svc("ext.svc.wia-rpc", "RPC de adquisición de imágenes",
            "Pone WiaRpc en manual; se inicia al usar un escáner compatible.",
            "Evita un proceso de imagen residente en equipos sin escáner.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], "WiaRpc", disable: false);
        yield return Svc("ext.svc.efs", "Sistema de archivos cifrados",
            "Pone EFS en manual; solo arranca al abrir un archivo cifrado con EFS.",
            "Reduce un proceso de cifrado que la mayoría no usa.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], "EFS", disable: false);
        yield return Svc("ext.svc.wired-autoconfig", "Configuración automática por cable",
            "Pone dot3svc en manual; solo hace falta con autenticación 802.1X por cable.",
            "Quita un servicio de red que una red doméstica no necesita.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], "dot3svc", disable: false);

        yield return RegString("ext.priv.consent-appdiag", "Diagnóstico de aplicaciones denegado", TweakCategory.Privacy,
            "Pone en Deny la capacidad appDiagnostics del usuario.",
            "Ninguna aplicación puede inspeccionar procesos de otras.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance], ConsentStore + @"\appDiagnostics", "Value", "Deny", currentUser: true);
        yield return RegString("ext.priv.consent-phone", "Llamadas telefónicas denegadas", TweakCategory.Privacy,
            "Pone en Deny la capacidad phoneCall.",
            "Las aplicaciones no pueden iniciar ni gestionar llamadas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ConsentStore + @"\phoneCall", "Value", "Deny", currentUser: true);
        yield return RegString("ext.priv.consent-notifications", "Escucha de notificaciones denegada", TweakCategory.Privacy,
            "Pone en Deny la capacidad userNotificationListener.",
            "Las aplicaciones no pueden leer las notificaciones que muestran otras.",
            RiskLevel.Moderate, [TweakProfile.Performance], ConsentStore + @"\userNotificationListener", "Value", "Deny", currentUser: true);
        yield return RegString("ext.priv.consent-contacts", "Contactos denegados a nivel de capacidad", TweakCategory.Privacy,
            "Pone en Deny la capacidad contacts del usuario.",
            "Refuerza el bloqueo de contactos además de la directiva de equipo.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ConsentStore + @"\contacts", "Value", "Deny", currentUser: true);
        yield return RegString("ext.priv.consent-radios", "Radios denegadas a nivel de capacidad", TweakCategory.Privacy,
            "Pone en Deny la capacidad radios.",
            "Las aplicaciones no pueden controlar Wi-Fi ni Bluetooth.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ConsentStore + @"\radios", "Value", "Deny", currentUser: true);
        yield return RegString("ext.priv.consent-activity", "Historial de actividad denegado", TweakCategory.Privacy,
            "Pone en Deny la capacidad activity.",
            "El sistema deja de exponer el historial de actividad a las aplicaciones.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance], ConsentStore + @"\activity", "Value", "Deny", currentUser: true);
        yield return RegString("ext.priv.consent-email", "Correo denegado a nivel de capacidad", TweakCategory.Privacy,
            "Pone en Deny la capacidad email.",
            "Las aplicaciones no pueden leer ni enviar correo mediante el sistema.",
            RiskLevel.Moderate, [TweakProfile.Performance], ConsentStore + @"\email", "Value", "Deny", currentUser: true);

        yield return RegDword("ext.debloat.welcome-experience", "Sin experiencia de bienvenida", TweakCategory.WindowsDebloat,
            "Desactiva SubscribedContent-310093Enabled.",
            "Windows deja de abrir la pantalla de novedades tras una actualización.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager", "SubscribedContent-310093Enabled", 0, currentUser: true);
        yield return RegDword("ext.debloat.cortana-button", "Botón de Cortana oculto", TweakCategory.WindowsDebloat,
            "Pone ShowCortanaButton en 0.",
            "Quita el botón de Cortana de la barra de tareas en Windows 10.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowCortanaButton", 0, currentUser: true);
        yield return RegDword("ext.debloat.people-button", "Botón de Contactos oculto", TweakCategory.WindowsDebloat,
            "Pone ShowPeopleButton en 0.",
            "Quita el acceso rápido a Contactos de la barra de tareas.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowPeopleButton", 0, currentUser: true);
        yield return RegDword("ext.debloat.search-box", "Cuadro de búsqueda oculto", TweakCategory.WindowsDebloat,
            "Pone ShowSearchBox en 0.",
            "La barra de tareas usa solo el icono de búsqueda y ocupa menos.",
            RiskLevel.Safe, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced", "ShowSearchBox", 0, currentUser: true);

        yield return RegDword("ext.sec.allow-pin", "PIN de dominio deshabilitado", TweakCategory.Security,
            "Pone AllowDomainPINLogon en 0.",
            "Las cuentas de dominio no pueden iniciar sesión con PIN.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Policies\Microsoft\Windows\System", "AllowDomainPINLogon", 0);
        yield return RegDword("ext.sec.uia-toggle", "Sin cambio de escritorio desde UAC", TweakCategory.Security,
            "Pone EnableUIADesktopToggle en 0.",
            "Impide que un aviso de UAC cambie al escritorio seguro y confunda.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "EnableUIADesktopToggle", 0);
        yield return RegDword("ext.sec.no-autorun", "Comandos de autorun bloqueados", TweakCategory.Security,
            "Pone NoAutorun en 1.",
            "Los medios extraíbles no ejecutan comandos al conectarse.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\Explorer", "NoAutorun", 1);

        yield return Task("ext.task.diagnosis-scheduled", "Diagnóstico programado de Windows", TweakCategory.SystemMaintenance,
            "Desactiva la tarea Scheduled de Diagnóstico.",
            "Evita análisis automáticos de rendimiento que consumen CPU.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Diagnosis\Scheduled");
        yield return Task("ext.task.family-refresh", "Actualización de supervisión familiar", TweakCategory.BackgroundProcesses,
            "Desactiva FamilySafetyRefreshTask.",
            "Sin comprobaciones periódicas de control parental en equipos sin ellas.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Shell\FamilySafetyRefreshTask");
        yield return Task("ext.task.family-monitor", "Monitor de supervisión familiar", TweakCategory.BackgroundProcesses,
            "Desactiva FamilySafetyMonitor.",
            "Elimina el monitor de cuentas infantiles cuando no se usa.",
            RiskLevel.Low, [TweakProfile.Balanced, TweakProfile.Performance],
            @"\Microsoft\Windows\Shell\FamilySafetyMonitor");

        yield return RegString("ext.audio.playback-sfio", "Reproducción con E/S prioritaria", TweakCategory.AudioOptimization,
            "Pone SFIO Priority en High para el perfil Playback.",
            "La reproducción multimedia no espera detrás de E/S normales.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Playback", "SFIO Priority", "High");
        yield return RegString("ext.audio.capture-scheduling", "Captura de audio prioritaria", TweakCategory.AudioOptimization,
            "Pone Scheduling Category en High para el perfil Capture.",
            "Reduce cortes al grabar micrófono o audio del sistema.",
            RiskLevel.Low, [TweakProfile.Gaming, TweakProfile.Performance],
            @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Multimedia\SystemProfile\Tasks\Capture", "Scheduling Category", "High");
    }
}
