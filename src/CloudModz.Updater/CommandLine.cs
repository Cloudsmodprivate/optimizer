using System.Globalization;

namespace CloudModz.Updater;

/// <summary>Códigos de salida del contrato con <c>UpdaterLauncher</c>.</summary>
internal static class ExitCodes
{
    public const int Aplicado = 0;
    public const int VerificacionFallida = 1;
    public const int Revertido = 2;
    public const int PadreVivo = 3;
    public const int HashIncorrecto = 4;
    public const int Verificacion = 5;
    public const int CopiaSeguridad = 6;
    public const int DestinoNoEscribible = 7;
    public const int Uso = 64;
}

internal enum UpdaterCommand
{
    Ninguno,
    Aplicar,
    Revertir,
    Verificar,
    Ayuda
}

/// <summary>Argumentos ya validados del updater. Cualquier error de forma queda en <see cref="Error"/>.</summary>
internal sealed class UpdaterOptions
{
    public UpdaterCommand Command { get; set; }

    public string? FilePath { get; set; }

    public string? TargetPath { get; set; }

    public string? BackupDirectory { get; set; }

    public string? Sha256 { get; set; }

    public string? Version { get; set; }

    public bool Restart { get; set; }

    public string? RestartPath { get; set; }

    public int? ParentProcessId { get; set; }

    public string? ReportPath { get; set; }

    public string? Error { get; set; }
}

/// <summary>
/// Parseo estricto, sin dependencias: una acción, opciones conocidas, sin duplicados y sin valores
/// sueltos. <c>--restart</c> admite la ruta detrás porque el cliente actual envía
/// <c>--restart &lt;ejecutable&gt;</c>; si no la lleva se reinicia el propio destino.
/// </summary>
internal static class CommandLine
{
    public const int UsageExitCode = 64;

    private static readonly string[] ValueOptions =
    [
        "--file", "--target", "--backup", "--hash", "--version", "--parent-pid", "--report"
    ];

