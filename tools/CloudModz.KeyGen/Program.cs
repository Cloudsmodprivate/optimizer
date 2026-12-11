using System.Security.Cryptography;
using CloudModz.Infrastructure.Licensing;

if (args.Length > 0 && args[0].Equals("verify", StringComparison.OrdinalIgnoreCase))
{
    return VerifyKeys(args[1..]);
}

if (args.Length == 1 && args[0] is "--interactive" or "-i")
{
    return RunInteractive();
}

// Doble clic sin argumentos: el menú evita que la consola se cierre de golpe.
if (args.Length == 0 && !Console.IsInputRedirected)
{
    return RunInteractive();
}

var plan = (LicensePlan?)null;
var count = 1;
var privateKeyPath = Path.Combine(AppContext.BaseDirectory, "license-private.pem");

for (var i = 0; i < args.Length; i++)
{
    var argument = args[i];
    if (argument is "-h" or "--help" or "/?")
    {
        PrintUsage();
        return 0;
    }

    if (argument is "--private-key" or "-k")
    {
        if (i + 1 >= args.Length)
        {
            Console.Error.WriteLine("Falta la ruta después de --private-key.");
            return 2;
        }

        privateKeyPath = args[++i];
        continue;
    }

    if (argument.StartsWith("--private-key=", StringComparison.Ordinal))
    {
        privateKeyPath = argument["--private-key=".Length..];
        continue;
    }

    if (plan is null && TryParsePlan(argument, out var parsedPlan))
    {
        plan = parsedPlan;
        continue;
    }

    if (int.TryParse(argument, out var parsedCount) && parsedCount is >= 1 and <= 100)
    {
        count = parsedCount;
        continue;
    }

    Console.Error.WriteLine($"Argumento no reconocido: {argument}");
    PrintUsage();
    return 2;
}

if (plan is null)
{
    PrintUsage();
    return 2;
}

return GenerateKeys(plan.Value, count, privateKeyPath);

static int GenerateKeys(LicensePlan plan, int count, string privateKeyPath)
{
    if (count is < 1 or > 100)
    {
        Console.Error.WriteLine("La cantidad debe estar entre 1 y 100.");
        return 2;
    }

    if (!File.Exists(privateKeyPath))
    {
        Console.Error.WriteLine($"No se encontró la clave privada: {privateKeyPath}");
        Console.Error.WriteLine("Coloca license-private.pem junto al ejecutable o usa --private-key <ruta>.");
        return 1;
    }

    ECDsa signingKey;
    try
    {
        signingKey = ECDsa.Create();
        signingKey.ImportFromPem(File.ReadAllText(privateKeyPath));
    }
    catch (Exception ex) when (ex is CryptographicException or IOException or UnauthorizedAccessException)
    {
        Console.Error.WriteLine($"No se pudo cargar la clave privada: {ex.Message}");
        return 1;
    }

    using (signingKey)
    {
        Console.WriteLine($"# Plan: {plan.Label()} · {plan.Description()}");
        Console.WriteLine($"# Keys generadas: {count} · emitidas {DateTimeOffset.Now:dd/MM/yyyy HH:mm}");
        Console.WriteLine();

        for (var i = 0; i < count; i++)
        {
            Console.WriteLine(LicenseKeyCodec.Create(plan, signingKey, DateTimeOffset.UtcNow));
        }
    }

    return 0;
}

static int RunInteractive()
{
    var privateKeyPath = Path.Combine(AppContext.BaseDirectory, "license-private.pem");

    try { Console.Title = "Cloud Modz KeyGen"; } catch (IOException) { }
    Console.WriteLine("Cloud Modz KeyGen · emisor local de keys");
    Console.WriteLine("==========================================");
    Console.WriteLine($"Clave privada: {privateKeyPath}");
    Console.WriteLine(File.Exists(privateKeyPath)
        ? "Estado: disponible."
        : "Estado: NO encontrada. La generación fallará hasta colocarla ahí.");
    Console.WriteLine();

    while (true)
    {
        Console.WriteLine("1. Generar key Lifetime");
        Console.WriteLine("2. Generar key Semanal (7 días)");
        Console.WriteLine("3. Verificar una key");
        Console.WriteLine("4. Verificar un archivo de keys");
        Console.WriteLine("0. Salir");
        Console.Write("Elige una opción: ");

        var option = Console.ReadLine();
        if (option is null) return 0;

        switch (option.Trim())
        {
            case "0":
                return 0;
            case "1":
                GenerateFromMenu(LicensePlan.Lifetime, privateKeyPath);
                break;
            case "2":
                GenerateFromMenu(LicensePlan.Weekly, privateKeyPath);
                break;
            case "3":
                VerifyFromMenu();
                break;
            case "4":
                VerifyFileFromMenu();
                break;
            default:
                Console.WriteLine("Opción no válida.");
                break;
        }
    }
}

