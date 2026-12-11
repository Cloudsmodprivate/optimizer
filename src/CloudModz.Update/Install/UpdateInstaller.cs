using System.Diagnostics;
using System.Text.Json;
using CloudModz.Update.Versioning;

namespace CloudModz.Update.Install;

/// <summary>
/// Prepara e instala versiones sin reemplazar nunca un archivo en uso: descarga y verifica, deja una
/// copia de seguridad en <c>updates\backup\&lt;versión&gt;\</c> y delega el intercambio atómico en
/// CloudModzUpdater.exe. Cada intento queda en el historial.
/// </summary>
public sealed class UpdateInstaller : IUpdateInstaller
{
    public const string MainExecutableName = "CloudModzOptimizer.exe";

    private static readonly JsonSerializerOptions BackupOptions = new() { WriteIndented = true };

    private readonly IUpdateDownloader _downloader;
    private readonly IUpdaterLauncher _updater;
    private readonly UpdateHistoryStore _history;
    private readonly string _backupRoot;
    private string? _executablePath;
    private readonly int _processId;

    public UpdateInstaller(
        IUpdateDownloader downloader,
        IUpdaterLauncher updater,
        UpdateHistoryStore? history = null,
        string? backupRoot = null,
        string? executablePath = null,
        int? processId = null)
    {
        _downloader = downloader;
        _updater = updater;
        _history = history ?? new UpdateHistoryStore();
        _backupRoot = backupRoot ?? Path.Combine(ApplicationInfo.UpdatesDirectory, "backup");
        _executablePath = executablePath;
        _processId = processId ?? Environment.ProcessId;
    }

    public string ExecutablePath => ResolveExecutablePath()
        ?? throw new InvalidOperationException("No hay un ejecutable propio que actualizar.");

    /// <summary>Updater ubicado junto al ejecutable que se está actualizando.</summary>
    public string? UpdaterPath => _updater.Path;

    /// <summary>
    /// Tras instalar, el ejecutable se movió a la copia de seguridad: se vuelve a calcular su ruta para
    /// que la restauración sepa dónde colocarlo.
    /// </summary>
    public void RefreshExecutablePath() => _executablePath = ResolveExecutablePath();

    public string BackupRoot => _backupRoot;

    /// <summary>
    /// Ejecutable a reemplazar. Si la ruta configurada ya no existe (se movió a la copia de seguridad) se
    /// vuelve a leer la del proceso, para que cada intento apunte al archivo que hay ahora en su sitio.
    /// </summary>
    private string? ResolveExecutablePath()
    {
        if (_executablePath is { Length: > 0 } configured && File.Exists(configured)) return configured;
        return ApplicationInfo.ExecutablePath;
    }

    public async Task<PreparedUpdate> PrepareAsync(
        string sourceUrl,
        string version,
        long? sizeBytes,
        string expectedSha256,
        IProgress<DownloadProgress>? progress,
        CancellationToken cancellationToken)
    {
        var download = await _downloader.DownloadAsync(sourceUrl, version, sizeBytes, expectedSha256, progress, cancellationToken)
            .ConfigureAwait(false);

        if (!download.Ok || download.Path is null || download.Sha256 is null)
        {
            var verification = download.Verification ?? new VerificationResult(VerificationStatus.Missing, download.Message);
            return new PreparedUpdate(version, string.Empty, download.Sha256 ?? string.Empty, verification);
        }

        return new PreparedUpdate(version, download.Path, download.Sha256, download.Verification!);
    }

