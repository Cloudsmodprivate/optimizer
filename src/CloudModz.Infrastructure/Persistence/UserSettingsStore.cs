using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudModz.Infrastructure.Persistence;

/// <summary>
/// Preferencias del usuario. Viven junto a los datos, nunca junto al ejecutable,
/// para que el EXE portable pueda moverse sin perder nada.
/// </summary>
public sealed class UserSettings
{
    public int SchemaVersion { get; set; } = 1;

    /// <summary>El usuario marcó "no volver a preguntar". Los ajustes de riesgo alto siguen preguntando.</summary>
    public bool SkipApplyConfirmation { get; set; }

    public bool SplashEnabled { get; set; } = true;

    /// <summary>Modo ligero: sin splash, sin monitorización periódica y con menos trabajo de fondo.</summary>
    public bool LightweightMode { get; set; }

    public bool OverlayEnabled { get; set; }

    /// <summary>Panel compacto: oculta el detalle y la actividad sin perder ninguna acción.</summary>
    public bool CompactDashboard { get; set; }

    /// <summary>Perfil elegido la última vez: Balanced, Gaming, Competitive o Performance.</summary>
    public string LastProfile { get; set; } = "Balanced";

    /// <summary>Recomendaciones que el usuario descartó explícitamente.</summary>
    public List<string> DismissedRecommendations { get; set; } = [];

    public DateTimeOffset? LastBenchmarkUtc { get; set; }

    /// <summary>URL del manifiesto de actualizaciones configurada por el usuario.</summary>
    public string UpdateManifestUrl { get; set; } = string.Empty;

    /// <summary>URL del repositorio de GitHub que se consulta en la sección de actualizaciones.</summary>
    public string UpdateRepositoryUrl { get; set; } = "https://github.com/Cloudsmodprivate/optimizer";

    /// <summary>Canal beta aceptado por cuenta: las pre-release se ofrecen como actualización.</summary>
    public bool BetaChannel { get; set; }

    /// <summary>Usuario que eligió el canal beta (el canal es por usuario, no por equipo).</summary>
    public string BetaChannelUser { get; set; } = string.Empty;

    /// <summary>URL base del servidor de licencias. Vacía: se usa la de por defecto (localhost en desarrollo).</summary>
    public string ServerUrl { get; set; } = string.Empty;

    /// <summary>Horas de ventana sin conexión para cuentas CMZ1 cuando el servidor no responde.</summary>
    public int GraceHours { get; set; } = 72;

    /// <summary>Última cuenta que entró: sirve para preseleccionar el usuario en el acceso.</summary>
    public string LastUserName { get; set; } = string.Empty;
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(UserSettings))]
internal partial class UserSettingsJsonContext : JsonSerializerContext;

/// <summary>
/// Almacén local de preferencias en JSON. Si el archivo está corrupto se ignora
/// y se empieza de cero: nunca se bloquea el arranque por una preferencia.
/// </summary>
public sealed class UserSettingsStore
{
    private readonly string _path;
    private readonly object _gate = new();

    public UserSettingsStore(string? root = null)
    {
        var directory = root ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "CloudModz", "Optimizer");
        Directory.CreateDirectory(directory);
        _path = Path.Combine(directory, "settings.json");
    }

    public string FilePath => _path;

    public UserSettings Load()
    {
        lock (_gate)
        {
            try
            {
                if (!File.Exists(_path)) return new UserSettings();
                var json = File.ReadAllText(_path);
                return JsonSerializer.Deserialize(json, UserSettingsJsonContext.Default.UserSettings) ?? new UserSettings();
            }
            catch
            {
                return new UserSettings();
            }
        }
    }

    public void Save(UserSettings settings)
    {
        lock (_gate)
        {
            try
            {
                var json = JsonSerializer.Serialize(settings, UserSettingsJsonContext.Default.UserSettings);
                var temp = _path + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, _path, overwrite: true);
            }
            catch
            {
                // Sin permisos o disco lleno: la preferencia no es crítica.
            }
        }
    }
}
