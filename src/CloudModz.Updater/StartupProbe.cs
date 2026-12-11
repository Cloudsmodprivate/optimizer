using System.Diagnostics;

namespace CloudModz.Updater;

/// <summary>
/// Arranca la versión nueva y espera hasta 60 s a una ventana, a un proceso vivo al final del plazo o
/// al centinela <c>startup-ok-&lt;versión&gt;.json</c> que puede escribir el cliente.
/// </summary>
internal static class StartupProbe
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

    public static bool Wait(string executable, string version, UpdatePaths paths, UpdaterLog log)
    {
        if (!File.Exists(executable))
        {
            log.Error("No existe el ejecutable que se debe reiniciar: " + executable);
            return false;
        }

        var startedUtc = DateTimeOffset.UtcNow;
        var sentinel = paths.StartupSentinel(version);
        Process? process;

        try
        {
            var startInfo = new ProcessStartInfo(executable)
            {
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executable) ?? AppContext.BaseDirectory
            };
            process = Process.Start(startInfo);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            log.Error("No se pudo iniciar la versión nueva: " + ex.Message, ex);
            return false;
        }

        if (process is null)
        {
            log.Error("Windows no devolvió un proceso al iniciar la versión nueva.");
            return false;
        }

        using (process)
        {
            var deadline = DateTime.UtcNow + Timeout;
            while (DateTime.UtcNow < deadline)
            {
                if (FreshSentinelExists(sentinel, startedUtc))
                {
                    log.Info("Centinela de arranque correcto detectado: " + sentinel);
                    return true;
                }

                try
                {
                    process.Refresh();
                    if (process.HasExited)
                    {
                        log.Error($"La versión nueva terminó con código {process.ExitCode} durante el arranque.");
                        return false;
                    }

                    if (process.MainWindowHandle != IntPtr.Zero)
                    {
                        log.Info("La versión nueva ya tiene ventana principal.");
                        return true;
                    }

                    if (process.WaitForInputIdle(100))
                    {
                        log.Info("La versión nueva alcanzó el estado de entrada inactiva.");
                        return true;
                    }
                }
                catch (InvalidOperationException)
                {
                    log.Error("El proceso de la versión nueva dejó de ser accesible durante el arranque.");
                    return false;
                }
                catch (System.ComponentModel.Win32Exception)
                {
                    // Un proceso sin interfaz no permite WaitForInputIdle; se sigue esperando.
                }

                Thread.Sleep(PollInterval);
            }

            try
            {
                process.Refresh();
                if (!process.HasExited)
                {
                    log.Info("La versión nueva sigue viva al terminar la espera de arranque.");
                    return true;
                }

                log.Error($"La versión nueva terminó con código {process.ExitCode} antes de consolidar el arranque.");
                return false;
            }
            catch (InvalidOperationException)
            {
                return false;
            }
        }
    }

    private static bool FreshSentinelExists(string path, DateTimeOffset startedUtc)
    {
        try
        {
            if (!File.Exists(path)) return false;
            // Un centinela viejo de la misma versión no puede dar por bueno un arranque actual.
            return File.GetLastWriteTimeUtc(path) >= startedUtc.UtcDateTime.AddSeconds(-2);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
