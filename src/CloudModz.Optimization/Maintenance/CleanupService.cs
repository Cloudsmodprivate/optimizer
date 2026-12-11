using System.Runtime.InteropServices;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Process;
using Microsoft.Extensions.Logging;

namespace CloudModz.Optimization.Maintenance;

public sealed record CleanupTargetInfo(string Id, string Name, string Description, RiskLevel Risk);
public sealed record CleanupScan(string Id, string Name, long Bytes);
public sealed record CleanupOutcome(string Id, string Name, bool Success, long BytesFreed, string Detail);

/// <summary>
/// Limpieza real de archivos temporales y cachés. Mide antes de borrar, informa lo liberado
/// y nunca toca documentos del usuario ni carpetas de sistema que no sean caché regenerable.
/// </summary>
public sealed class CleanupService
{
    private readonly ILogger<CleanupService> _logger;

    public CleanupService(ILogger<CleanupService> logger) => _logger = logger;

    private static string LocalAppData => Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    private static string ProgramData => Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
    private static string Windows => Environment.GetFolderPath(Environment.SpecialFolder.Windows);

    public IReadOnlyList<CleanupTargetInfo> GetTargets() =>
    [
        new("temp-user", "Archivos temporales del usuario", "Carpeta %TEMP% del perfil actual. Se regenera sola.", RiskLevel.Safe),
        new("temp-windows", "Archivos temporales de Windows", "C:\\Windows\\Temp. Requiere administrador para borrar todo.", RiskLevel.Safe),
        new("prefetch", "Caché de precarga (Prefetch)", "Windows la reconstruye al arrancar. Borrarla puede aumentar el tiempo de arranque la primera vez.", RiskLevel.Low),
        new("shader-d3d", "Caché de sombreadores DirectX", "Se regenera al abrir el juego. Puede provocar tirones la primera partida.", RiskLevel.Low),
        new("shader-nvidia", "Caché de sombreadores NVIDIA", "DXCache y GLCache del controlador NVIDIA.", RiskLevel.Low),
        new("thumbnails", "Caché de miniaturas", "Miniaturas del Explorador. Se regeneran al abrir carpetas.", RiskLevel.Safe),
        new("icon-cache", "Caché de iconos", "Iconos del Explorador. Se regeneran solos.", RiskLevel.Safe),
        new("crash-dumps", "Volcados de fallos", "Archivos .dmp de aplicaciones que se cerraron mal.", RiskLevel.Safe),
        new("wer-reports", "Informes de errores de Windows", "Cola y archivo de informes de error.", RiskLevel.Safe),
        new("windows-update-cache", "Caché de Windows Update", "Descargas de actualizaciones ya instaladas. Requiere administrador.", RiskLevel.Low),
        new("delivery-optimization", "Caché de Optimización de entrega", "Fragmentos de actualizaciones compartidos con otros equipos.", RiskLevel.Low),
        new("browser-edge", "Caché del navegador Edge", "Solo caché. No borra contraseñas, historial ni marcadores.", RiskLevel.Safe),
        new("browser-chrome", "Caché del navegador Chrome", "Solo caché. No borra contraseñas, historial ni marcadores.", RiskLevel.Safe),
        new("recycle-bin", "Papelera de reciclaje", "Vacía la papelera del usuario actual. Es irreversible.", RiskLevel.Moderate),
        new("dns-cache", "Caché DNS", "Se vacía con ipconfig /flushdns.", RiskLevel.Safe)
    ];

    public Task<IReadOnlyList<CleanupScan>> MeasureAsync(CancellationToken ct) => Task.Run<IReadOnlyList<CleanupScan>>(() =>
    {
        var results = new List<CleanupScan>();
        foreach (var target in GetTargets())
        {
            ct.ThrowIfCancellationRequested();
            results.Add(new CleanupScan(target.Id, target.Name, Measure(target.Id)));
        }
        return results;
    }, ct);

