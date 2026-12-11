namespace CloudModz.Updater;

/// <summary>Punto de entrada: transforma cualquier resultado en un código de salida y un informe.</summary>
internal static class UpdaterApplication
{
    public static int Run(string[] args)
    {
        ConsoleBridge.Attach();
        var startedUtc = DateTimeOffset.UtcNow;
        var paths = UpdatePaths.Discover();
        var log = new UpdaterLog(paths);
        var options = CommandLine.Parse(args);
        var report = new UpdateReport
        {
            StartedUtc = startedUtc,
            LogFile = log.FilePath,
            TargetPath = options.TargetPath ?? string.Empty,
            ToVersion = options.Version ?? string.Empty
        };

        log.Info("CloudModzUpdater iniciado: " + string.Join(' ', args.Select(Redact)));

        if (options.Command == UpdaterCommand.Ayuda || options.Error is not null)
        {
            return WriteUsage(options, report, paths, log, CommandLine.FindReportPath(args));
        }

        var exitCode = 1;
        try
        {
            var engine = new UpdaterEngine(options, paths, log, report);
            exitCode = options.Command switch
            {
                UpdaterCommand.Aplicar => engine.Apply(),
                UpdaterCommand.Revertir => engine.Rollback(),
                UpdaterCommand.Verificar => engine.Verify(),
                _ => 64
            };
        }
        catch (UpdaterException ex)
        {
            exitCode = ex.ExitCode;
            report.Step = ex.Step;
            report.Message = ex.Message;
            log.Error(ex.Message, ex);
        }
        catch (Exception ex)
        {
            exitCode = 1;
            report.Step = "interno";
            report.Message = "Error inesperado del actualizador: " + ex.Message;
            log.Error(report.Message, ex);
        }
        finally
        {
            report.FinishedUtc = DateTimeOffset.UtcNow;
            report.ExitCode = exitCode;
            report.Ok = exitCode == 0;
            report.Success = report.Ok;
            ReportWriter.Write(report, options.ReportPath, paths, log, writeLastUpdate: true);
            log.Info($"CloudModzUpdater terminó con código {exitCode}: {report.Message}");
        }

        return exitCode;
    }

    private static int WriteUsage(
        UpdaterOptions options,
        UpdateReport report,
        UpdatePaths paths,
        UpdaterLog log,
        string? reportHint)
    {
        report.Step = "argumentos";
        report.ExitCode = CommandLine.UsageExitCode;
        report.Ok = false;
        report.Success = false;
        report.FinishedUtc = DateTimeOffset.UtcNow;
        report.Message = options.Error ?? "Ayuda solicitada.";

        if (options.Error is not null)
        {
            log.Error(options.Error);
            TryWriteError("Error: " + options.Error);
        }

        TryWrite(CommandLine.Usage);

        // Un error de uso se deja en last-update.json (la ayuda no, porque no es una operación).
        ReportWriter.Write(report, options.ReportPath ?? reportHint, paths, log, writeLastUpdate: options.Error is not null);
        return CommandLine.UsageExitCode;
    }

    private static void TryWrite(string text)
    {
        try
        {
            Console.Out.WriteLine(text);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Sin consola disponible: el código de salida sigue siendo la respuesta.
        }
    }

    private static void TryWriteError(string text)
    {
        try
        {
            Console.Error.WriteLine(text);
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // Sin consola disponible.
        }
    }

    /// <summary>El hash completo no se escribe en el log; basta con identificar la operación.</summary>
    private static string Redact(string argument) =>
        argument.Length == 64 && argument.All(Uri.IsHexDigit) ? argument[..8] + "…" : argument;
}
