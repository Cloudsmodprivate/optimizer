using System.Diagnostics;
using System.Reflection;
using CloudModz.Update.Versioning;

namespace CloudModz.Update;

/// <summary>
/// Versión e identidad del proceso instalado. La versión que se muestra y se compara es la del
/// ensamblado del ejecutable (FileVersion), no una constante del código.
/// </summary>
public static class ApplicationInfo
{
    private static readonly Lazy<string> LazyVersion = new(ReadVersion);

    /// <summary>Versión del ejecutable en ejecución, en formato SemVer sin metadatos.</summary>
    public static string Version => LazyVersion.Value;

    public static SemVer SemanticVersion =>
        SemVer.TryParse(Version, out var semver) ? semver : new SemVer(1, 0, 0);

    public static string DefaultUserAgent => "CloudModzOptimizer/" + Version;

    /// <summary>Ruta del ejecutable actual. Null en pruebas o en alojamientos sin EXE propio.</summary>
    public static string? ExecutablePath => ResolveExecutablePath();

    /// <summary>
    /// Ejecutable propio: el proceso si es la aplicación, o el ensamblado de entrada cuando se ejecuta
    /// alojada por <c>dotnet</c>. Así la carpeta de actualizaciones nunca apunta al host del runtime.
    /// </summary>
    private static string? ResolveExecutablePath()
    {
        try
        {
            var processPath = Environment.ProcessPath;
            if (string.IsNullOrEmpty(processPath)) return null;

            if (!string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet", StringComparison.OrdinalIgnoreCase))
                return processPath;

            var assemblyPath = Assembly.GetEntryAssembly()?.Location;
            return string.IsNullOrEmpty(assemblyPath) ? processPath : assemblyPath;
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or NotSupportedException or IOException)
        {
            return null;
        }
    }

    /// <summary>Carpeta persistente de datos: %LOCALAPPDATA%\CloudModz\Optimizer.</summary>
    public static string DataDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "CloudModz", "Optimizer");

    /// <summary>Carpeta de actualizaciones: descargas, copias de seguridad e historial.</summary>
    public static string UpdatesDirectory => Path.Combine(DataDirectory, "updates");

    private static string ReadVersion()
    {
        try
        {
            var path = Environment.ProcessPath;
            if (!string.IsNullOrEmpty(path))
            {
                var info = FileVersionInfo.GetVersionInfo(path);
                if (SemVer.TryParse(info.FileVersion, out var fileVersion)) return fileVersion.ToString();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // Sin acceso al EXE se usa la versión del ensamblado.
        }

        var assembly = Assembly.GetEntryAssembly() ?? typeof(ApplicationInfo).Assembly;
        var version = assembly.GetName().Version ?? new Version(1, 0, 0);
        return new SemVer(version.Major, Math.Max(0, version.Minor), Math.Max(0, version.Build)).ToString();
    }
}
