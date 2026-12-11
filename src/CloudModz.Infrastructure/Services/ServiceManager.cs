using System.ServiceProcess;
using CloudModz.Infrastructure.Registry;
using Microsoft.Win32;

namespace CloudModz.Infrastructure.Services;

public sealed record ServiceInfo(
    string Name,
    string DisplayName,
    int StartType,
    string Status,
    bool IsEssential,
    bool SafeToDisable,
    string Impact);

/// <summary>
/// Analiza servicios instalados y clasifica su riesgo. La lista de servicios
/// esenciales no puede deshabilitarse nunca desde la aplicación.
/// </summary>
public sealed class ServiceManager
{
    private const string ServicesRoot = @"SYSTEM\CurrentControlSet\Services";

    /// <summary>Servicios cuya desactivación rompe red, seguridad, audio, arranque o actualizaciones.</summary>
    private static readonly HashSet<string> Essential = new(StringComparer.OrdinalIgnoreCase)
    {
        "RpcSs", "RpcEptMapper", "DcomLaunch", "LSM", "Power", "PlugPlay", "BrokerInfrastructure",
        "SystemEventsBroker", "EventLog", "Schedule", "ProfSvc", "UserManager", "StateRepository",
        "Winmgmt", "CryptSvc", "TrustedInstaller", "msiserver", "wuauserv", "WaaSMedicSvc",
        "mpssvc", "WinDefend", "SecurityHealthService", "Sense", "wscsvc", "MDCoreSvc",
        "BFE", "Dhcp", "Dnscache", "nsi", "NlaSvc", "netprofm", "LanmanWorkstation", "LanmanServer",
        "AudioSrv", "AudioEndpointBuilder", "DeviceInstall", "DevicesFlowUserSvc", "WudfSvc",
        "Themes", "CoreMessagingRegistrar", "TextInputManagementService", "FontCache", "Spooler",
        "gpsvc", "SamSs", "KeyIso", "VaultSvc", "seclogon", "AppXSvc", "ClipSVC", "TokenBroker",
        "camsvc", "CDPSvc", "DsmSvc", "WpnUserService", "ShellHWDetection", "Sysmain"
    };

    /// <summary>Servicios conocidos como opcionales, con su impacto real al deshabilitarlos.</summary>
    private static readonly Dictionary<string, string> KnownOptional = new(StringComparer.OrdinalIgnoreCase)
    {
        ["DiagTrack"] = "Telemetría. Sin impacto funcional, mejora la privacidad.",
        ["dmwappushservice"] = "Enrutador de mensajes de telemetría. Sin impacto funcional.",
        ["WerSvc"] = "Informes de errores. La app no enviará reportes de fallos.",
        ["MapsBroker"] = "Mapas descargados. Solo afecta a la app Mapas.",
        ["RetailDemo"] = "Modo demostración de tienda. No se usa en un equipo personal.",
        ["RemoteRegistry"] = "Registro remoto. Deshabilitado por seguridad en la mayoría de equipos.",
        ["Fax"] = "Fax. Solo afecta a módems de fax.",
        ["wisvc"] = "Windows Insider. Impide recibir compilaciones de Insider.",
        ["PcaSvc"] = "Asistente de compatibilidad. Desaparece el aviso de 'resolver problemas de compatibilidad'.",
        ["WMPNetworkSvc"] = "Uso compartido multimedia de Windows Media Player.",
        ["XblAuthManager"] = "Autenticación Xbox. Requerido por Xbox Game Pass y algunos juegos de Microsoft Store.",
        ["XblGameSave"] = "Guardado en la nube de Xbox. Requerido por Game Pass.",
        ["XboxNetApiSvc"] = "Red Xbox Live. Requerido por juegos con funciones online de Xbox.",
        ["XboxGipSvc"] = "Accesorios Xbox. Requerido por mandos Xbox.",
        ["AJRouter"] = "Enrutador AllJoyn. Solo para dispositivos IoT antiguos.",
        ["PhoneSvc"] = "Servicio de telefonía. Solo afecta a llamadas desde el PC.",
        ["WpcMonSvc"] = "Control parental.",
        ["WalletService"] = "Cartera de Windows.",
        ["RetailDemoService"] = "Servicio de demostración de tienda.",
        ["DoSvc"] = "Optimización de entrega. Deshabilitarlo puede ralentizar las actualizaciones.",
        ["BthAvctpSvc"] = "Audio Bluetooth A2DP. No deshabilitar si usas auriculares Bluetooth.",
        ["BluetoothUserService"] = "Soporte Bluetooth por usuario. No deshabilitar si usas Bluetooth.",
        ["TabletInputService"] = "Teclado táctil. No deshabilitar en portátiles con pantalla táctil.",
        ["TrkWks"] = "Seguimiento de vínculos distribuidos. Solo afecta a enlaces entre volúmenes.",
        ["SysMain"] = "SuperFetch. Útil en HDD, prescindible en SSD."
    };

    public IReadOnlyList<ServiceInfo> Analyze()
    {
        var result = new List<ServiceInfo>();
        var names = RegistryReader.GetSubKeyNames(RegistryHive.LocalMachine, ServicesRoot);

        var running = GetRunningNames();

        foreach (var name in names)
        {
            var path = $@"{ServicesRoot}\{name}";
            var type = RegistryReader.GetInt(RegistryHive.LocalMachine, path, "Type");
            if (type is null) continue;

            // Solo servicios Win32 (0x10 / 0x20) y controladores de arranque bajo demanda.
            var isWin32 = (type.Value & 0x30) != 0;
            if (!isWin32) continue;

            var start = RegistryReader.GetInt(RegistryHive.LocalMachine, path, "Start") ?? -1;
            if (start < 0) continue;

            var display = RegistryReader.GetString(RegistryHive.LocalMachine, path, "DisplayName") ?? name;
            var essential = Essential.Contains(name);
            var known = KnownOptional.TryGetValue(name, out var impact);

            result.Add(new ServiceInfo(
                name,
                CleanDisplayName(display),
                start,
                running.Contains(name) ? "En ejecución" : "Detenido",
                essential,
                !essential && (known || start != 2),
                essential
                    ? "Servicio esencial o de seguridad. La aplicación no permite deshabilitarlo."
                    : impact ?? "Servicio de terceros o de función concreta. Revísalo antes de deshabilitarlo."));
        }

        return result
            .OrderByDescending(s => s.IsEssential)
            .ThenBy(s => s.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public bool IsEssential(string serviceName) => Essential.Contains(serviceName);

    private static HashSet<string> GetRunningNames()
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var controller in ServiceController.GetServices())
            {
                if (controller.Status is ServiceControllerStatus.Running)
                {
                    set.Add(controller.ServiceName);
                }
                controller.Dispose();
            }
        }
        catch
        {
            // Sin permiso para enumerar servicios: se asume detenido.
        }
        return set;
    }

    private static string CleanDisplayName(string display)
    {
        if (display.StartsWith('@') && display.Contains(','))
        {
            var last = display[^1];
            return last is >= '0' and <= '9' ? display[display.IndexOf(',')..].TrimStart(',', '-', ' ') : display;
        }
        return display;
    }
}
