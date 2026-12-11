using System.Globalization;
using System.Text.Json;

namespace CloudModz.Updater;

/// <summary>Copia de seguridad utilizable: manifiesto y EXE anterior ya verificados.</summary>
internal sealed record BackupInfo(
    string Directory,
    string ExecutablePath,
    string Sha256,
    string Version,
    DateTimeOffset CreatedUtc,
    bool Preserved);

/// <summary>Fallo previsto con su código de salida y el paso en el que ocurrió.</summary>
internal sealed class UpdaterException(int exitCode, string step, string message, Exception? inner = null)
    : Exception(message, inner)
{
    public int ExitCode { get; } = exitCode;

    public string Step { get; } = step;
}

/// <summary>
/// Copia de seguridad con el esquema exacto que lee <c>UpdateInstaller</c> (PascalCase). Si la carpeta
/// ya contiene un manifiesto válido —el cliente mueve antes el EXE y el updater— se conserva intacta.
/// </summary>
internal static class BackupStore
{
    public const string ManifestFileName = "backup.json";

    private static readonly JsonSerializerOptions ManifestOptions = new() { WriteIndented = true };
    private static readonly JsonSerializerOptions ReadOptions = new() { PropertyNameCaseInsensitive = true };

    public static BackupInfo Ensure(string target, string backupDirectory, string newSha256, UpdaterLog log)
    {
        var directory = Path.GetFullPath(backupDirectory);

        if (TryReadValidManifest(directory, out var existing, out var existingError))
        {
            log.Info($"Copia de seguridad existente reutilizada: {existing.ExecutablePath}.");
            return existing with { Preserved = true };
        }

        if (!string.IsNullOrWhiteSpace(existingError))
        {
            log.Warn("La copia existente no es válida: " + existingError);
        }

        if (!File.Exists(target))
        {
            throw new UpdaterException(6, "copia_seguridad",
                "No hay ejecutable que respaldar y la carpeta de copia no contiene un backup.json válido.");
        }

        try
        {
            Directory.CreateDirectory(directory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            throw new UpdaterException(6, "copia_seguridad", "No se pudo crear la carpeta de copia: " + ex.Message, ex);
        }

        var executableBackup = Path.Combine(directory, Path.GetFileName(target));
        if (PathsEqual(executableBackup, target))
        {
            throw new UpdaterException(6, "copia_seguridad",
                "La carpeta de copia no puede ser la carpeta del ejecutable de destino.");
        }

        try
        {
            File.Copy(target, executableBackup, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new UpdaterException(6, "copia_seguridad", "No se pudo copiar el ejecutable actual: " + ex.Message, ex);
        }

        if (!FileVerifier.TryComputeSha256(executableBackup, out var backupHash, out var hashError))
        {
            throw new UpdaterException(6, "copia_seguridad", "No se pudo verificar la copia: " + hashError);
        }

        if (!FileVerifier.TryComputeSha256(target, out var targetHash, out var targetError))
        {
            throw new UpdaterException(6, "copia_seguridad", "No se pudo verificar el ejecutable actual: " + targetError);
        }

        if (!string.Equals(backupHash, targetHash, StringComparison.OrdinalIgnoreCase))
        {
            throw new UpdaterException(6, "copia_seguridad", "La copia no coincide con el ejecutable actual.");
        }

        var version = FileVerifier.ReadFileVersion(target);
        var updaterBackup = TryCopyUpdater(target, directory, log);
        var manifest = new BackupManifest
        {
            Version = version,
            ExecutablePath = executableBackup,
            Sha256 = backupHash,
            CreatedUtc = DateTimeOffset.UtcNow,
            ReplacedBySha256 = newSha256,
            UpdaterBackupPath = updaterBackup
        };

        WriteManifest(directory, manifest, log);
        log.Info($"Copia de seguridad creada en {directory} (versión {version}, SHA-256 {backupHash}).");

        return new BackupInfo(directory, executableBackup, backupHash, version, manifest.CreatedUtc, false);
    }

    public static BackupInfo ReadRequired(string backupDirectory, UpdaterLog log)
    {
        var directory = Path.GetFullPath(backupDirectory);
        if (!TryReadValidManifest(directory, out var backup, out var error))
        {
            log.Error("Copia de seguridad no válida: " + error);
            throw new UpdaterException(6, "rollback",
                "La copia de seguridad no existe o está dañada: " + error);
        }

        log.Info($"Copia de seguridad validada: {backup.ExecutablePath}.");
        return backup;
    }

    /// <summary>Deja como máximo dos copias bajo la carpeta padre: la actual y la más reciente anterior.</summary>
    public static void Prune(string currentDirectory, string? sourcePath, UpdaterLog log)
    {
        try
        {
            var current = Path.GetFullPath(currentDirectory).TrimEnd(Path.DirectorySeparatorChar);
            var parent = Path.GetDirectoryName(current);
            if (string.IsNullOrEmpty(parent) || !Directory.Exists(parent)) return;

            var candidates = new List<(string Directory, DateTimeOffset Created)>();
            foreach (var directory in Directory.EnumerateDirectories(parent))
            {
                var full = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar);
                if (PathsEqual(full, current)) continue;
                if (sourcePath is not null && IsInside(full, sourcePath)) continue;
                if (!TryReadManifestHeader(directory, out var created)) continue;
                candidates.Add((directory, created));
            }

            if (candidates.Count == 0) return;

            foreach (var candidate in candidates
                         .OrderByDescending(item => item.Created)
                         .Skip(1))
            {
                try
                {
                    Directory.Delete(candidate.Directory, recursive: true);
                    log.Info("Copia de seguridad antigua eliminada: " + candidate.Directory);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log.Warn("No se pudo eliminar la copia antigua " + candidate.Directory + ": " + ex.Message);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            log.Warn("No se pudieron podar las copias antiguas: " + ex.Message);
        }
    }

    private static bool TryReadValidManifest(string directory, out BackupInfo backup, out string error)
    {
        backup = null!;
        error = string.Empty;
        var manifestPath = Path.Combine(directory, ManifestFileName);
        if (!File.Exists(manifestPath))
        {
            error = "no existe backup.json";
            return false;
        }

        BackupManifest? manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<BackupManifest>(File.ReadAllText(manifestPath), ReadOptions);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            error = "backup.json ilegible: " + ex.Message;
            return false;
        }

        if (manifest is null ||
            string.IsNullOrWhiteSpace(manifest.Version) ||
            string.IsNullOrWhiteSpace(manifest.ExecutablePath) ||
            string.IsNullOrWhiteSpace(manifest.Sha256))
        {
            error = "backup.json está incompleto";
            return false;
        }

        var executable = manifest.ExecutablePath;
        if (!Path.IsPathRooted(executable)) executable = Path.Combine(directory, executable);
        if (!File.Exists(executable))
        {
            error = "no existe el EXE respaldado: " + executable;
            return false;
        }

        if (!FileVerifier.TryComputeSha256(executable, out var actual, out var hashError))
        {
            error = hashError;
            return false;
        }

        if (!string.Equals(actual, manifest.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            error = "el hash del EXE respaldado no coincide con backup.json";
            return false;
        }

        var created = manifest.CreatedUtc == default
            ? new DateTimeOffset(File.GetLastWriteTimeUtc(executable), TimeSpan.Zero)
            : manifest.CreatedUtc;

        backup = new BackupInfo(directory, executable, actual, manifest.Version, created, true);
        return true;
    }

    private static bool TryReadManifestHeader(string directory, out DateTimeOffset created)
    {
        created = default;
        var manifestPath = Path.Combine(directory, ManifestFileName);
        if (!File.Exists(manifestPath)) return false;

        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return false;

            foreach (var required in new[] { "Version", "ExecutablePath", "Sha256", "CreatedUtc" })
            {
                if (!TryGetProperty(root, required, out _)) return false;
            }

            if (TryGetProperty(root, "CreatedUtc", out var value) &&
                value.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(value.GetString(), CultureInfo.InvariantCulture,
                    DateTimeStyles.RoundtripKind, out var parsed))
            {
                created = parsed;
            }
            else
            {
                created = new DateTimeOffset(File.GetLastWriteTimeUtc(manifestPath), TimeSpan.Zero);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            return false;
        }
    }

    private static bool TryGetProperty(JsonElement element, string name, out JsonElement value)
    {
        foreach (var property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }

        value = default;
        return false;
    }

    private static void WriteManifest(string directory, BackupManifest manifest, UpdaterLog log)
    {
        var path = Path.Combine(directory, ManifestFileName);
        var temporary = path + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(manifest, ManifestOptions));
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw new UpdaterException(6, "copia_seguridad", "No se pudo escribir backup.json: " + ex.Message, ex);
        }

        log.Info("Manifiesto de copia escrito: " + path);
    }

    private static string? TryCopyUpdater(string target, string backupDirectory, UpdaterLog log)
    {
        var targetDirectory = Path.GetDirectoryName(target);
        if (string.IsNullOrEmpty(targetDirectory)) return null;

        var candidate = Path.Combine(targetDirectory, "CloudModzUpdater.exe");
        if (!File.Exists(candidate)) return null;
        if (IsInside(backupDirectory, candidate)) return null;

        var destination = Path.Combine(backupDirectory, Path.GetFileName(candidate));
        if (File.Exists(destination)) return destination;

        try
        {
            File.Copy(candidate, destination);
            return destination;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn("No se pudo respaldar CloudModzUpdater.exe: " + ex.Message);
            return null;
        }
    }

    private static bool IsInside(string directory, string path)
    {
        try
        {
            var prefix = Path.GetFullPath(directory).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            return Path.GetFullPath(path).StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return false;
        }
    }

    private static bool PathsEqual(string left, string right)
    {
        try
        {
            return string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or IOException)
        {
            return false;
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
