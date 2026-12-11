using System.Diagnostics;

namespace CloudModz.Updater;

/// <summary>Flujo real de --apply, --rollback y --verify. Todo fallo previsto acaba en un código del contrato.</summary>
internal sealed class UpdaterEngine
{
    private const int ParentTimeoutMilliseconds = 60_000;

    private readonly UpdaterOptions _options;
    private readonly UpdatePaths _paths;
    private readonly UpdaterLog _log;
    private readonly UpdateReport _report;

    public UpdaterEngine(UpdaterOptions options, UpdatePaths paths, UpdaterLog log, UpdateReport report)
    {
        _options = options;
        _paths = paths;
        _log = log;
        _report = report;
    }

    public int Apply()
    {
        var source = FullPath(_options.FilePath, "--file");
        var target = FullPath(_options.TargetPath, "--target");
        var backupDirectory = FullPath(_options.BackupDirectory, "--backup");
        var expectedHash = _options.Sha256!;
        var version = _options.Version!;

        _report.TargetPath = target;
        _report.BackupPath = backupDirectory;
        _report.ToVersion = version;
        _report.FromVersion = File.Exists(target) ? FileVerifier.ReadFileVersion(target) : string.Empty;

        _log.Info($"Apply solicitado: file={source} target={target} backup={backupDirectory} version={version}.");

        _report.Step = "verificacion";
        if (!File.Exists(source))
        {
            throw new UpdaterException(5, "verificacion", "No existe el archivo nuevo: " + source);
        }

        if (!FileVerifier.TryComputeSha256(source, out var sourceHash, out var sourceError))
        {
            throw new UpdaterException(5, "verificacion", sourceError);
        }

        if (!string.Equals(sourceHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            _log.Error($"Hash del archivo nuevo incorrecto: esperado {expectedHash}, obtenido {sourceHash}.");
            throw new UpdaterException(4, "verificacion",
                $"El hash del archivo nuevo no coincide: esperado {expectedHash}, obtenido {sourceHash}. No se tocó el destino.");
        }

        _log.Info($"Archivo nuevo verificado: {sourceHash}.");
        _report.Message = "Archivo nuevo verificado.";

        _report.Step = "espera";
        WaitForParent();

        _report.Step = "copia_seguridad";
        var backup = BackupStore.Ensure(target, backupDirectory, expectedHash, _log);
        _report.BackupPath = backup.Directory;
        _report.FromVersion = backup.Version;
        _report.Message = "Copia de seguridad preparada.";

        if (string.Equals(Path.GetFullPath(source), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
        {
            _log.Info("El archivo nuevo ya está en el destino; no hace falta reemplazarlo.");
        }
        else
        {
            _report.Step = "aplicacion";
            AtomicReplace(source, target, expectedHash);
        }

        if (!FileVerifier.TryComputeSha256(target, out var installedHash, out var installedError))
        {
            return RestoreAfterFailure(backup, target, "No se pudo comprobar el destino tras copiar: " + installedError);
        }

        if (!string.Equals(installedHash, expectedHash, StringComparison.OrdinalIgnoreCase))
        {
            return RestoreAfterFailure(backup, target,
                $"El destino no tiene el hash esperado tras copiar (esperado {expectedHash}, obtenido {installedHash}).");
        }

        _log.Info("Destino reemplazado y verificado: " + installedHash);
        _report.Message = "Actualización aplicada y verificada.";

        if (_options.Restart)
        {
            _report.Step = "arranque";
            var restartPath = string.IsNullOrWhiteSpace(_options.RestartPath) ? target : Path.GetFullPath(_options.RestartPath);
            _log.Info("Comprobando el arranque de " + restartPath + ".");
            if (!StartupProbe.Wait(restartPath, version, _paths, _log))
            {
                return RestoreAfterFailure(backup, target,
                    "La versión nueva no arrancó correctamente; se restauró la versión anterior.");
            }

            _report.Message = "Actualización aplicada; la versión nueva arrancó correctamente.";
        }

        BackupStore.Prune(backup.Directory, source, _log);

        _report.Step = "finalizado";
        _report.Message = "Actualización aplicada y verificada correctamente.";
        _report.Ok = true;
        _report.RolledBack = false;
        return 0;
    }

    public int Rollback()
    {
        var target = FullPath(_options.TargetPath, "--target");
        var backupDirectory = FullPath(_options.BackupDirectory, "--backup");

        _report.TargetPath = target;
        _report.BackupPath = backupDirectory;
        _report.FromVersion = File.Exists(target) ? FileVerifier.ReadFileVersion(target) : string.Empty;

        _report.Step = "rollback";
        var backup = BackupStore.ReadRequired(backupDirectory, _log);
        _report.ToVersion = backup.Version;
        _report.FromVersion = string.IsNullOrWhiteSpace(_report.FromVersion) ? "desconocida" : _report.FromVersion;

        if (!TryRestore(backup, target, out var error))
        {
            _log.Error("No se pudo restaurar la copia: " + error);
            _report.Message = "No se pudo restaurar la copia de seguridad: " + error;
            return 2;
        }

        _report.RolledBack = true;
        _report.Message = $"Versión {backup.Version} restaurada y verificada.";
        _log.Info(_report.Message);

        if (_options.Restart)
        {
            _report.Step = "arranque";
            var restartPath = string.IsNullOrWhiteSpace(_options.RestartPath) ? target : Path.GetFullPath(_options.RestartPath);
            if (!StartupProbe.Wait(restartPath, backup.Version, _paths, _log))
            {
                _report.Message = $"La versión {backup.Version} se restauró, pero no arrancó correctamente.";
                return 2;
            }

            _report.Message = $"Versión {backup.Version} restaurada; arrancó correctamente.";
        }

        _report.Step = "finalizado";
        _report.Ok = true;
        return 0;
    }

    public int Verify()
    {
        var file = FullPath(_options.FilePath, "--file");
        var expectedHash = _options.Sha256!;
        var version = _options.Version!;

        _report.TargetPath = file;
        _report.ToVersion = version;
        _report.Step = "verificacion";
        _log.Info($"Verify solicitado: file={file} version={version}.");

        if (!FileVerifier.Verify(file, expectedHash, version, out var message))
        {
            _report.Message = message;
            _log.Error(message);
            return 1;
        }

        _report.FromVersion = FileVerifier.ReadFileVersion(file);
        _report.Message = message;
        _report.Step = "finalizado";
        _report.Ok = true;
        _log.Info(message);
        return 0;
    }

    private static string FullPath(string? value, string option)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new UpdaterException(64, "argumentos", $"Falta el valor de {option}.");
        }

        try
        {
            return Path.GetFullPath(value);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            throw new UpdaterException(64, "argumentos", $"La ruta de {option} no es válida: {ex.Message}", ex);
        }
    }

    private void WaitForParent()
    {
        if (_options.ParentProcessId is not { } pid || pid == Environment.ProcessId) return;

        Process? parent = null;
        try
        {
            parent = Process.GetProcessById(pid);
        }
        catch (ArgumentException)
        {
            _log.Info($"El proceso padre {pid} ya no existe; se continúa.");
            return;
        }
        catch (InvalidOperationException)
        {
            _log.Info($"El proceso padre {pid} ya no existe; se continúa.");
            return;
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 5)
        {
            // Acceso denegado al abrir el proceso (protección de otro usuario o PPL). Un padre que no se
            // puede inspeccionar se trata como vivo: lo seguro es no reemplazar nada y salir con 3.
            _log.Error($"No hay permiso para consultar el proceso padre {pid}. No se toca el destino.");
            throw new UpdaterException(3, "espera",
                $"El proceso padre {pid} no se puede consultar. No se tocó el destino.", ex);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new UpdaterException(3, "espera",
                $"No se pudo comprobar el proceso padre {pid}: {ex.Message}", ex);
        }

        using (parent)
        {
            _log.Info($"Esperando a que termine el proceso padre {pid} (máximo 60 s).");
            bool exited;
            try
            {
                exited = parent.WaitForExit(ParentTimeoutMilliseconds);
            }
            catch (InvalidOperationException)
            {
                exited = true;
            }

            if (!exited)
            {
                throw new UpdaterException(3, "espera",
                    $"El proceso padre {pid} sigue vivo tras 60 s. No se tocó el destino.");
            }
        }

        _log.Info("El proceso padre terminó; se puede reemplazar el ejecutable.");
    }

    private void AtomicReplace(string source, string target, string expectedHash)
    {
        var directory = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            throw new UpdaterException(7, "aplicacion",
                "La carpeta del ejecutable de destino no existe: " + directory);
        }

        var temporary = target + ".new";
        try
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            File.Copy(source, temporary, overwrite: true);

            using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                stream.Flush(flushToDisk: true);
            }