    public static UpdaterOptions Parse(string[] args)
    {
        var options = new UpdaterOptions();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var actions = 0;

        for (var index = 0; index < args.Length; index++)
        {
            var token = args[index];
            if (token.Equals("--help", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("-h", StringComparison.OrdinalIgnoreCase) ||
                token.Equals("/?", StringComparison.OrdinalIgnoreCase))
            {
                options.Command = UpdaterCommand.Ayuda;
                return options;
            }

            if (!token.StartsWith("--", StringComparison.Ordinal))
            {
                return Fail(options, $"Argumento no reconocido: «{token}». Usa --help para ver el uso.");
            }

            if (!seen.Add(token))
            {
                return Fail(options, $"La opción {token} está repetida.");
            }

            switch (token.ToLowerInvariant())
            {
                case "--apply":
                    actions++;
                    if (actions > 1) return Fail(options, "Solo se permite una acción por ejecución.");
                    options.Command = UpdaterCommand.Aplicar;
                    break;

                case "--rollback":
                    actions++;
                    if (actions > 1) return Fail(options, "Solo se permite una acción por ejecución.");
                    options.Command = UpdaterCommand.Revertir;
                    break;

                case "--verify":
                    actions++;
                    if (actions > 1) return Fail(options, "Solo se permite una acción por ejecución.");
                    options.Command = UpdaterCommand.Verificar;
                    break;

                case "--restart":
                    options.Restart = true;
                    if (index + 1 < args.Length && !args[index + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        options.RestartPath = args[++index];
                    }

                    break;

                case "--file":
                case "--target":
                case "--backup":
                case "--hash":
                case "--version":
                case "--parent-pid":
                case "--report":
                    if (index + 1 >= args.Length || args[index + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        return Fail(options, $"Falta el valor de {token}.");
                    }

                    var value = args[++index];
                    Assign(options, token, value);
                    break;

                default:
                    return Fail(options, $"Argumento desconocido: «{token}». Usa --help para ver el uso.");
            }
        }

        return Validar(options);
    }

    /// <summary>Extrae --report antes de validar, para poder dejar constancia de un error de uso.</summary>
    public static string? FindReportPath(string[] args)
    {
        for (var index = 0; index < args.Length - 1; index++)
        {
            if (args[index].Equals("--report", StringComparison.OrdinalIgnoreCase) &&
                !args[index + 1].StartsWith("--", StringComparison.Ordinal))
            {
                return args[index + 1];
            }
        }

        return null;
    }

    private static void Assign(UpdaterOptions options, string option, string value)
    {
        switch (option.ToLowerInvariant())
        {
            case "--file":
                options.FilePath = value;
                break;
            case "--target":
                options.TargetPath = value;
                break;
            case "--backup":
                options.BackupDirectory = value;
                break;
            case "--hash":
                options.Sha256 = NormalizeHash(value);
                break;
            case "--version":
                options.Version = value.Trim();
                break;
            case "--parent-pid":
                options.ParentProcessId = int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var pid)
                    ? pid
                    : -1;
                break;
            case "--report":
                options.ReportPath = value;
                break;
        }
    }

    private static UpdaterOptions Validar(UpdaterOptions options)
    {
        if (options.Command == UpdaterCommand.Ninguno)
        {
            return Fail(options, "Falta la acción: --apply, --rollback o --verify.");
        }

        foreach (var option in ValueOptions)
        {
            var present = option switch
            {
                "--file" => options.FilePath is not null,
                "--target" => options.TargetPath is not null,
                "--backup" => options.BackupDirectory is not null,
                "--hash" => options.Sha256 is not null,
                "--version" => options.Version is not null,
                "--parent-pid" => options.ParentProcessId is not null,
                "--report" => options.ReportPath is not null,
                _ => false
            };

            if (!present) continue;

            var allowed = options.Command switch
            {
                UpdaterCommand.Aplicar => true,
                UpdaterCommand.Revertir => option is "--target" or "--backup" or "--report",
                UpdaterCommand.Verificar => option is "--file" or "--hash" or "--version",
                _ => false
            };

            if (!allowed)
            {
                return Fail(options, $"La opción {option} no es válida para esta acción.");
            }
        }

        if (options.Command == UpdaterCommand.Aplicar)
        {
            if (string.IsNullOrWhiteSpace(options.FilePath) ||
                string.IsNullOrWhiteSpace(options.TargetPath) ||
                string.IsNullOrWhiteSpace(options.BackupDirectory) ||
                options.Sha256 is null ||
                string.IsNullOrWhiteSpace(options.Version))
            {
                return Fail(options, "--apply exige --file, --target, --backup, --hash y --version.");
            }
        }

        if (options.Command == UpdaterCommand.Revertir)
        {
            if (string.IsNullOrWhiteSpace(options.TargetPath) ||
                string.IsNullOrWhiteSpace(options.BackupDirectory))
            {
                return Fail(options, "--rollback exige --target y --backup.");
            }
        }

        if (options.Command == UpdaterCommand.Verificar)
        {
            if (string.IsNullOrWhiteSpace(options.FilePath) ||
                options.Sha256 is null ||
                string.IsNullOrWhiteSpace(options.Version))
            {
                return Fail(options, "--verify exige --file, --hash y --version.");
            }
        }

        if (options.Restart && options.Command == UpdaterCommand.Verificar)
        {
            return Fail(options, "--restart solo es válido con --apply o --rollback.");
        }

        if (options.ParentProcessId is <= 0)
        {
            return Fail(options, "--parent-pid debe ser un identificador de proceso positivo.");
        }

        if (options.Sha256 is null && options.Command != UpdaterCommand.Revertir)
        {
            return Fail(options, "El hash SHA-256 no es válido: se esperaban 64 dígitos hexadecimales.");
        }

        if (options.Command == UpdaterCommand.Aplicar && !options.Restart)
        {
            options.RestartPath = null;
        }
        else if (options.Restart && string.IsNullOrWhiteSpace(options.RestartPath))
        {
            options.RestartPath = options.TargetPath;
        }

        return options;
    }

    private static string? NormalizeHash(string value)
    {
        var hash = value.Trim();
        if (hash.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase)) hash = hash[7..].Trim();
        if (hash.Length != 64) return null;

        foreach (var character in hash)
        {
            if (!Uri.IsHexDigit(character)) return null;
        }

        return hash.ToUpperInvariant();
    }

    private static UpdaterOptions Fail(UpdaterOptions options, string message)
    {
        options.Error = message;
        return options;
    }

    public static string Usage =>
        """
        CloudModzUpdater — motor de actualización de Cloud Modz Optimizer.

        Uso:
          CloudModzUpdater.exe --apply --file <exe nuevo> --target <exe instalado>
              --backup <carpeta de copia> --hash <sha256> --version <x.y.z>
              [--restart [ruta]] [--parent-pid <pid>] [--report <json>]

          CloudModzUpdater.exe --rollback --target <exe instalado> --backup <carpeta de copia>
              [--restart [ruta]] [--report <json>]

          CloudModzUpdater.exe --verify --file <exe> --hash <sha256> --version <x.y.z>

        Códigos de salida:
          0  aplicado y verificado
          1  verificación fallida
          2  fallo tras tocar el destino, con la versión anterior restaurada
          3  el proceso padre sigue vivo; no se tocó nada
          4  el hash del archivo nuevo no coincide; no se tocó nada
          5  error de lectura o verificación antes de tocar el destino
          6  copia de seguridad ausente o dañada
          7  no se pudo escribir en el destino; no se tocó nada
          64 uso incorrecto
        """;
}
