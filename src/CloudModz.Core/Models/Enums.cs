namespace CloudModz.Core.Models;

/// <summary>Impacto potencial de un cambio sobre la estabilidad o la seguridad del sistema.</summary>
public enum RiskLevel
{
    /// <summary>Sin efectos adversos conocidos. Nadie lo nota salvo la mejora.</summary>
    Safe = 0,
    /// <summary>Reversible y de bajo impacto. Puede alterar una preferencia visible.</summary>
    Low = 1,
    /// <summary>Cambia comportamiento del sistema. Requiere respaldo previo.</summary>
    Moderate = 2,
    /// <summary>Puede romper funciones concretas (impresión, Bluetooth, búsqueda).</summary>
    High = 3,
    /// <summary>Ajuste avanzado. Puede requerir reinicio y confirmación explícita.</summary>
    Extreme = 4
}

/// <summary>
/// Categorías del catálogo, en el orden en que se muestran al usuario.
/// Cada ajuste pertenece a una sola: no se duplica para inflar la biblioteca.
/// </summary>
public enum TweakCategory
{
    CpuOptimization = 0,
    GpuOptimization = 1,
    RamOptimization = 2,
    GamingOptimization = 3,
    CompetitiveGaming = 4,
    NetworkOptimization = 5,
    InternetOptimization = 6,
    WindowsDebloat = 7,
    Privacy = 8,
    Security = 9,
    WindowsServices = 10,
    StartupOptimization = 11,
    DiskOptimization = 12,
    SsdOptimization = 13,
    HddOptimization = 14,
    InputLatency = 15,
    MouseOptimization = 16,
    KeyboardOptimization = 17,
    PowerManagement = 18,
    BackgroundProcesses = 19,
    WindowsPerformance = 20,
    SystemMaintenance = 21,
    WindowsResponsiveness = 22,
    MultimediaOptimization = 23,
    SystemConfiguration = 24,

    // Ampliación universal: categorías específicas del pliego extendido.
    DnsOptimization = 25,
    TcpIpConfiguration = 26,
    AudioOptimization = 27,
    GraphicsConfiguration = 28,
    DirectXOptimization = 29,
    SystemStability = 30,
    ResourceManagement = 31,
    LaptopOptimization = 32,
    DesktopOptimization = 33,
    AdvancedConfiguration = 34
}

/// <summary>
/// Perfiles de aplicación. Cada ajuste declara en cuáles participa; ninguno se aplica
/// fuera del perfil elegido por el usuario.
/// </summary>
public enum TweakProfile
{
    /// <summary>Equilibrio entre rendimiento, consumo y funcionamiento diario.</summary>
    Balanced = 0,

    /// <summary>Orientado a juegos en general.</summary>
    Gaming = 1,

    /// <summary>Latencia y respuesta por encima de todo, sin tocar protecciones.</summary>
    Competitive = 2,

    /// <summary>Máximo rendimiento del sistema, con mayor consumo.</summary>
    Performance = 3
}

public enum ApplyState
{
    Unknown = 0,
    NotApplied = 1,
    Applied = 2,
    Partial = 3
}

public enum ValueSource
{
    Detected = 0,
    Estimated = 1,
    Unavailable = 2
}

public enum GpuVendor
{
    Unknown = 0,
    Nvidia = 1,
    Amd = 2,
    Intel = 3,
    Other = 4
}

public enum StorageMedia
{
    Unknown = 0,
    Ssd = 1,
    Hdd = 2,
    Removable = 3
}