    public async Task<PreparedUpdate> PrepareFromBackupAsync(string backupVersion, CancellationToken cancellationToken)
    {
        var directory = BackupDirectory(backupVersion);
        var entry = ReadManifest(directory);
        if (entry is null || !File.Exists(entry.ExecutablePath))
            return new PreparedUpdate(backupVersion, string.Empty, string.Empty,
                new VerificationResult(VerificationStatus.Missing, "La copia de seguridad no existe o está incompleta."));

        var actual = await UpdateDownloader.Sha256Async(entry.ExecutablePath, cancellationToken).ConfigureAwait(false);
        if (!string.Equals(actual, entry.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            return new PreparedUpdate(backupVersion, string.Empty, actual,
                new VerificationResult(VerificationStatus.HashMismatch, "La copia de seguridad está dañada y no se puede reinstalar.", actual));
        }

        var info = FileVersionInfo.GetVersionInfo(entry.ExecutablePath);
        return new PreparedUpdate(entry.Version, entry.ExecutablePath, actual,
            new VerificationResult(VerificationStatus.Verified,
                $"Copia de seguridad íntegra ({entry.Version}, {info.FileVersion}).", actual, false, null, info.FileVersion));
    }

    public Task<InstallResult> InstallAsync(PreparedUpdate prepared, CancellationToken cancellationToken)
        => InstallCoreAsync(prepared, cancellationToken);

    /// <summary>
    /// Instala desde una carpeta temporal o restaura desde la carpeta de copias. Es un único flujo para
    /// que restaurar no repita el respaldo del ejecutable que ya está en la copia.
    /// </summary>
    private async Task<InstallResult> InstallCoreAsync(PreparedUpdate prepared, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(prepared);

        if (!prepared.Verification.Ok || string.IsNullOrEmpty(prepared.NewExecutablePath))
        {
            return new InstallResult(InstallStatus.Failed, prepared.Verification.Message, null, null);
        }

        if (!_updater.IsAvailable)
        {
            const string message = "No se encontró CloudModzUpdater.exe junto al programa. Descarga el paquete completo de la versión nueva.";
            Record("restore", false, prepared.Version, prepared.Sha256, message, null);
            return new InstallResult(InstallStatus.Unavailable, message, null, null);
        }

        var target = ExecutablePath;

        // Restaurar una copia no puede respaldar el ejecutable actual: desplazaría la propia copia que se
        // está aplicando. Se instala en el sitio y la copia de seguridad se conserva intacta.
        var restoring = IsInsideBackup(prepared.NewExecutablePath);
        var backupDirectory = restoring
            ? BackupDirectory(Path.GetFileName(Path.GetDirectoryName(prepared.NewExecutablePath) ?? string.Empty))
            : BackupDirectory(prepared.Version);
        var backupPath = restoring ? prepared.NewExecutablePath : string.Empty;

        if (!restoring)
        {
            try
            {
                backupPath = BackupCurrent(backupDirectory, target, prepared.Sha256, prepared.Version);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                var message = "No se pudo crear la copia de seguridad antes de actualizar: " + ex.Message;
                Record("install", false, prepared.Version, prepared.Sha256, message, null);
                return new InstallResult(InstallStatus.Failed, message, null, null);
            }
        }

        var reportPath = Path.Combine(backupDirectory, "apply-report.json");
        var request = new ApplyRequest(
            prepared.NewExecutablePath,
            target,
            backupDirectory,
            prepared.Sha256,
            prepared.Version,
            _processId,
            target,
            reportPath,
            _updater.Path);

        var result = await _updater.StartAsync(request, cancellationToken).ConfigureAwait(false);
        var status = result.Success ? InstallStatus.Applied : result.RolledBack ? InstallStatus.RolledBack : InstallStatus.Failed;

        Record(restoring ? "restore" : "install", result.Success, prepared.Version, prepared.Sha256, result.Message, backupPath);
        return new InstallResult(status, result.Message, backupPath, result.Detail);
    }

    public async Task<InstallResult> ApplyBackupAsync(string backupVersion, CancellationToken cancellationToken)
    {
        var prepared = await PrepareFromBackupAsync(backupVersion, cancellationToken).ConfigureAwait(false);
        var result = await InstallCoreAsync(prepared, cancellationToken).ConfigureAwait(false);
        if (result.Status == InstallStatus.Applied)
        {
            Record("rollback", true, backupVersion, prepared.Sha256, "Restaurada la versión anterior " + backupVersion + ".", result.BackupPath);
        }

        return result;
    }

    /// <summary>
    /// Versión más reciente de la carpeta de copias, por SemVer y no por fecha de carpetas: la carpeta
    /// se creó justo antes de actualizar, así que su nombre es la versión que había instalada.
    /// </summary>
    public string? FindLatestBackupVersion()
    {
        if (!Directory.Exists(_backupRoot)) return null;

        SemVer? best = null;
        string? bestVersion = null;
        foreach (var directory in Directory.EnumerateDirectories(_backupRoot))
        {
            var name = Path.GetFileName(directory);
            if (!SemVer.TryParse(name, out var version)) continue;
            if (ReadManifest(directory) is null) continue;
            if (best is null || version.CompareTo(best.Value) > 0)
            {
                best = version;
                bestVersion = name;
            }
        }

        return bestVersion;
    }

    public string BackupDirectory(string version) => Path.Combine(_backupRoot, UpdateDownloader.SanitizeVersion(version));

    /// <summary>Versión instalada de un ejecutable: la de su FileVersion o 0.0.0 si no la declara.</summary>
    private static string CurrentVersionOf(string executablePath)
    {
        var info = FileVersionInfo.GetVersionInfo(executablePath);
        return SemVer.TryParse(info.FileVersion, out var version) ? version.ToString() : "0.0.0";
    }

    /// <summary>
    /// Indica si el origen que se va a instalar ya vive en la carpeta de copias de seguridad. En ese caso
    /// no se vuelve a respaldar el ejecutable, porque la copia que se está aplicando dejaría de existir.
    /// </summary>
    private bool IsInsideBackup(string sourcePath)
    {
        var directory = Path.GetFullPath(_backupRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(sourcePath).StartsWith(directory, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Mueve el EXE actual a la carpeta de copia, copia allí el updater y deja un manifiesto con su hash. El
    /// updater se copia y no se mueve: tiene que seguir junto al programa para poder lanzarse ahora y en la
    /// siguiente actualización.
    /// </summary>
    private string BackupCurrent(string directory, string target, string expectedSha256, string newVersion)
    {
        // La carpeta se nombra con la versión instalada, no con la que se va a instalar: así no puede
        // coincidir con el origen de la copia que se está aplicando.
        var installed = CurrentVersionOf(target);
        if (installed != newVersion) directory = BackupDirectory(installed);

        Directory.CreateDirectory(directory);

        var exeBackup = Path.Combine(directory, Path.GetFileName(target));
        var updaterSource = _updater.Path;
        var updaterBackup = updaterSource is null ? null : Path.Combine(directory, Path.GetFileName(updaterSource));

        if (File.Exists(exeBackup)) File.Delete(exeBackup);
        File.Move(target, exeBackup);

        if (updaterSource is not null && updaterBackup is not null)
        {
            if (File.Exists(updaterBackup)) File.Delete(updaterBackup);
            try
            {
                File.Copy(updaterSource, updaterBackup);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // El updater en ejecución puede estar bloqueado: la copia del EXE sigue siendo válida.
            }
        }

        var currentVersion = FileVersionInfo.GetVersionInfo(exeBackup).FileVersion ?? "0.0.0";
        var manifest = new BackupManifest
        {
            Version = currentVersion,
            ExecutablePath = exeBackup,
            Sha256 = UpdateDownloader.Sha256Async(exeBackup, CancellationToken.None).GetAwaiter().GetResult(),
            CreatedUtc = DateTimeOffset.UtcNow,
            ReplacedBySha256 = expectedSha256,
            UpdaterBackupPath = updaterBackup is not null && File.Exists(updaterBackup) ? updaterBackup : null
        };

        File.WriteAllText(Path.Combine(directory, "backup.json"), JsonSerializer.Serialize(manifest, BackupOptions));
        return exeBackup;
    }

    private static BackupManifest? ReadManifest(string directory)
    {
        var path = Path.Combine(directory, "backup.json");
        if (!File.Exists(path)) return null;

        try
        {
            return JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(path),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return null;
        }
    }

    private void Record(string eventName, bool success, string version, string sha, string message, string? backupPath)
    {
        try
        {
            _history.Append(new UpdateHistoryEntry
            {
                Event = eventName,
                Success = success,
                FromVersion = ApplicationInfo.Version,
                ToVersion = version ?? string.Empty,
                Sha256 = sha ?? string.Empty,
                Message = message,
                BackupPath = backupPath,
                Source = "github"
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // El historial es informativo.
        }
    }

    private sealed class BackupManifest
    {
        public string Version { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public DateTimeOffset CreatedUtc { get; set; }
        public string? ReplacedBySha256 { get; set; }
        public string? UpdaterBackupPath { get; set; }
    }
}
