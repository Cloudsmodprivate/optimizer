using CloudModz.Core.Models;

namespace CloudModz.Optimization.Catalog;

public static partial class TweakCatalog
{
    private const string FileSystemKey = @"SYSTEM\CurrentControlSet\Control\FileSystem";

    private static IEnumerable<TweakDefinition> StorageTweaks()
    {
        yield return TweakBuilder.Create("storage.trim-on", "Asegurar TRIM activo", TweakCategory.SsdOptimization)
            .About("Pone DisableDeleteNotify en 0, el valor que habilita TRIM para SSD.")
            .Why("Mantiene el rendimiento del SSD a largo plazo. Si ya está activo, no cambia nada.")
            .WithRisk(RiskLevel.Safe)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .Requires(CompatibilityRequirement.SsdOnly)
            .DwordMachine(FileSystemKey, "DisableDeleteNotify", 0)
            .Build();

        yield return TweakBuilder.Create("storage.8dot3-off", "Desactivar nombres cortos 8.3", TweakCategory.DiskOptimization)
            .About("Pone NtfsDisable8dot3NameCreation en 1: NTFS deja de crear nombres alternativos de 8.3.")
            .Why("Menos entradas de directorio y creación de archivos algo más rápida.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(FileSystemKey, "NtfsDisable8dot3NameCreation", 1)
            .Build();

        yield return TweakBuilder.Create("storage.last-access-off", "Desactivar registro de último acceso", TweakCategory.DiskOptimization)
            .About("Pone NtfsDisableLastAccessUpdate en 1: NTFS deja de anotar la fecha de último acceso a cada archivo.")
            .Why("Elimina escrituras de metadatos en cada lectura. Notable en HDD y en discos muy cargados.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(FileSystemKey, "NtfsDisableLastAccessUpdate", 1)
            .Build();

        yield return TweakBuilder.Create("storage.long-paths", "Activar rutas largas", TweakCategory.DiskOptimization)
            .About("Pone LongPathsEnabled en 1 para permitir rutas de más de 260 caracteres.")
            .Why("Evita errores al descomprimir o sincronizar carpetas con rutas profundas.")
            .WithRisk(RiskLevel.Low)
            .InProfiles(TweakProfile.Balanced, TweakProfile.Gaming, TweakProfile.Performance)
            .DwordMachine(FileSystemKey, "LongPathsEnabled", 1)
            .Build();

        yield return TweakBuilder.Create("storage.defrag-schedule", "Desactivar desfragmentación programada", TweakCategory.DiskOptimization)
            .About("Deshabilita la tarea programada ScheduledDefrag de Optimizar unidades.")
            .Why("Evita el proceso de mantenimiento en segundo plano. El TRIM de SSD no depende de esta tarea.")
            .WithRisk(RiskLevel.Moderate)
            .InProfiles(TweakProfile.Performance)
            .ScheduledTask(@"\Microsoft\Windows\Defrag\ScheduledDefrag", enable: false)
            .Build();
    }
}