            if (!FileVerifier.TryComputeSha256(temporary, out var temporaryHash, out var hashError))
            {
                throw new UpdaterException(5, "aplicacion", hashError);
            }

            if (!string.Equals(temporaryHash, expectedHash, StringComparison.OrdinalIgnoreCase))
            {
                throw new UpdaterException(5, "aplicacion",
                    $"La copia temporal no coincide con el hash esperado (obtenido {temporaryHash}).");
            }

            File.Move(temporary, target, overwrite: true);
            _log.Info("Reemplazo efectuado con " + temporary + " → " + target);
        }
        catch (UpdaterException)
        {
            TryDelete(temporary);
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            _log.Error("No se pudo escribir en el destino: " + ex.Message, ex);
            throw new UpdaterException(7, "aplicacion",
                "No se pudo escribir en el destino; el ejecutable anterior sigue intacto. " + ex.Message, ex);
        }
    }

    private int RestoreAfterFailure(BackupInfo backup, string target, string reason)
    {
        _report.Step = "reversion";
        _log.Error(reason);

        if (TryRestore(backup, target, out var error))
        {
            _report.RolledBack = true;
            _report.Message = reason + " Se restauró la versión " + backup.Version + ".";
            _log.Info("Versión anterior restaurada: " + backup.ExecutablePath);

            if (_options.Restart)
            {
                TryRelaunch(target);
            }
        }
        else
        {
            _report.Message = reason + " Además, no se pudo restaurar la versión anterior: " + error;
            _log.Error("La restauración también falló: " + error);
        }

        return 2;
    }

    private bool TryRestore(BackupInfo backup, string target, out string error)
    {
        error = string.Empty;
        if (!FileVerifier.TryComputeSha256(backup.ExecutablePath, out var backupHash, out var hashError))
        {
            error = hashError;
            return false;
        }

        if (!string.Equals(backupHash, backup.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "el hash de la copia de seguridad no coincide con backup.json";
            return false;
        }

        if (!FileVerifier.TryComputeSha256(target, out var currentHash, out _))
        {
            currentHash = string.Empty;
        }

        if (string.Equals(currentHash, backupHash, StringComparison.OrdinalIgnoreCase))
        {
            _log.Info("El destino ya contiene la versión de la copia; no se reescribe.");
            return true;
        }

        var directory = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            error = "la carpeta del destino no existe";
            return false;
        }

        var temporary = target + ".restore.new";
        try
        {
            if (File.Exists(temporary)) File.Delete(temporary);
            File.Copy(backup.ExecutablePath, temporary, overwrite: true);

            using (var stream = new FileStream(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                stream.Flush(flushToDisk: true);
            }

            if (!FileVerifier.TryComputeSha256(temporary, out var temporaryHash, out var copyError))
            {
                error = copyError;
                return false;
            }

            if (!string.Equals(temporaryHash, backup.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                error = "la copia temporal restaurada no coincide con el hash del manifiesto";
                return false;
            }

            File.Move(temporary, target, overwrite: true);
            if (!FileVerifier.TryComputeSha256(target, out var restoredHash, out var verifyError))
            {
                error = verifyError;
                return false;
            }

            if (!string.Equals(restoredHash, backup.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                error = "el destino restaurado no coincide con el hash del manifiesto";
                return false;
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
        finally
        {
            TryDelete(temporary);
        }
    }

    private void TryRelaunch(string target)
    {
        try
        {
            var startInfo = new ProcessStartInfo(target)
            {
                UseShellExecute = true,
                WorkingDirectory = Path.GetDirectoryName(target) ?? AppContext.BaseDirectory
            };
            Process.Start(startInfo)?.Dispose();
            _log.Info("Versión anterior relanzada: " + target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            _log.Warn("No se pudo relanzar la versión anterior: " + ex.Message);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Temporal sin importancia.
        }
    }
}