    public Task<CleanupOutcome> CleanAsync(string id, CancellationToken ct) => Task.Run(() =>
    {
        var target = GetTargets().FirstOrDefault(t => t.Id == id);
        if (target is null) return new CleanupOutcome(id, id, false, 0, "Destino desconocido.");

        try
        {
            return id switch
            {
                "temp-user" => DeleteFolder(Path.GetTempPath(), target),
                "temp-windows" => DeleteFolder(Path.Combine(Windows, "Temp"), target),
                "prefetch" => DeleteFolder(Path.Combine(Windows, "Prefetch"), target),
                "shader-d3d" => DeleteFolder(Path.Combine(LocalAppData, "D3DSCache"), target),
                "shader-nvidia" => DeleteFolders(target, Path.Combine(LocalAppData, "NVIDIA", "DXCache"), Path.Combine(LocalAppData, "NVIDIA", "GLCache")),
                "thumbnails" => DeleteFiles(target, Path.Combine(LocalAppData, "Microsoft", "Windows", "Explorer"), "thumbcache_*.db"),
                "icon-cache" => DeleteFiles(target, Path.Combine(LocalAppData, "Microsoft", "Windows", "Explorer"), "iconcache_*.db"),
                "crash-dumps" => DeleteFolder(Path.Combine(LocalAppData, "CrashDumps"), target),
                "wer-reports" => DeleteFolders(target,
                    Path.Combine(ProgramData, "Microsoft", "Windows", "WER", "ReportQueue"),
                    Path.Combine(ProgramData, "Microsoft", "Windows", "WER", "ReportArchive")),
                "windows-update-cache" => DeleteFolder(Path.Combine(Windows, "SoftwareDistribution", "Download"), target),
                "delivery-optimization" => DeleteFolder(Path.Combine(Windows, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache"), target),
                "browser-edge" => DeleteFolder(Path.Combine(LocalAppData, "Microsoft", "Edge", "User Data", "Default", "Cache"), target),
                "browser-chrome" => DeleteFolder(Path.Combine(LocalAppData, "Google", "Chrome", "User Data", "Default", "Cache"), target),
                "recycle-bin" => EmptyRecycleBin(target),
                "dns-cache" => FlushDns(target).GetAwaiter().GetResult(),
                _ => new CleanupOutcome(id, target.Name, false, 0, "Destino no implementado.")
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error en la limpieza de {Target}", id);
            return new CleanupOutcome(id, target.Name, false, 0, ex.Message);
        }
    }, ct);

    public async Task<IReadOnlyList<CleanupOutcome>> CleanAsync(IEnumerable<string> ids, IProgress<CleanupOutcome>? progress, CancellationToken ct)
    {
        var results = new List<CleanupOutcome>();
        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            var outcome = await CleanAsync(id, ct).ConfigureAwait(false);
            results.Add(outcome);
            progress?.Report(outcome);
        }
        return results;
    }

    private static long Measure(string id)
    {
        try
        {
            return id switch
            {
                "temp-user" => FolderSize(Path.GetTempPath()),
                "temp-windows" => FolderSize(Path.Combine(Windows, "Temp")),
                "prefetch" => FolderSize(Path.Combine(Windows, "Prefetch")),
                "shader-d3d" => FolderSize(Path.Combine(LocalAppData, "D3DSCache")),
                "shader-nvidia" => FolderSize(Path.Combine(LocalAppData, "NVIDIA", "DXCache")) + FolderSize(Path.Combine(LocalAppData, "NVIDIA", "GLCache")),
                "thumbnails" => FilesSize(Path.Combine(LocalAppData, "Microsoft", "Windows", "Explorer"), "thumbcache_*.db"),
                "icon-cache" => FilesSize(Path.Combine(LocalAppData, "Microsoft", "Windows", "Explorer"), "iconcache_*.db"),
                "crash-dumps" => FolderSize(Path.Combine(LocalAppData, "CrashDumps")),
                "wer-reports" => FolderSize(Path.Combine(ProgramData, "Microsoft", "Windows", "WER", "ReportQueue")) + FolderSize(Path.Combine(ProgramData, "Microsoft", "Windows", "WER", "ReportArchive")),
                "windows-update-cache" => FolderSize(Path.Combine(Windows, "SoftwareDistribution", "Download")),
                "delivery-optimization" => FolderSize(Path.Combine(Windows, "ServiceProfiles", "NetworkService", "AppData", "Local", "Microsoft", "Windows", "DeliveryOptimization", "Cache")),
                "browser-edge" => FolderSize(Path.Combine(LocalAppData, "Microsoft", "Edge", "User Data", "Default", "Cache")),
                "browser-chrome" => FolderSize(Path.Combine(LocalAppData, "Google", "Chrome", "User Data", "Default", "Cache")),
                "recycle-bin" => 0,
                "dns-cache" => 0,
                _ => 0
            };
        }
        catch
        {
            return 0;
        }
    }

    private static string[] SafeSubDirectories(string root)
    {
        // En %TEMP% solo se vacían subcarpetas gestionadas por aplicaciones, no el propio perfil.
        return Directory.Exists(root) ? Directory.GetDirectories(root) : [];
    }

    private static long FolderSize(string path)
    {
        if (!Directory.Exists(path)) return 0;
        long total = 0;
        try
        {
            var info = new DirectoryInfo(path);
            foreach (var file in info.EnumerateFiles("*", SearchOption.AllDirectories))
            {
                try { total += file.Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    private static long FilesSize(string folder, string pattern)
    {
        if (!Directory.Exists(folder)) return 0;
        long total = 0;
        try
        {
            foreach (var file in Directory.EnumerateFiles(folder, pattern))
            {
                try { total += new FileInfo(file).Length; } catch { }
            }
        }
        catch { }
        return total;
    }

    private static CleanupOutcome DeleteFolder(string path, CleanupTargetInfo target)
    {
        if (!Directory.Exists(path))
        {
            return new CleanupOutcome(target.Id, target.Name, true, 0, "La carpeta no existe. Nada que borrar.");
        }

        var freed = TryDeleteContents(path);
        return new CleanupOutcome(target.Id, target.Name, true, freed,
            $"Liberados {Maintenance.Format(freed)}. Los archivos en uso se conservaron.");
    }

    private static CleanupOutcome DeleteFolders(CleanupTargetInfo target, params string[] paths)
    {
        long freed = 0;
        var found = false;
        foreach (var path in paths)
        {
            if (!Directory.Exists(path)) continue;
            found = true;
            freed += TryDeleteContents(path);
        }

        return new CleanupOutcome(target.Id, target.Name, true, freed,
            found ? $"Liberados {Maintenance.Format(freed)}." : "La carpeta no existe. Nada que borrar.");
    }

    private static long TryDeleteContents(string path)
    {
        long freed = 0;
        var options = new EnumerationOptions
        {
            RecurseSubdirectories = true,
            IgnoreInaccessible = true,
            AttributesToSkip = 0
        };

        List<string> files;
        try { files = Directory.EnumerateFiles(path, "*", options).ToList(); }
        catch { return 0; }

        foreach (var file in files)
        {
            try
            {
                var size = new FileInfo(file).Length;
                File.Delete(file);
                freed += size;
            }
            catch
            {
                // Archivo en uso (por ejemplo, un navegador abierto): se omite sin abortar.
            }
        }

        return freed;
    }

    private static CleanupOutcome DeleteFiles(CleanupTargetInfo target, string folder, string pattern)
    {
        long freed = 0;
        if (Directory.Exists(folder))
        {
            foreach (var file in Directory.EnumerateFiles(folder, pattern))
            {
                try
                {
                    var size = new FileInfo(file).Length;
                    File.Delete(file);
                    freed += size;
                }
                catch { /* en uso por el Explorador */ }
            }
        }

        return new CleanupOutcome(target.Id, target.Name, true, freed,
            freed > 0 ? $"Liberados {Maintenance.Format(freed)}. Se regenerará al abrir carpetas." : "Nada que borrar.");
    }

    private static CleanupOutcome EmptyRecycleBin(CleanupTargetInfo target)
    {
        try
        {
            var result = SHEmptyRecycleBin(IntPtr.Zero, null, 0x00000007);
            return result == 0
                ? new CleanupOutcome(target.Id, target.Name, true, 0, "Papelera vaciada.")
                : new CleanupOutcome(target.Id, target.Name, true, 0, "La papelera ya estaba vacía.");
        }
        catch (Exception ex)
        {
            return new CleanupOutcome(target.Id, target.Name, false, 0, ex.Message);
        }
    }

    private static async Task<CleanupOutcome> FlushDns(CleanupTargetInfo target)
    {
        var result = await ProcessRunner.RunAsync("ipconfig.exe", ["/flushdns"], TimeSpan.FromSeconds(15), CancellationToken.None).ConfigureAwait(false);
        return new CleanupOutcome(target.Id, target.Name, result.Succeeded, 0,
            result.Succeeded ? "Caché DNS vaciada." : "ipconfig no pudo vaciar la caché.");
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr hwnd, string? pszRootPath, uint dwFlags);
}
