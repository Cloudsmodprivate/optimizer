// Pruebas del motor de actualización (CloudModzUpdater): parseo estricto de argumentos, verificación
// SHA-256/PE x64/versión, copia de seguridad con el esquema que lee UpdateInstaller y contrato de
// argumentos con el cliente. Solo usa ejecutables ficticios y procesos inocuos creados en %TEMP%.

using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CloudModz.Update.Install;

namespace CloudModz.Tests;

internal static class UpdaterTests
{
    private const string Cero = "0.0.0.0";
    private const string Uno = "1.0.0.0";
    private const string Descripcion = "actualizador: motor de actualización, contrato y copias de seguridad";

    private static readonly string UpdaterProject = Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", "CloudModz.Updater", "CloudModz.Updater.csproj");

    private static readonly string RepoRoot = Path.GetFullPath(Path.Combine(
        AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    public static void Register(Action<string, Func<Task>> test) => test(Descripcion, Ejecutar);

    private static async Task Ejecutar()
    {
        Parseo();
        Verificacion();
        AplicacionYReversion();
        ContratoDelCliente();
        IntegracionConElCliente();
        DestinoBloqueado();
        await Task.CompletedTask;
    }

    // ---------- Parseo ----------

    private static void Parseo()
    {
        using var banco = new Banco();

        Check.Equal(64, banco.Ejecutar(), "Sin acción termina en 64");
        Check.True(File.Exists(banco.UltimoInforme), "Un error de uso deja informe en last-update.json.");
        Check.True(File.ReadAllText(banco.UltimoInforme).Contains("\"step\": \"argumentos\"", StringComparison.Ordinal),
            "El informe identifica el paso de argumentos.");

        Check.Equal(64, banco.Ejecutar("--help"), "Ayuda termina en 64");
        Check.False(File.Exists(banco.UltimoInforme), "La ayuda no es una operación: no escribe last-update.json.");

        Check.Equal(64, banco.Ejecutar("--apply", "--rumbo"), "Argumento desconocido termina en 64");
        Check.Equal(64, banco.Ejecutar("suelto"), "Valor suelto termina en 64");
        Check.Equal(64, banco.Ejecutar("--apply", "--file"), "Opción sin valor termina en 64");
        Check.Equal(64, banco.Ejecutar("--apply", "--rollback"), "Dos acciones terminan en 64");

        var archivo = banco.EscribirPe("nuevo.exe", Uno);
        Check.Equal(64, banco.Ejecutar("--verify", "--file", archivo, "--file", archivo, "--hash", Banco.Hash(archivo), "--version", "1.0.0"),
            "Opción repetida termina en 64");
        Check.Equal(64, banco.Ejecutar("--verify", "--file", archivo, "--hash", "ABCD", "--version", "1.0.0"),
            "Un hash corto termina en 64");
        Check.Equal(64, banco.Ejecutar("--verify", "--file", archivo, "--hash", new string('G', 64), "--version", "1.0.0"),
            "Un hash no hexadecimal termina en 64");
        Check.Equal(64, banco.Ejecutar("--rollback", "--target", banco.Ruta("a.exe"), "--backup", banco.Ruta("copia"), "--file", archivo),
            "Una opción de --apply no vale para --rollback");
        Check.Equal(64, banco.Ejecutar("--apply", "--file", archivo, "--target", banco.Ruta("a.exe"), "--backup", banco.Ruta("copia")),
            "--apply sin --hash y --version termina en 64");
        Check.Equal(64, banco.Ejecutar("--apply", "--file", archivo, "--target", banco.Ruta("a.exe"), "--backup", banco.Ruta("c"),
            "--hash", Banco.Hash(archivo), "--version", "1.0.0", "--parent-pid", "nada"), "--parent-pid no numérico termina en 64");
    }

    // ---------- Verificación ----------

    private static void Verificacion()
    {
        using var banco = new Banco();
        var bueno = banco.EscribirPe("bueno.exe", Uno);
        var hash = Banco.Hash(bueno);

        Check.Equal(0, banco.Ejecutar("--verify", "--file", bueno, "--hash", hash.ToLowerInvariant(), "--version", "0.0.0"),
            "--verify acepta el hash correcto: " + banco.MensajeUltimo);

        // Un PE real del sistema valida la comprobación positiva de FileVersion, que el PE ficticio no tiene.
        var real = Path.Combine(Environment.SystemDirectory, "where.exe");
        var versionReal = FileVersionInfo.GetVersionInfo(real).FileVersion ?? "0.0.0";
        var prefijo = string.Join('.', versionReal.Split('.').Take(2));
        Check.Equal(0, banco.Ejecutar("--verify", "--file", real, "--hash", Banco.Hash(real), "--version", prefijo),
            "--verify acepta la versión real del archivo: " + banco.MensajeUltimo);
        Check.Equal(1, banco.Ejecutar("--verify", "--file", real, "--hash", Banco.Hash(real), "--version", "0.0.0"),
            "--verify rechaza una versión real distinta");

        Check.Equal(1, banco.Ejecutar("--verify", "--file", bueno, "--hash", new string('B', 64), "--version", "1.0.0"),
            "--verify rechaza un hash distinto");
        Check.Equal(1, banco.Ejecutar("--verify", "--file", bueno, "--hash", hash, "--version", "2.0.0"),
            "--verify rechaza una versión distinta");

        var treintaYDos = banco.EscribirPe("x86.exe", Uno, machine: 0x014C);
        Check.Equal(1, banco.Ejecutar("--verify", "--file", treintaYDos, "--hash", Banco.Hash(treintaYDos), "--version", "0.0.0"),
            "--verify rechaza un PE que no es x64");

        var basura = banco.Ruta("basura.exe");
        File.WriteAllBytes(basura, RandomNumberGenerator.GetBytes(512));
        Check.Equal(1, banco.Ejecutar("--verify", "--file", basura, "--hash", Banco.Hash(basura), "--version", "0.0.0"),
            "--verify rechaza un archivo sin cabecera PE");

        Check.Equal(5, banco.Ejecutar("--apply", "--file", banco.Ruta("falta.exe"), "--target", banco.Ruta("destino.exe"),
            "--backup", banco.Ruta("copia"), "--hash", hash, "--version", "1.0.0"),
            "--apply con archivo nuevo inexistente termina en 5");
        Check.False(Directory.Exists(banco.Ruta("copia")), "Un error previo no crea la carpeta de copia.");
        Check.Equal(1, banco.Ejecutar("--verify", "--file", banco.Ruta("no-existe.exe"), "--hash", hash, "--version", "1.0.0"),
            "--verify de un archivo inexistente termina en 1");
    }

    // ---------- Aplicación, informe y reversión ----------

    private static void AplicacionYReversion()
    {
        using var banco = new Banco();
        var destino = banco.EscribirPe("CloudModzOptimizer.exe", Cero);
        var nuevo = banco.EscribirPe("descarga.exe", Uno);
        var hashNuevo = Banco.Hash(nuevo);
        var hashViejo = Banco.Hash(destino);
        var reporte = banco.Ruta("updates", "1.0.0", "apply-report.json");
        var backup = banco.Ruta("updates", "backup", "1.0.0");

        var codigo = banco.Ejecutar("--apply", "--file", nuevo, "--target", destino, "--backup", backup,
            "--hash", hashNuevo, "--version", "1.0.0", "--report", reporte);
        Check.Equal(0, codigo, "--apply termina en 0: " + banco.MensajeUltimo);

        Check.True(File.Exists(destino), "El destino existe tras aplicar.");
        Check.Equal(hashNuevo, Banco.Hash(destino), "El destino contiene la versión nueva.");
        Check.False(File.Exists(destino + ".new"), "No queda ningún temporal .new en la carpeta del destino.");

        var manifiesto = Path.Combine(backup, "backup.json");
        Check.True(File.Exists(manifiesto), "Se escribe backup.json.");
        using (var documento = JsonDocument.Parse(File.ReadAllText(manifiesto)))
        {
            var propiedades = documento.RootElement.EnumerateObject().Select(p => p.Name).ToList();
            foreach (var campo in new[] { "Version", "ExecutablePath", "Sha256", "CreatedUtc", "ReplacedBySha256", "UpdaterBackupPath" })
            {
                Check.True(propiedades.Contains(campo), "backup.json tiene la propiedad PascalCase " + campo);
            }

            Check.Equal(hashViejo, documento.RootElement.GetProperty("Sha256").GetString(), "Hash del EXE anterior en el manifiesto");
            Check.Equal(hashNuevo, documento.RootElement.GetProperty("ReplacedBySha256").GetString(), "ReplacedBySha256 lleva el hash nuevo");
            var respaldo = documento.RootElement.GetProperty("ExecutablePath").GetString();
            Check.True(respaldo is not null && File.Exists(respaldo), "El EXE anterior está dentro de la carpeta de copia.");
            Check.Equal(hashViejo, Banco.Hash(respaldo!), "El EXE respaldado conserva su contenido");
            Check.True(DateTimeOffset.TryParse(documento.RootElement.GetProperty("CreatedUtc").GetString(),
                CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out _), "CreatedUtc es ISO-8601");

            // Se deserializa con el espejo exacto del manifiesto privado de UpdateInstaller.
            var leido = JsonSerializer.Deserialize<ManifiestoDeCopia>(File.ReadAllText(manifiesto),
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            Check.Equal(hashViejo, leido?.Sha256, "El manifiesto se lee con el esquema del cliente");
        }

        var aplicado = UpdaterLauncher.ReadReport(reporte, 0);
        Check.True(aplicado.Success, "UpdateLauncher lee el informe --report como éxito: " + aplicado.Message);

        var ultimo = Path.Combine(banco.LocalAppData, "CloudModz", "Optimizer", "updates", "last-update.json");
        using (var documento = JsonDocument.Parse(File.ReadAllText(ultimo)))
        {
            foreach (var campo in new[] { "ok", "exitCode", "step", "message", "fromVersion", "toVersion", "targetPath",
                         "backupPath", "startedUtc", "finishedUtc", "logFile" })
            {
                Check.True(documento.RootElement.TryGetProperty(campo, out _), "last-update.json tiene " + campo);
            }

            Check.True(documento.RootElement.GetProperty("ok").GetBoolean(), "ok=true en el informe.");
            Check.Equal(0, documento.RootElement.GetProperty("exitCode").GetInt32(), "exitCode del informe");
            Check.True(documento.RootElement.GetProperty("fromVersion").GetString() is "0.0.0" or "0.0.0.0", "fromVersion");
            Check.Equal("1.0.0", documento.RootElement.GetProperty("toVersion").GetString(), "toVersion");
            Check.True(File.Exists(documento.RootElement.GetProperty("logFile").GetString()!), "El archivo de log existe.");
        }

        var logs = Directory.GetFiles(Path.Combine(banco.LocalAppData, "CloudModz", "Optimizer", "logs"), "updater-*.log");
        Check.Equal(1, logs.Length, "Log diario del updater");

        // Reversión: vuelve al ejecutable anterior y a su hash.
        Check.Equal(0, banco.Ejecutar("--rollback", "--target", destino, "--backup", backup), "--rollback termina en 0: " + banco.MensajeUltimo);
        Check.Equal(hashViejo, Banco.Hash(destino), "--rollback restaura el EXE anterior");
        Check.Equal(6, banco.Ejecutar("--rollback", "--target", destino, "--backup", banco.Ruta("backup-vacia")),
            "--rollback sin copia válida termina en 6 (no se tocó nada)");
    }

    // ---------- Contrato con UpdateInstaller ----------

    private static void ContratoDelCliente()
    {
        using var banco = new Banco();

        // Se comprueba literalmente lo que arma UpdateInstaller.ApplyRequest.ToArguments.
        var request = new ApplyRequest(@"C:\a b\nuevo.exe", @"C:\a b\destino.exe", @"C:\a b\copia", new string('A', 64), "1.2.3",
            1234, @"C:\a b\destino.exe", @"C:\a b\informe.json", @"C:\a b\CloudModzUpdater.exe");
        Check.Equal("--apply|--file|C:\\a b\\nuevo.exe|--target|C:\\a b\\destino.exe|--backup|C:\\a b\\copia|--hash|" + new string('A', 64) +
                    "|--version|1.2.3|--restart|C:\\a b\\destino.exe|--parent-pid|1234|--report|C:\\a b\\informe.json",
            string.Join('|', request.ToArguments()), "Orden de argumentos que envía el cliente");

        var carpeta = banco.Ruta("app con espacios");
        Directory.CreateDirectory(carpeta);

        // El cliente renombra el EXE en uso a otra carpeta de respaldo antes de lanzar el updater.
        var destino = Path.Combine(carpeta, "CloudModzOptimizer.exe");
        var carpetaMovida = banco.Ruta("updates", "backup", "0.0.0");
        Directory.CreateDirectory(carpetaMovida);
        var respaldoDelCliente = Path.Combine(carpetaMovida, "CloudModzOptimizer.exe");
        File.WriteAllBytes(respaldoDelCliente, Banco.Pe(Cero));
        var hashDelCliente = Banco.Hash(respaldoDelCliente);

        // Los nombres son los que escribe UpdateInstaller.BackupManifest.
        File.WriteAllText(Path.Combine(carpetaMovida, "backup.json"), JsonSerializer.Serialize(new
        {
            Version = "0.0.0.0",
            ExecutablePath = respaldoDelCliente,
            Sha256 = hashDelCliente,
            CreatedUtc = DateTimeOffset.UtcNow,
            ReplacedBySha256 = (string?)null,
            UpdaterBackupPath = Path.Combine(carpeta, "CloudModzUpdater.exe")
        }, new JsonSerializerOptions { WriteIndented = true }));

        // Para --restart hace falta un PE ejecutable real: where.exe termina de inmediato y el centinela
        // fresco da el arranque por bueno, igual que el cliente.
        var nuevo = banco.EscribirCopia("nueva version.exe", Path.Combine(Environment.SystemDirectory, "where.exe"));
        var hashNuevo = Banco.Hash(nuevo);

        // Un proceso padre vivo aborta con 3 sin tocar el destino ni la copia.
        var pidVivo = Process.GetCurrentProcess().Id;
        Check.Equal(3, banco.Ejecutar("--apply", "--file", nuevo, "--target", destino, "--backup", carpetaMovida,
            "--hash", hashNuevo, "--version", "1.0.0", "--restart", destino,
            "--parent-pid", pidVivo.ToString(CultureInfo.InvariantCulture)), "Un proceso padre vivo aborta con 3");
        Check.False(File.Exists(destino), "Un aborto por proceso padre no crea el destino.");
        Check.Equal(hashDelCliente, Banco.Hash(respaldoDelCliente), "Un aborto no toca la copia.");
        Check.Equal(3, banco.CodigoUltimo, "last-update.json registra el aborto");

        // La carpeta de copia que pasa el cliente ya existe: se conserva su manifiesto intacto.
        banco.EscribirCentinela("1.0.0");
        var codigo = banco.Ejecutar("--apply", "--file", nuevo, "--target", destino, "--backup", carpetaMovida,
            "--hash", hashNuevo, "--version", "1.0.0", "--restart", destino);
        Check.Equal(0, codigo, "--apply sobre una copia existente termina en 0: " + banco.MensajeUltimo);
        Check.Equal(hashNuevo, Banco.Hash(destino), "La versión nueva ocupa el destino");
        Check.Equal(hashDelCliente, Banco.Hash(respaldoDelCliente), "La copia del cliente no se sobrescribe");

        using (var documento = JsonDocument.Parse(File.ReadAllText(Path.Combine(carpetaMovida, "backup.json"))))
        {
            Check.Equal("0.0.0.0", documento.RootElement.GetProperty("Version").GetString(), "El manifiesto del cliente se conserva");
        }

        // Dos copias como máximo: la más antigua desaparece.
        for (var i = 2; i <= 3; i++)
        {
            var version = i + ".0.0";
            var copia = banco.Ruta("updates", "backup", version);
            var otro = banco.EscribirCopia("version-" + version + ".exe", Path.Combine(Environment.SystemDirectory, "where.exe"));
            banco.EscribirCentinela(version);
            Check.Equal(0, banco.Ejecutar("--apply", "--file", otro, "--target", destino, "--backup", copia,
                "--hash", Banco.Hash(otro), "--version", version, "--restart", destino), "Aplicación de la " + version);
            Thread.Sleep(1100);
        }

        var copias = Directory.GetDirectories(banco.Ruta("updates", "backup"))
            .Where(directorio => File.Exists(Path.Combine(directorio, "backup.json")))
            .Select(Path.GetFileName)
            .ToList();
        Check.Equal(2, copias.Count, "Se conservan como máximo dos copias: " + string.Join(", ", copias));
        Check.False(copias.Contains("0.0.0"), "La copia más antigua se elimina.");
    }

    // ---------- Integración con el cliente real ----------

    private static void IntegracionConElCliente()
    {
        using var banco = new Banco();
        var app = banco.Ruta("app con espacios");
        Directory.CreateDirectory(app);

        // El ejecutable antiguo y el updater viven juntos, como en una instalación real.
        var target = Path.Combine(app, "CloudModzOptimizer.exe");
        File.Copy(Path.Combine(Environment.SystemDirectory, "where.exe"), target, overwrite: true);
        var configuracion = new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar))
            .Parent!.Name;
        var origenUpdater = Path.Combine(RepoRoot, "src", "CloudModz.Updater", "bin", configuracion, "net10.0-windows");
        foreach (var archivo in new[] { "CloudModzUpdater.exe", "CloudModzUpdater.dll", "CloudModzUpdater.deps.json",
                     "CloudModzUpdater.runtimeconfig.json" })
        {
            var origen = Path.Combine(origenUpdater, archivo);
            Check.True(File.Exists(origen), "Falta compilar el updater antes de las pruebas: " + origen);
            File.Copy(origen, Path.Combine(app, archivo), overwrite: true);
        }

        var nuevo = banco.EscribirCopia("actualizacion.exe", Path.Combine(Environment.SystemDirectory, "whoami.exe"));
        var hashNuevo = Banco.Hash(nuevo);

        var launcher = new FakeUpdaterLauncher
        {
            UpdaterPath = Path.Combine(app, "CloudModzUpdater.exe"),
            Succeeds = true
        };

        var install = new UpdateInstaller(
            new UpdateDownloader(new HttpClient(new StubHttpHandler()), updatesRoot: banco.Ruta("descargas")),
            launcher,
            new UpdateHistoryStore(banco.Ruta("historial.json")),
            banco.Ruta("updates", "backup"),
            target);

        var preparado = new PreparedUpdate("9.9.9", nuevo, hashNuevo,
            new VerificationResult(VerificationStatus.Verified, "listo", hashNuevo));
        var resultado = install.InstallAsync(preparado, CancellationToken.None).GetAwaiter().GetResult();

        Check.Equal(InstallStatus.Applied, resultado.Status, "El cliente aplica con el updater real: " + resultado.Message);
        Check.Equal(hashNuevo, Banco.Hash(target), "El destino queda con el ejecutable nuevo");
        Check.True(File.Exists(Path.Combine(app, "CloudModzUpdater.exe")),
            "El updater sigue junto al programa tras aplicarse (no se mueve a la copia)");
        Check.Equal(target, launcher.LastRequest?.TargetPath, "El cliente pasa el destino correcto");
        Check.Equal(Path.Combine(app, "CloudModzUpdater.exe"), launcher.LastRequest?.UpdaterPath,
            "El cliente pasa el updater que sigue en la carpeta del programa");
        Check.True(Directory.Exists(install.BackupRoot) &&
            Directory.EnumerateFiles(install.BackupRoot, "backup.json", SearchOption.AllDirectories).Any(),
            "El cliente dejó su backup.json en la carpeta de copias");
    }
    // ---------- Hash incorrecto y destino bloqueado ----------

    private static void DestinoBloqueado()
    {
        using var banco = new Banco();
        var destino = banco.EscribirPe("CloudModzOptimizer.exe", Cero);
        var hashViejo = Banco.Hash(destino);
        var nuevo = banco.EscribirPe("nuevo.exe", Uno);
        var copia = banco.Ruta("backup", "1.2.3");

        // Hash incorrecto: no se toca el destino y el informe lo explica.
        var reporte = banco.Ruta("informe-hash.json");
        Check.Equal(4, banco.Ejecutar("--apply", "--file", nuevo, "--target", destino, "--backup", copia,
            "--hash", new string('C', 64), "--version", "1.0.0", "--report", reporte), "Hash incorrecto termina en 4");
        Check.Equal(hashViejo, Banco.Hash(destino), "Un hash incorrecto deja el destino intacto.");
        Check.False(Directory.Exists(copia), "Un hash incorrecto no crea la copia.");
        using (var documento = JsonDocument.Parse(File.ReadAllText(reporte)))
        {
            Check.False(documento.RootElement.GetProperty("ok").GetBoolean(), "El informe de fallo no marca ok.");
            Check.Equal(4, documento.RootElement.GetProperty("exitCode").GetInt32(), "exitCode del informe de fallo");
        }

        // Un proceso inocuo ya terminado no bloquea la aplicación.
        int pidInocuo;
        using (var inocuo = Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
               {
                   ArgumentList = { "/c", "exit 0" },
                   UseShellExecute = false,
                   CreateNoWindow = true
               }))
        {
            inocuo!.WaitForExit();
            pidInocuo = inocuo.Id;
        }

        Check.Equal(0, banco.Ejecutar("--apply", "--file", nuevo, "--target", destino, "--backup", copia,
            "--hash", Banco.Hash(nuevo), "--version", "1.0.0", "--parent-pid", pidInocuo.ToString(CultureInfo.InvariantCulture)),
            "Un proceso padre ya terminado no bloquea la aplicación: " + banco.MensajeUltimo);
        Check.Equal(hashViejo, Banco.Hash(Path.Combine(copia, "CloudModzOptimizer.exe")), "La copia guarda la versión anterior");

        // Destino bloqueado por otro proceso: nunca termina en silencio.
        var bloqueado = banco.EscribirPe("nuevo2.exe", "2.0.0.0");
        int codigoBloqueado;
        using (new FileStream(destino, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            codigoBloqueado = banco.Ejecutar("--apply", "--file", bloqueado, "--target", destino,
                "--backup", banco.Ruta("backup", "2.0.0"), "--hash", Banco.Hash(bloqueado), "--version", "2.0.0");
        }

        Check.True(codigoBloqueado is 2 or 6 or 7, "Un destino bloqueado se informa con su código: " + codigoBloqueado);
        Check.True(banco.CodigoUltimo is 2 or 6 or 7, "last-update.json registra el fallo del destino");
    }

    /// <summary>Espejo exacto del manifiesto privado de <c>UpdateInstaller</c>.</summary>
    private sealed class ManifiestoDeCopia
    {
        public string Version { get; set; } = string.Empty;
        public string ExecutablePath { get; set; } = string.Empty;
        public string Sha256 { get; set; } = string.Empty;
        public DateTimeOffset CreatedUtc { get; set; }
        public string ReplacedBySha256 { get; set; } = string.Empty;
        public string? UpdaterBackupPath { get; set; }
    }

    /// <summary>Carpeta temporal por prueba con su propio LOCALAPPDATA para que el updater no toque datos reales.</summary>
    private sealed class Banco : IDisposable
    {
        private readonly string _root = Path.Combine(Path.GetTempPath(), "cloudmodz-updater-tests", Guid.NewGuid().ToString("N")[..12]);

        public Banco()
        {
            Directory.CreateDirectory(_root);
            LocalAppData = Path.Combine(_root, "local");
            Directory.CreateDirectory(LocalAppData);
        }

        public string LocalAppData { get; }

        public string UltimoInforme => Path.Combine(LocalAppData, "CloudModz", "Optimizer", "updates", "last-update.json");

        public string MensajeUltimo
        {
            get
            {
                if (!File.Exists(UltimoInforme)) return "(sin informe)";
                using var documento = JsonDocument.Parse(File.ReadAllText(UltimoInforme));
                return documento.RootElement.GetProperty("message").GetString() ?? string.Empty;
            }
        }

        public int? CodigoUltimo
        {
            get
            {
                if (!File.Exists(UltimoInforme)) return null;
                using var documento = JsonDocument.Parse(File.ReadAllText(UltimoInforme));
                return documento.RootElement.GetProperty("exitCode").GetInt32();
            }
        }

        public string Ruta(params string[] partes)
        {
            var ruta = _root;
            foreach (var parte in partes) ruta = Path.Combine(ruta, parte);
            return ruta;
        }

        public string EscribirPe(string nombre, string version, ushort machine = 0x8664) =>
            EscribirRuta(Path.Combine(_root, nombre), Pe(version, machine));

        public string EscribirCopia(string nombre, string origen) =>
            EscribirRuta(Path.Combine(_root, nombre), File.ReadAllBytes(origen));

        public void EscribirCentinela(string version)
        {
            var carpeta = Path.Combine(LocalAppData, "CloudModz", "Optimizer", "updates");
            Directory.CreateDirectory(carpeta);
            File.WriteAllText(Path.Combine(carpeta, "startup-ok-" + version + ".json"), "{}");
        }

        private static string EscribirRuta(string ruta, byte[] contenido)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ruta)!);
            File.WriteAllBytes(ruta, contenido);
            return ruta;
        }

        public int Ejecutar(params string[] argumentos)
        {
            if (File.Exists(UltimoInforme)) File.Delete(UltimoInforme);

            var inicio = new ProcessStartInfo("dotnet")
            {
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
                WorkingDirectory = RepoRoot
            };
            inicio.ArgumentList.Add("run");
            inicio.ArgumentList.Add("--project");
            inicio.ArgumentList.Add(UpdaterProject);
            inicio.ArgumentList.Add("-c");
            inicio.ArgumentList.Add("Debug");
            inicio.ArgumentList.Add("--no-build");
            inicio.ArgumentList.Add("--");
            foreach (var argumento in argumentos) inicio.ArgumentList.Add(argumento);

            inicio.Environment["LOCALAPPDATA"] = LocalAppData;
            inicio.Environment["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1";
            inicio.Environment["DOTNET_NOLOGO"] = "1";
            inicio.Environment["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1";

            using var proceso = Process.Start(inicio) ?? throw new InvalidOperationException("No se pudo lanzar el updater de pruebas.");
            var salida = proceso.StandardOutput.ReadToEndAsync();
            var error = proceso.StandardError.ReadToEndAsync();
            if (!proceso.WaitForExit(180_000))
            {
                try { proceso.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
                throw new InvalidOperationException("El updater de pruebas no terminó a tiempo.");
            }

            Task.WaitAll(salida, error);
            var diagnostico = (salida.Result + error.Result).Trim();
            if (proceso.ExitCode != 0 && diagnostico.Contains("error MSB", StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidOperationException("No se pudo compilar CloudModz.Updater: " + diagnostico);
            }

            return proceso.ExitCode;
        }

        public static string Hash(string ruta) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(ruta)));

        /// <summary>
        /// PE mínimo con la estructura real de recursos que lee FileVersionInfo: cabecera MZ/PE, machine y
        /// VS_VERSION_INFO → StringFileInfo → 040904B0 → FileVersion y ProductVersion.
        /// </summary>
        public static byte[] Pe(string version, ushort machine = 0x8664)
        {
            var imagen = new byte[8192];
            imagen[0] = (byte)'M';
            imagen[1] = (byte)'Z';
            BitConverter.GetBytes(0x80).CopyTo(imagen, 0x3C);
            imagen[0x80] = (byte)'P';
            imagen[0x81] = (byte)'E';
            BitConverter.GetBytes(machine).CopyTo(imagen, 0x84);

            var hijos = new List<(string Clave, string Valor)>
            {
                ("CompanyName", "Cloud Modz"),
                ("FileDescription", "Cloud Modz Optimizer"),
                ("FileVersion", version),
                ("InternalName", "CloudModzOptimizer"),
                ("LegalCopyright", "Copyright (c) 2026 Cloud Modz"),
                ("OriginalFilename", "CloudModzOptimizer.exe"),
                ("ProductName", "Cloud Modz Optimizer"),
                ("ProductVersion", version)
            };

            // FileVersionInfo recorre el bloque con el tamaño que declara la cabecera, así que los tamaños
            // se calculan con la estructura real y no con una plantilla fija.
            static int TamanoBloque(string clave, int palabras, bool conValor, int contenido)
            {
                var propio = 6 + (clave.Length + 1) * 2 + (conValor ? 2 + palabras * 4 : 0);
                return Math.Max(Math.Max(propio, contenido), 26);
            }

            var bloqueHijos = 0;
            foreach (var (clave, valor) in hijos)
            {
                bloqueHijos += TamanoBloque(clave, valor.Length + 1, true, 0);
            }

            var bloqueStringFileInfo = TamanoBloque("StringFileInfo", hijos.Count, true, 240 + bloqueHijos);
            var bloqueLenguaje = TamanoBloque("040904B0", 0, false, 6 + hijos.Count * 26);
            var bloqueRaiz = TamanoBloque("VS_VERSION_INFO", 0, false, 240 + bloqueStringFileInfo + bloqueLenguaje);

            const int inicio = 0x90;
            const int directorio = 92;
            var siguiente = inicio + directorio + bloqueRaiz;
            siguiente += (4 - siguiente % 4) % 4;

            var contador = siguiente;
            var textos = new MemoryStream();
            int AnadirTexto(string texto)
            {
                var posicion = contador;
                var palabras = (texto.Length + 2) / 2;
                for (var i = 0; i < palabras; i++)
                {
                    var izquierda = i * 2 < texto.Length ? texto[i * 2] : '\0';
                    var derecha = i * 2 + 1 < texto.Length ? texto[i * 2 + 1] : '\0';
                    textos.Write(BitConverter.GetBytes((ushort)(izquierda | (derecha << 16))));
                }

                contador += palabras * 4;
                return posicion;
            }

            var claves = hijos.Select(hijo => AnadirTexto(hijo.Clave)).ToArray();
            var valores = hijos.Select(hijo => AnadirTexto(hijo.Valor)).ToArray();
            var cadenas = textos.ToArray();
            if (contador > imagen.Length)
            {
                throw new InvalidOperationException($"La imagen ficticia de {imagen.Length} bytes no admite {contador} bytes de versión.");
            }

            // Las direcciones son relativas al comienzo de VS_VERSION_INFO.
            void Bloque(int plantilla, int posicion, string clave, ushort palabras, int? posicionValor)
            {
                var total = TamanoBloque(clave, palabras, posicionValor is not null, 0);
                BitConverter.GetBytes((ushort)total).CopyTo(imagen, plantilla + posicion);
                BitConverter.GetBytes(palabras).CopyTo(imagen, plantilla + posicion + 2);
                for (var i = 0; i <= clave.Length; i++)
                {
                    BitConverter.GetBytes((ushort)(i < clave.Length ? clave[i] : '\0')).CopyTo(imagen, plantilla + posicion + 6 + i * 2);
                }

                if (posicionValor is not { } valor) return;
                BitConverter.GetBytes((ushort)1).CopyTo(imagen, plantilla + posicion + 6 + (clave.Length + 1) * 2);
                BitConverter.GetBytes((ushort)valor).CopyTo(imagen, plantilla + posicion + 8 + (clave.Length + 1) * 2);
            }

            var plantillaRaiz = inicio + directorio;
            var plantillaStringFileInfo = plantillaRaiz + 240;
            var plantillaHijos = plantillaStringFileInfo + 240;

            BitConverter.GetBytes(0xF4EE).CopyTo(imagen, plantillaRaiz);
            BitConverter.GetBytes((ushort)0x0001).CopyTo(imagen, plantillaRaiz + 4);
            BitConverter.GetBytes(0x00010000).CopyTo(imagen, plantillaRaiz + 8);
            BitConverter.GetBytes(0x00010000).CopyTo(imagen, plantillaRaiz + 16);
            BitConverter.GetBytes(0x003F).CopyTo(imagen, plantillaRaiz + 24);
            BitConverter.GetBytes(0x00040004).CopyTo(imagen, plantillaRaiz + 36);
            Bloque(plantillaRaiz, 6, "StringFileInfo", 1, bloqueRaiz);

            Bloque(plantillaStringFileInfo, 6, "040904B0", (ushort)hijos.Count, bloqueStringFileInfo);
            for (var i = 0; i < hijos.Count; i++)
            {
                // La posición del valor es absoluta dentro de VS_VERSION_INFO, que empieza en `inicio + 92`.
                Bloque(plantillaHijos, 6 + i * 26, hijos[i].Clave, (ushort)(hijos[i].Valor.Length + 1),
                    claves[i] - (inicio + 92));
                var descriptor = plantillaHijos + 6 + i * 26;
                var desplazamiento = 8 + (hijos[i].Clave.Length + 1) * 2;
                BitConverter.GetBytes((ushort)(valores[i] - (inicio + 92))).CopyTo(imagen, descriptor + desplazamiento);
            }

            cadenas.CopyTo(imagen, siguiente);
            return imagen;
        }

        public void Dispose()
        {
            try
            {
                if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Carpeta temporal: si Windows la retiene, la limpia el próximo arranque.
            }
        }
    }
}
