using System.Text.Json;

namespace CloudModz.Updater;

/// <summary>Informe único de la operación. Incluye los campos del contrato y dos alias que lee el cliente.</summary>
internal sealed class UpdateReport
{
    public bool Ok { get; set; }

    public int ExitCode { get; set; }

    public string Step { get; set; } = "inicio";

    public string Message { get; set; } = string.Empty;

    public string FromVersion { get; set; } = string.Empty;

    public string ToVersion { get; set; } = string.Empty;

    public string TargetPath { get; set; } = string.Empty;

    public string BackupPath { get; set; } = string.Empty;

    public DateTimeOffset StartedUtc { get; set; }

    public DateTimeOffset FinishedUtc { get; set; }

    public string LogFile { get; set; } = string.Empty;

    /// <summary>Alias de <see cref="Ok"/>: <c>UpdaterLauncher.ReadReport</c> acepta ambos nombres.</summary>
    public bool Success { get; set; }

    /// <summary>Indica que se restauró la versión anterior tras un fallo.</summary>
    public bool RolledBack { get; set; }
}

internal static class ReportWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    public static void Write(UpdateReport report, string? reportPath, UpdatePaths paths, UpdaterLog log, bool writeLastUpdate)
    {
        report.Success = report.Ok;

        var targets = new List<string>();
        if (!string.IsNullOrWhiteSpace(reportPath)) targets.Add(reportPath);
        if (writeLastUpdate) targets.Add(paths.LastUpdateFile);

        foreach (var target in targets.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            WriteOne(report, target, log);
        }
    }

    private static void WriteOne(UpdateReport report, string destination, UpdaterLog log)
    {
        try
        {
            var full = Path.GetFullPath(destination);
            var directory = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

            var temporary = full + ".tmp";
            File.WriteAllText(temporary, JsonSerializer.Serialize(report, Options));
            File.Move(temporary, full, overwrite: true);
            log.Info("Informe escrito: " + full);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            log.Warn("No se pudo escribir el informe «" + destination + "»: " + ex.Message);
        }
    }
}
