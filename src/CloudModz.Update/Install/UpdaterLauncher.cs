using System.Text.Json;

namespace CloudModz.Update.Install;

/// <summary>
/// Lanza CloudModzUpdater.exe junto al ejecutable actual. La aplicación no reemplaza nunca un
/// archivo en uso: deja que el updater espere a que este proceso termine.
/// </summary>
public sealed class UpdaterLauncher : IUpdaterLauncher
{
    public const string UpdaterFileName = "CloudModzUpdater.exe";

    private readonly string? _executableDirectory;
    private readonly TimeSpan _timeout;

    public UpdaterLauncher(string? executableDirectory = null, TimeSpan? timeout = null)
    {
        _executableDirectory = executableDirectory
            ?? (ApplicationInfo.ExecutablePath is { } exe ? System.IO.Path.GetDirectoryName(exe) : AppContext.BaseDirectory);
        _timeout = timeout ?? TimeSpan.FromMinutes(3);
    }

    public string? Path
    {
        get
        {
            if (string.IsNullOrWhiteSpace(_executableDirectory)) return null;
            var candidate = System.IO.Path.Combine(_executableDirectory, UpdaterFileName);
            return File.Exists(candidate) ? candidate : null;
        }
    }

    public bool IsAvailable => Path is not null;

    public async Task<ApplyResult> StartAsync(ApplyRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);

        var updater = request.UpdaterPath ?? Path;
        if (updater is null || !File.Exists(updater))
        {
            return ApplyResult.Fail($"No se encontró {UpdaterFileName} junto al programa. Descarga el paquete completo de la versión nueva.");
        }

        if (request.ReportPath is { } report && File.Exists(report))
        {
            try { File.Delete(report); } catch (IOException) { }
        }

        var startInfo = new System.Diagnostics.ProcessStartInfo(updater)
        {
            UseShellExecute = false,
            WorkingDirectory = System.IO.Path.GetDirectoryName(updater) ?? AppContext.BaseDirectory
        };

        foreach (var argument in request.ToArguments()) startInfo.ArgumentList.Add(argument);

        try
        {
            using var process = System.Diagnostics.Process.Start(startInfo);
            if (process is null) return ApplyResult.Fail("No se pudo iniciar el motor de actualización.");

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(_timeout);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return ApplyResult.Fail("La actualización no terminó a tiempo. Revisa el historial de actualizaciones.");
            }

            return ReadReport(request.ReportPath, process.ExitCode);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            return ApplyResult.Fail("Windows no permitió iniciar la actualización: " + ex.Message);
        }
        catch (InvalidOperationException ex)
        {
            return ApplyResult.Fail("No se pudo iniciar la actualización: " + ex.Message);
        }
    }

    /// <summary>
    /// Lee el informe JSON del updater. Los nombres de campo se aceptan en camelCase o PascalCase
    /// porque el updater se desarrolla en paralelo; si el archivo no existe se usa el código de salida.
    /// </summary>
    public static ApplyResult ReadReport(string? reportPath, int exitCode)
    {
        if (reportPath is not null && File.Exists(reportPath))
        {
            try
            {
                using var document = JsonDocument.Parse(File.ReadAllText(reportPath));
                var root = document.RootElement;
                var success = ReadBool(root, "success", "ok", "succeeded") ?? exitCode == 0;
                var rolledBack = ReadBool(root, "rolledBack", "restored", "rollbackPerformed") ?? false;
                var message = ReadString(root, "message", "detail", "error", "summary");
                var detail = ReadString(root, "verification", "startupCheck", "notes");

                return new ApplyResult(success,
                    message ?? (success ? "Actualización aplicada y verificada." : "La actualización no se pudo completar."),
                    rolledBack,
                    detail);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                // Informe ilegible: el código de salida sigue siendo fiable.
            }
        }

        return exitCode switch
        {
            0 => new ApplyResult(true, "Actualización aplicada y verificada.", false, null),
            2 => new ApplyResult(false, "El arranque de la versión nueva falló y se restauró la versión anterior.", true, null),
            _ => new ApplyResult(false, $"El actualizador terminó con el código {exitCode}.", false, null)
        };
    }

    private static bool? ReadBool(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGet(root, name, out var value)) continue;
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False) return value.GetBoolean();
        }

        return null;
    }

    private static string? ReadString(JsonElement root, params string[] names)
    {
        foreach (var name in names)
        {
            if (!TryGet(root, name, out var value)) continue;
            if (value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(value.GetString())) return value.GetString();
        }

        return null;
    }

    private static bool TryGet(JsonElement root, string name, out JsonElement value)
    {
        if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out value)) return true;
        foreach (var property in root.EnumerateObject())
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
}
