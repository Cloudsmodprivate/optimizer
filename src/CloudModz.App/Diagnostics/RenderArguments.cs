using System.IO;

namespace CloudModz.App.Diagnostics;

public static class RenderArguments
{
    /// <summary>Devuelve la carpeta destino si se pidió el modo de captura de vistas.</summary>
    public static string? GetOutputDirectory(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!args[i].Equals("--render", StringComparison.OrdinalIgnoreCase)) continue;

            if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return Path.GetFullPath(args[i + 1]);
            }

            return Path.Combine(AppContext.BaseDirectory, "captures");
        }

        return null;
    }
}
