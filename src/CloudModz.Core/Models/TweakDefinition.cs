using CloudModz.Core.Abstractions;

namespace CloudModz.Core.Models;

/// <summary>
/// Definición inmutable de una optimización. La ejecución concreta la realiza
/// <see cref="ITweakEngine"/> respetando el pipeline de seguridad.
/// </summary>
public sealed class TweakDefinition
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public required string Description { get; init; }
    public required TweakCategory Category { get; init; }
    public required string ExpectedBenefit { get; init; }
    public required RiskLevel Risk { get; init; }
    public required IReadOnlyList<SystemChange> Changes { get; init; }

    public IReadOnlyList<TweakProfile> Profiles { get; init; } = [];
    public IReadOnlyList<CompatibilityRequirement> Compatibility { get; init; } = [CompatibilityRequirement.Always];
    public IReadOnlyList<string> Tags { get; init; } = [];

    /// <summary>Algunos ajustes no surten efecto hasta reiniciar; la UI lo advierte.</summary>
    public bool RequiresRestart { get; init; }

    /// <summary>El perfil Extremo pide confirmación individual para este ajuste.</summary>
    public bool RequiresExplicitConfirmation => Risk >= RiskLevel.High;

    public string RiskLabel => Risk switch
    {
        RiskLevel.Safe => "Seguro",
        RiskLevel.Low => "Bajo",
        RiskLevel.Moderate => "Moderado",
        RiskLevel.High => "Alto",
        _ => "Extremo"
    };

    public string CategoryLabel => Category switch
    {
        TweakCategory.CpuOptimization => "Procesador",
        TweakCategory.GpuOptimization => "Gráfica",
        TweakCategory.RamOptimization => "Memoria RAM",
        TweakCategory.GamingOptimization => "Juegos",
        TweakCategory.CompetitiveGaming => "Juegos competitivos",
        TweakCategory.NetworkOptimization => "Red",
        TweakCategory.InternetOptimization => "Internet",
        TweakCategory.WindowsDebloat => "Limpieza de Windows",
        TweakCategory.Privacy => "Privacidad",
        TweakCategory.Security => "Seguridad",
        TweakCategory.WindowsServices => "Servicios",
        TweakCategory.StartupOptimization => "Inicio",
        TweakCategory.DiskOptimization => "Disco",
        TweakCategory.SsdOptimization => "SSD",
        TweakCategory.HddOptimization => "HDD",
        TweakCategory.InputLatency => "Latencia de entrada",
        TweakCategory.MouseOptimization => "Ratón",
        TweakCategory.KeyboardOptimization => "Teclado",
        TweakCategory.PowerManagement => "Energía",
        TweakCategory.BackgroundProcesses => "Segundo plano",
        TweakCategory.WindowsPerformance => "Rendimiento",
        TweakCategory.SystemMaintenance => "Mantenimiento",
        TweakCategory.WindowsResponsiveness => "Respuesta del sistema",
        TweakCategory.MultimediaOptimization => "Multimedia",
        TweakCategory.DnsOptimization => "DNS",
        TweakCategory.TcpIpConfiguration => "TCP/IP",
        TweakCategory.AudioOptimization => "Audio",
        TweakCategory.GraphicsConfiguration => "Gráficos",
        TweakCategory.DirectXOptimization => "DirectX",
        TweakCategory.SystemStability => "Estabilidad",
        TweakCategory.ResourceManagement => "Recursos",
        TweakCategory.LaptopOptimization => "Portátiles",
        TweakCategory.DesktopOptimization => "Escritorio",
        TweakCategory.AdvancedConfiguration => "Configuración avanzada",
        _ => "Configuración del sistema"
    };
}
