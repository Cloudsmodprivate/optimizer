using CloudModz.Core.Models;

namespace CloudModz.Core.Models;

/// <summary>Nivel global del equipo, calculado con todos los componentes, no solo la CPU.</summary>
public enum HardwareTier
{
    VeryLowEnd = 0,
    LowEnd = 1,
    EntryLevel = 2,
    MidRange = 3,
    HighEnd = 4,
    Extreme = 5
}

/// <summary>
/// Clasificación explicable: puntuación, motivos concretos y perfil de capacidad sugerido.
/// Sin datos no se inventa nada: el componente ausente no suma y se dice en los motivos.
/// </summary>
public sealed record HardwareClassification(
    HardwareTier Tier,
    int Score,
    int MaxScore,
    double MemoryGb,
    bool HasDedicatedGpu,
    bool SystemDiskIsSsd,
    IReadOnlyList<string> Reasons,
    string SuggestedProfile)
{
    public string Label => Tier switch
    {
        HardwareTier.VeryLowEnd => "Equipo muy básico",
        HardwareTier.LowEnd => "Equipo básico",
        HardwareTier.EntryLevel => "Gama de entrada",
        HardwareTier.MidRange => "Gama media",
        HardwareTier.HighEnd => "Alto rendimiento",
        _ => "Rendimiento extremo"
    };

    public string Code => Tier switch
    {
        HardwareTier.VeryLowEnd => "VERY LOW-END",
        HardwareTier.LowEnd => "LOW-END",
        HardwareTier.EntryLevel => "ENTRY-LEVEL",
        HardwareTier.MidRange => "MID-RANGE",
        HardwareTier.HighEnd => "HIGH-END",
        _ => "EXTREME PERFORMANCE"
    };

    public string Explanation => string.Join("\n", Reasons);
}

/// <summary>
/// Puntúa CPU, RAM, almacenamiento y gráfica para adaptar recomendaciones y perfiles.
/// La puntuación máxima posible es 20; los umbrales están en <see cref="Classify"/>.
/// </summary>
public static class HardwareClassifier
{
    public static HardwareClassification Classify(HardwareSnapshot hardware)
    {
        var reasons = new List<string>();
        var score = 0;

        // CPU: hilos y frecuencia máxima.
        if (hardware.Cpu.Threads.HasValue)
        {
            var threads = hardware.Cpu.Threads.Value;
            var cpuScore = threads switch
            {
                < 4 => 0,
                < 6 => 1,
                < 8 => 2,
                < 12 => 3,
                < 16 => 4,
                _ => 5
            };
            score += cpuScore;
            reasons.Add($"{threads} hilos de CPU (+{cpuScore})");
        }
        else
        {
            reasons.Add("Hilos de CPU no disponibles (+0)");
        }

        if (hardware.Cpu.MaxClockMhz.HasValue && hardware.Cpu.MaxClockMhz.Value < 2200)
        {
            // Frecuencia baja no penaliza: los portátiles eficientes también rinden.
            reasons.Add($"Frecuencia base baja ({hardware.Cpu.MaxClockMhz.Value} MHz)");
        }

        // Memoria instalada.
        var memoryGb = hardware.TotalMemoryBytes.HasValue
            ? hardware.TotalMemoryBytes.Value / 1024d / 1024d / 1024d
            : 0;
        var ramScore = memoryGb switch
        {
            <= 0 => 0,
            < 4 => 0,
            < 6 => 1,
            < 8 => 2,
            < 12 => 3,
            < 16 => 4,
            < 24 => 5,
            < 32 => 6,
            _ => 7
        };
        score += ramScore;
        reasons.Add(memoryGb > 0 ? $"{memoryGb:0.#} GB de RAM (+{ramScore})" : "Memoria no disponible (+0)");

        // Almacenamiento del sistema.
        var isSsd = hardware.SystemDiskIsSsd;
        var storageScore = isSsd ? 3 : 0;
        score += storageScore;
        reasons.Add(isSsd ? "Sistema en SSD (+3)" : "Sistema sin SSD detectado (+0)");

        // Gráfica dedicada: memoria de vídeo como aproximación verificable.
        var gpu = hardware.Gpus.FirstOrDefault();
        var dedicatedBytes = gpu?.MemoryBytes;
        var hasDedicated = dedicatedBytes is { HasValue: true } && dedicatedBytes.Value >= 1L * 1024 * 1024 * 1024;
        var gpuScore = dedicatedBytes is { HasValue: true }
            ? dedicatedBytes.Value switch
            {
                >= 8L * 1024 * 1024 * 1024 => 5,
                >= 6L * 1024 * 1024 * 1024 => 4,
                >= 4L * 1024 * 1024 * 1024 => 3,
                >= 2L * 1024 * 1024 * 1024 => 2,
                _ => 1
            }
            : 0;
        score += gpuScore;
        if (gpu is not null)
        {
            reasons.Add(hasDedicated
                ? $"{gpu.Name} con memoria dedicada (+{gpuScore})"
                : $"{gpu.Name} sin memoria dedicada fiable (+{gpuScore})");
        }
        else
        {
            reasons.Add("Gráfica no disponible (+0)");
        }

        var tier = score switch
        {
            <= 2 => HardwareTier.VeryLowEnd,
            <= 5 => HardwareTier.LowEnd,
            <= 9 => HardwareTier.EntryLevel,
            <= 15 => HardwareTier.MidRange,
            <= 18 => HardwareTier.HighEnd,
            _ => HardwareTier.Extreme
        };

        var refresh = hardware.Monitors
            .Where(m => m.CurrentRefreshHz.HasValue)
            .Select(m => m.CurrentRefreshHz.Value)
            .DefaultIfEmpty(0)
            .Max();

        var suggested = (tier, hasDedicated, isSsd, refresh) switch
        {
            (HardwareTier.VeryLowEnd, _, _, _) => "ULTRA LOW-END",
            (HardwareTier.LowEnd, _, false, _) => "OLD PC",
            (HardwareTier.LowEnd, _, true, _) => "LOW-END",
            (HardwareTier.EntryLevel, _, _, _) => "OFFICE PC",
            (HardwareTier.MidRange, true, _, >= 120) => "BUDGET GAMING",
            (HardwareTier.MidRange, _, _, _) => "MID-RANGE",
            (HardwareTier.HighEnd, _, _, >= 144) => "COMPETITIVE GAMING",
            (HardwareTier.HighEnd, _, _, _) => "HIGH-END",
            _ => "EXTREME PERFORMANCE"
        };

        return new HardwareClassification(
            tier,
            score,
            20,
            Math.Round(memoryGb, 1),
            hasDedicated,
            isSsd,
            reasons,
            suggested);
    }
}
