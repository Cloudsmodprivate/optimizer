namespace CloudModz.Update.Install;

/// <summary>Contrato con CloudModzUpdater.exe, que vive fuera de este ensamblado.</summary>
public interface IUpdaterLauncher
{
    bool IsAvailable { get; }

    string? Path { get; }

    /// <summary>Arranca el updater con <c>--apply</c> y espera a que termine el proceso padre.</summary>
    Task<ApplyResult> StartAsync(ApplyRequest request, CancellationToken cancellationToken);
}

/// <summary>Parámetros exactos de la línea de comandos del updater.</summary>
public sealed record ApplyRequest(
    string NewExecutablePath,
    string TargetPath,
    string BackupDirectory,
    string Sha256,
    string ExpectedVersion,
    int ParentProcessId,
    string RestartExecutablePath,
    string? ReportPath,
    string? UpdaterPath)
{
    public IReadOnlyList<string> ToArguments()
    {
        var args = new List<string>
        {
            "--apply",
            "--file", NewExecutablePath,
            "--target", TargetPath,
            "--backup", BackupDirectory,
            "--hash", Sha256,
            "--version", ExpectedVersion,
            "--restart", RestartExecutablePath,
            "--parent-pid", ParentProcessId.ToString(System.Globalization.CultureInfo.InvariantCulture)
        };

        if (!string.IsNullOrWhiteSpace(ReportPath)) args.AddRange(["--report", ReportPath]);
        return args;
    }
}

/// <summary>Resultado del updater. Se lee de su <c>--report</c> JSON; si no existe, se deduce del proceso.</summary>
public sealed record ApplyResult(bool Success, string Message, bool RolledBack, string? Detail)
{
    public static ApplyResult Fail(string message) => new(false, message, false, null);
}
