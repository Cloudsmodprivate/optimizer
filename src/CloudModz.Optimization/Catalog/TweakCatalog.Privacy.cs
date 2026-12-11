using CloudModz.Core.Models;
using Microsoft.Win32;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private const string ContentDelivery = @"SOFTWARE\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private const string ExplorerAdvanced = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Explorer\Advanced";
    private const string CurrentVersionPrivacy = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Privacy";

    private static IEnumerable<TweakDefinition> PrivacyTweaks()
    {
        yield return TweakBuilder.Create("priv.advertising-id", "Desactivar identificador de publicidad", TweakCategory.Privacy)
            .About("Impide que las aplicaciones usen tu identificador publicitario para perfilarte.")
            .Why("Corta el seguimiento entre aplicaciones sin afectar a nada más.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"SOFTWARE\Microsoft\Windows\CurrentVersion\AdvertisingInfo", "Enabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.tailored-experiences", "Desactivar experiencias personalizadas", TweakCategory.Privacy)
            .About("Evita que Microsoft use tus datos de diagnóstico para personalizar sugerencias y anuncios.")
            .Why("Menos perfilado basado en telemetría.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(CurrentVersionPrivacy, "TailoredExperiencesWithDiagnosticDataEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.telemetry-policy", "Telemetría al mínimo por directiva", TweakCategory.Privacy)
            .About("Aplica AllowTelemetry=0 en la directiva de recopilación de datos.")
            .Why("Reduce el volumen de datos enviados a Microsoft. En ediciones Home el valor puede ignorarse.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("telemetría")
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 0)
            .Build();

        yield return TweakBuilder.Create("priv.feedback-frequency", "Desactivar solicitudes de opinión", TweakCategory.Privacy)
            .About("Pone a cero la frecuencia con la que Windows te pide comentarios.")
            .Why("Sin interrupciones ni ventanas emergentes de comentarios.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"Software\Microsoft\Siuf\Rules", "NumberOfSIUFInPeriod", 0)
            .DwordCurrentUser(@"Software\Microsoft\Siuf\Rules", "PeriodInNanoSeconds", 0)
            .Build();

        yield return TweakBuilder.Create("priv.activity-history", "Desactivar historial de actividad", TweakCategory.Privacy)
            .About("Deja de publicar y subir tu historial de actividad a la nube.")
            .Why("Ninguna aplicación puede reconstruir qué hiciste y cuándo.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(CurrentVersionPrivacy, "PublishUserActivities", 0)
            .DwordCurrentUser(CurrentVersionPrivacy, "UploadUserActivities", 0)
            .Build();

        yield return TweakBuilder.Create("priv.start-suggestions", "Quitar sugerencias del menú Inicio", TweakCategory.Privacy)
            .About("Desactiva las tarjetas y recomendaciones de aplicaciones en Inicio.")
            .Why("Inicio carga menos contenido dinámico y responde antes.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ContentDelivery, "SystemPaneSuggestionsEnabled", 0)
            .DwordCurrentUser(ContentDelivery, "SubscribedContent-338388Enabled", 0)
            .DwordCurrentUser(ContentDelivery, "SubscribedContent-338389Enabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.lock-screen-spotlight", "Desactivar Spotlight en pantalla de bloqueo", TweakCategory.Privacy)
            .About("Bloquea las imágenes y textos de Windows Spotlight en la pantalla de bloqueo.")
            .Why("Sin descargas periódicas de contenido ni enlaces patrocinados.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ContentDelivery, "RotatingLockScreenEnabled", 0)
            .DwordCurrentUser(ContentDelivery, "RotatingLockScreenOverlayEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.cortana", "Desactivar Cortana", TweakCategory.Privacy)
            .About("Impide el uso de Cortana mediante directiva de equipo.")
            .Why("Elimina un servicio de voz en segundo plano que envía consultas a la nube.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\Windows Search", "AllowCortana", 0)
            .Build();

        yield return TweakBuilder.Create("priv.bing-search", "Quitar búsqueda web del menú Inicio", TweakCategory.Privacy)
            .About("Pone DisableSearchBoxSuggestions=1: la búsqueda local ya no consulta Bing.")
            .Why("Búsqueda instantánea y sin tráfico de red por cada tecla.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)
            .Build();

        yield return TweakBuilder.Create("priv.remote-assistance", "Bloquear Asistencia remota", TweakCategory.Privacy)
            .About("Pone fAllowToGetHelp en 0 para que nadie pueda ofrecer asistencia remota entrante.")
            .Why("Cierra un canal de acceso remoto que casi nadie usa y es objetivo frecuente de estafas.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Tagged("seguridad")
            .DwordMachine(@"SYSTEM\CurrentControlSet\Control\Remote Assistance", "fAllowToGetHelp", 0)
            .Build();

        yield return TweakBuilder.Create("priv.clipboard-sync", "Desactivar sincronización del portapapeles", TweakCategory.Privacy)
            .About("Impide que el portapapeles se sincronice entre tus dispositivos.")
            .Why("El contenido copiado, incluidas contraseñas, deja de salir del equipo.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\System", "AllowCrossDeviceClipboard", 0)
            .Build();

        yield return TweakBuilder.Create("priv.online-speech", "Desactivar reconocimiento de voz en línea", TweakCategory.Privacy)
            .About("Marca HasAccepted=0 en la configuración de privacidad del habla en línea.")
            .Why("El dictado deja de enviar audio a los servidores de Microsoft.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"Software\Microsoft\Speech_OneCore\Settings\OnlineSpeechPrivacy", "HasAccepted", 0)
            .Build();

        yield return TweakBuilder.Create("priv.inking-typing", "No enviar datos de escritura y entintado", TweakCategory.Privacy)
            .About("Bloquea la recopilación implícita de texto e inscripción para personalización.")
            .Why("El teclado no aprende ni envía tu vocabulario.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(@"Software\Microsoft\InputPersonalization", "RestrictImplicitTextCollection", 1)
            .DwordCurrentUser(@"Software\Microsoft\InputPersonalization", "RestrictImplicitInkCollection", 1)
            .Build();

        yield return TweakBuilder.Create("priv.app-launch-tracking", "No registrar aplicaciones ejecutadas", TweakCategory.Privacy)
            .About("Impide que el Explorador anote qué programas abres para personalizar Inicio y búsqueda.")
            .Why("Menos escrituras de registro y menos perfilado local.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ExplorerAdvanced, "Start_TrackProgs", 0)
            .Build();

        yield return TweakBuilder.Create("priv.location", "Desactivar servicios de ubicación", TweakCategory.Privacy)
            .About("Aplica DisableLocation=1 por directiva. Las aplicaciones dejan de obtener tu posición.")
            .Why("Cierra el acceso a la ubicación del sistema. Algunas apps de mapas y clima dejarán de funcionar.")
            .WithRisk(RiskLevel.High)
            .InProfiles(TweakProfile.Performance)
            .Tagged("requiere confirmación")
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Windows\LocationAndSensors", "DisableLocation", 1)
            .Build();

        yield return TweakBuilder.Create("priv.widgets", "Desactivar widgets de noticias", TweakCategory.Privacy)
            .About("Bloquea el panel de noticias e intereses mediante directiva.")
            .Why("Quita un proceso que descarga contenido constantemente.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.MinBuild(22000))
            .DwordMachine(@"SOFTWARE\Policies\Microsoft\Dsh", "AllowNewsAndInterests", 0)
            .Build();

        yield return TweakBuilder.Create("priv.preinstalled-apps", "No reinstalar aplicaciones promocionadas", TweakCategory.Privacy)
            .About("Evita que Windows vuelva a instalar aplicaciones promocionadas del fabricante o de la Tienda.")
            .Why("Las apps que desinstalas no reaparecen tras una actualización.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ContentDelivery, "PreInstalledAppsEnabled", 0)
            .DwordCurrentUser(ContentDelivery, "OemPreInstalledAppsEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.silent-installed-apps", "No instalar aplicaciones en silencio", TweakCategory.Privacy)
            .About("Bloquea la instalación silenciosa de aplicaciones sugeridas en segundo plano.")
            .Why("Sin instalaciones que no pediste y sin consumo de red asociado.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ContentDelivery, "SilentInstalledAppsEnabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.settings-suggestions", "Quitar sugerencias en Configuración", TweakCategory.Privacy)
            .About("Desactiva las tarjetas de sugerencia dentro de la aplicación Configuración.")
            .Why("Configuración abre sin cargar contenido remoto.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ContentDelivery, "SubscribedContent-353694Enabled", 0)
            .DwordCurrentUser(ContentDelivery, "SubscribedContent-353696Enabled", 0)
            .Build();

        yield return TweakBuilder.Create("priv.recent-files", "No mostrar archivos recientes", TweakCategory.Privacy)
            .About("Oculta los archivos recientes en el Explorador y deja de registrar documentos abiertos.")
            .Why("Menos escrituras de registro y nada que revelar en pantalla.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ExplorerAdvanced, "Start_TrackDocs", 0)
            .DwordCurrentUser(ExplorerAdvanced, "ShowRecent", 0)
            .Build();

        yield return TweakBuilder.Create("priv.soft-landing", "Desactivar consejos de Windows", TweakCategory.Privacy)
            .About("Apaga los avisos de 'sugerencias' que Windows muestra tras una actualización.")
            .Why("Sin ventanas emergentes de marketing.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordCurrentUser(ContentDelivery, "SoftLandingEnabled", 0)
            .Build();
    }
}