static void GenerateFromMenu(LicensePlan plan, string privateKeyPath)
{
    Console.Write("Cantidad (1-100, Enter = 1): ");
    var input = Console.ReadLine();
    if (input is null) return;

    var count = 1;
    if (!string.IsNullOrWhiteSpace(input) &&
        (!int.TryParse(input.Trim(), out count) || count is < 1 or > 100))
    {
        Console.WriteLine("Cantidad no válida. Debe ser un número entre 1 y 100.");
        Pause();
        return;
    }

    GenerateKeys(plan, count, privateKeyPath);
    Pause();
}

static void VerifyFromMenu()
{
    Console.Write("Key: ");
    var key = Console.ReadLine();
    if (key is null) return;

    if (string.IsNullOrWhiteSpace(key))
    {
        Console.WriteLine("No escribiste ninguna key.");
        Pause();
        return;
    }

    VerifyKeys([key]);
    Pause();
}

static void VerifyFileFromMenu()
{
    Console.Write("Ruta del archivo (una key por línea): ");
    var path = Console.ReadLine();
    if (path is null) return;

    path = path.Trim().Trim('"');
    if (path.Length == 0)
    {
        Console.WriteLine("No escribiste ninguna ruta.");
        Pause();
        return;
    }

    VerifyKeys(["--file", path]);
    Pause();
}

static void Pause()
{
    Console.WriteLine();
    Console.Write("Pulsa Enter para volver al menú...");
    Console.ReadLine();
    Console.WriteLine();
}

static int VerifyKeys(string[] args)
{
    if (args.Any(IsHelp))
    {
        PrintVerifyUsage();
        return 0;
    }

    if (args.Length == 0 && !Console.IsInputRedirected)
    {
        PrintVerifyUsage();
        return 2;
    }

    var candidates = new List<string>();
    for (var i = 0; i < args.Length; i++)
    {
        var argument = args[i];

        if (argument is "--file" or "-f")
        {
            if (i + 1 >= args.Length)
            {
                Console.Error.WriteLine("Falta la ruta después de --file.");
                return 2;
            }

            if (!TryReadKeyFile(args[++i], candidates, out var fileError))
            {
                Console.Error.WriteLine(fileError);
                return 1;
            }

            continue;
        }

        if (argument.StartsWith("--file=", StringComparison.Ordinal))
        {
            if (!TryReadKeyFile(argument["--file=".Length..], candidates, out var fileError))
            {
                Console.Error.WriteLine(fileError);
                return 1;
            }

            continue;
        }

        if (argument.StartsWith("-", StringComparison.Ordinal))
        {
            Console.Error.WriteLine($"Opción no reconocida: {argument}");
            PrintVerifyUsage();
            return 2;
        }

        candidates.Add(argument);
    }

    // Permite: Get-Content keys.txt | CloudModz.KeyGen verify
    if (candidates.Count == 0 && Console.IsInputRedirected)
    {
        string? line;
        while ((line = Console.In.ReadLine()) is not null) candidates.Add(line);
    }

    var keys = candidates
        .Select(CleanKeyLine)
        .Where(key => key.Length > 0)
        .ToList();

    if (keys.Count == 0)
    {
        Console.Error.WriteLine("No se recibió ninguna key.");
        PrintVerifyUsage();
        return 2;
    }

    var valid = 0;
    var invalid = 0;
    foreach (var key in keys)
    {
        if (LicenseKeyValidator.Production.TryValidate(key, out var payload, out var error))
        {
            valid++;
            var duration = payload.Plan == LicensePlan.Lifetime
                ? "sin caducidad"
                : "7 días desde la activación";
            Console.WriteLine($"VÁLIDA    {payload.Plan.Label()}  {duration}  ID {payload.KeyId}  emitida {payload.IssuedAtUtc:dd/MM/yyyy}");
        }
        else
        {
            invalid++;
            Console.WriteLine($"NO VÁLIDA  {error}");
        }
    }

    Console.WriteLine();
    var validLabel = valid == 1 ? "válida" : "válidas";
    var invalidLabel = invalid == 1 ? "no válida" : "no válidas";
    Console.WriteLine($"Resumen: {valid} {validLabel}, {invalid} {invalidLabel}.");
    return invalid == 0 ? 0 : 1;
}

static string CleanKeyLine(string value)
{
    var trimmed = value.Trim();
    if (trimmed.Length == 0 || trimmed.StartsWith('#')) return string.Empty;
    return new string(trimmed.Where(c => !char.IsWhiteSpace(c)).ToArray());
}

static bool TryReadKeyFile(string path, List<string> keys, out string error)
{
    try
    {
        if (!File.Exists(path))
        {
            error = $"No se encontró el archivo de keys: {path}";
            return false;
        }

        keys.AddRange(File.ReadLines(path));
        error = string.Empty;
        return true;
    }
    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
    {
        error = $"No se pudo leer el archivo de keys: {ex.Message}";
        return false;
    }
}

static bool IsHelp(string value) => value is "-h" or "--help" or "/?";

static void PrintVerifyUsage()
{
    Console.WriteLine("Cloud Modz KeyGen · verificación de keys");
    Console.WriteLine();
    Console.WriteLine("Uso:");
    Console.WriteLine("  CloudModz.KeyGen verify <key> [key...]");
    Console.WriteLine("  CloudModz.KeyGen verify --file <ruta>");
    Console.WriteLine("  Get-Content keys.txt | CloudModz.KeyGen verify");
    Console.WriteLine();
    Console.WriteLine("Ejemplos:");
    Console.WriteLine("  CloudModz.KeyGen verify CMZ1...");
    Console.WriteLine("  CloudModz.KeyGen verify --file C:\\keys\\lote.txt");
    Console.WriteLine();
    Console.WriteLine("Código de salida: 0 todas válidas, 1 alguna no válida, 2 falta la key.");
}

static bool TryParsePlan(string value, out LicensePlan plan)
{
    switch (value.Trim().ToLowerInvariant())
    {
        case "lifetime":
        case "vida":
        case "permanente":
        case "permanent":
            plan = LicensePlan.Lifetime;
            return true;
        case "week":
        case "weekly":
        case "semana":
        case "semanal":
        case "7d":
            plan = LicensePlan.Weekly;
            return true;
        default:
            plan = default;
            return false;
    }
}

static void PrintUsage()
{
    Console.WriteLine("Cloud Modz KeyGen · emisor local de keys");
    Console.WriteLine();
    Console.WriteLine("Uso:");
    Console.WriteLine("  CloudModz.KeyGen lifetime [cantidad] [--private-key <ruta>]");
    Console.WriteLine("  CloudModz.KeyGen weekly [cantidad] [--private-key <ruta>]");
    Console.WriteLine("  CloudModz.KeyGen verify <key> [key...]");
    Console.WriteLine("  CloudModz.KeyGen verify --file <ruta>");
    Console.WriteLine("  CloudModz.KeyGen --interactive");
    Console.WriteLine();
    Console.WriteLine("Sin argumentos abre el menú interactivo.");
    Console.WriteLine();
    Console.WriteLine("Ejemplos:");
    Console.WriteLine("  CloudModz.KeyGen lifetime 5");
    Console.WriteLine("  CloudModz.KeyGen weekly 10 --private-key C:\\keys\\license-private.pem");
    Console.WriteLine("  CloudModz.KeyGen verify CMZ1...");
    Console.WriteLine("  CloudModz.KeyGen verify --file C:\\keys\\lote.txt");
    Console.WriteLine();
    Console.WriteLine("Cada key se vincula a la primera cuenta que la use.");
}
