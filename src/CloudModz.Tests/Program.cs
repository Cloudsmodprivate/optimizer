// Pruebas del optimizador: catálogo, clasificación, cuentas, licencias CKU, dirección de GitHub,
// selección de versión, descarga verificada, instalación con vuelta atrás y política del servidor.
// Se ejecutan con dobles en memoria: ninguna prueba sale a la red ni toca datos del usuario.

using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using CloudModz.Benchmark;
using CloudModz.Core.Abstractions;
using CloudModz.Core.Models;
using CloudModz.Infrastructure.Journal;
using CloudModz.Infrastructure.Licensing;
using CloudModz.Infrastructure.Persistence;
using CloudModz.Licensing;
using CloudModz.Optimization.Catalog;
using CloudModz.Update;
using CloudModz.Update.GitHub;
using CloudModz.Update.Install;
using CloudModz.Update.Policy;
using CloudModz.Update.Services;
using CloudModz.Update.Versioning;
using CloudModz.Tests;
using Microsoft.Extensions.Logging.Abstractions;

var cases = new List<(string Name, Func<Task> Body)>();

void Test(string name, Func<Task> body) => cases.Add((name, body));
void Sync(string name, Action body) => cases.Add((name, () => { body(); return Task.CompletedTask; }));

string TempDir()
{
    var path = Path.Combine(Path.GetTempPath(), "cloudmodz-tests", Guid.NewGuid().ToString("N")[..12]);
    Directory.CreateDirectory(path);
    return path;
}

// ---------- Catálogo ----------

var catalog = TweakCatalog.Build();

Sync("catálogo: al menos 400 ajustes únicos", () =>
{
    Check.True(catalog.Count >= 400, $"Hay {catalog.Count} ajustes.");
    Check.Equal(catalog.Count, catalog.Select(t => t.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(),
        "Ajustes únicos");
});

Sync("catálogo: al menos 220 ajustes de la ampliación universal", () =>
{
    var universal = catalog.Count(t => t.Id.StartsWith("ext.", StringComparison.OrdinalIgnoreCase));
    Check.True(universal >= 220, $"Ajustes ext.*: {universal}.");
});

Sync("catálogo: identificadores únicos", () =>
{
    var duplicates = catalog.GroupBy(t => t.Id, StringComparer.OrdinalIgnoreCase)
        .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
    Check.True(duplicates.Count == 0, "Duplicados: " + string.Join(", ", duplicates));
});

Sync("catálogo: 35 categorías declaradas", () =>
    Check.Equal(35, Enum.GetValues<TweakCategory>().Length, "Categorías declaradas"));

Sync("catálogo: las 35 categorías tienen ajustes", () =>
{
    var missing = Enum.GetValues<TweakCategory>()
        .Except(catalog.Select(t => t.Category))
        .Select(category => category.ToString())
        .ToList();
    Check.Equal(0, missing.Count, "Categorías sin ajustes: " + string.Join(", ", missing));
});

Sync("catálogo: textos completos en cada ajuste", () =>
{
    var incomplete = catalog.Where(t =>
        string.IsNullOrWhiteSpace(t.Name) || string.IsNullOrWhiteSpace(t.Description) ||
        string.IsNullOrWhiteSpace(t.ExpectedBenefit) || t.Changes.Count == 0).Select(t => t.Id).ToList();
    Check.True(incomplete.Count == 0, "Incompletos: " + string.Join(", ", incomplete.Take(10)));
});

Sync("catálogo: riesgo alto exige confirmación explícita", () =>
{
    var wrong = catalog.Where(t => t.Risk is RiskLevel.High or RiskLevel.Extreme && !t.RequiresExplicitConfirmation)
        .Select(t => t.Id).ToList();
    Check.True(wrong.Count == 0, "Sin confirmación: " + string.Join(", ", wrong.Take(10)));
});

Sync("catálogo: cada perfil agrupa suficientes ajustes", () =>
{
    var counts = Enum.GetValues<TweakProfile>()
        .ToDictionary(p => p, p => catalog.Count(t => t.Profiles.Contains(p)));

    var flojos = counts.Where(pair => pair.Value < 15).Select(pair => $"{pair.Key}={pair.Value}").ToList();
    Check.True(flojos.Count == 0, "Perfiles con pocos ajustes: " + string.Join(", ", flojos));
});

Sync("catálogo: los cuatro perfiles existen", () =>
    Check.Equal(4, Enum.GetValues<TweakProfile>().Length, "Perfiles declarados"));

Sync("catálogo: ningún ajuste de seguridad crítica se desactiva", () =>
{
    var forbidden = new[] { "windefend", "mpssvc", "wuauserv", "bits", "msiserver" };
    var risky = catalog
        .SelectMany(t => t.Changes.Select(c => (Tweak: t.Id, Change: c.Id + " " + c.Title)))
        .Where(pair => forbidden.Any(f => pair.Change.Contains(f, StringComparison.OrdinalIgnoreCase)))
        .Select(pair => pair.Tweak + " → " + pair.Change)
        .ToList();

    Check.True(risky.Count == 0, "Ajustes que tocan protecciones: " + string.Join(" | ", risky.Take(5)));
});

// ---------- Clasificación y refrigeración ----------

static HardwareSnapshot Snapshot(int threads, double ramGb, bool ssd, long gpuBytes) => new()
{
    Cpu = new CpuInfo(
        DetectedValue<string>.Detected("CPU de prueba"),
        DetectedValue<int>.Detected(Math.Max(2, threads / 2)),
        DetectedValue<int>.Detected(threads),
        DetectedValue<int>.Detected(3600)),
    Gpus =
    [
        new GpuInfo("GPU de prueba", GpuVendor.Nvidia, DetectedValue<string>.Detected("1.0"), DetectedValue<long>.Detected(gpuBytes))
    ],
    TotalMemoryBytes = DetectedValue<long>.Detected((long)(ramGb * 1024 * 1024 * 1024)),
    MemorySpeedMhz = DetectedValue<int>.Detected(3200),
    Modules = [new MemoryModule(DetectedValue<long>.Detected((long)(ramGb * 1024 * 1024 * 1024)), DetectedValue<int>.Detected(3200),
        DetectedValue<string>.Detected("Fabricante"), DetectedValue<string>.Detected("Modulo"))],
    Disks =
    [
        new DiskInfo("Disco de prueba", ssd ? StorageMedia.Ssd : StorageMedia.Hdd, DetectedValue<long>.Detected(512L * 1024 * 1024 * 1024),
            DetectedValue<long>.Detected(100L * 1024 * 1024 * 1024), true)
    ],
    Monitors = [],
    Os = new OperatingSystemInfo(DetectedValue<string>.Detected("Windows 11"), DetectedValue<string>.Detected("10.0"),
        DetectedValue<int>.Detected(26100), DetectedValue<string>.Detected("x64")),
    HasBattery = false,
    IsElevated = false,
    CapturedAt = DateTimeOffset.Now
};

Sync("clasificación: un equipo básico no se disfraza de gama alta", () =>
{
    var low = HardwareClassifier.Classify(Snapshot(2, 4, false, 512L * 1024 * 1024));
    Check.True(low.Tier is HardwareTier.VeryLowEnd or HardwareTier.LowEnd, "Nivel obtenido: " + low.Tier);
    Check.True(low.Reasons.Count > 0, "El equipo básico deja notas.");
});

Sync("clasificación: un equipo alto se clasifica con sus componentes reales", () =>
{
    var high = HardwareClassifier.Classify(Snapshot(24, 64, true, 16L * 1024 * 1024 * 1024));
    Check.True(high.Tier is HardwareTier.HighEnd or HardwareTier.Extreme, "Nivel obtenido: " + high.Tier);
    Check.True(high.SystemDiskIsSsd, "El sistema va en SSD.");
});

Sync("curva de ventilación: nunca baja del mínimo ni supera el máximo", () =>
{
    var curve = FanCurve.Default(CoolingProfile.Normal);
    for (var temperature = 20; temperature <= 100; temperature += 5)
    {
        var speed = curve.Evaluate(temperature);
        Check.True(speed >= FanCurve.MinPercent && speed <= FanCurve.MaxPercent,
            $"A {temperature} °C la velocidad {speed} se sale del rango.");
    }
});

Sync("curva de ventilación: una curva personalizada se normaliza y se ordena", () =>
{
    var curve = new FanCurve([
        new FanCurvePoint(90, 100),
        new FanCurvePoint(30, 20),
        new FanCurvePoint(60, 60),
        new FanCurvePoint(60, 70)
    ]);

    var points = curve.Points;
    Check.Equal(3, points.Count, "Puntos tras normalizar");
    for (var i = 1; i < points.Count; i++)
    {
        Check.True(points[i].TemperatureC > points[i - 1].TemperatureC, "Temperaturas estrictamente crecientes");
        Check.True(points[i].Percent >= points[i - 1].Percent, "Velocidad no decreciente");
    }
});

Sync("curva de ventilación: un perfil sin puntos válidos cae en la curva NORMAL", () =>
{
    var curve = new FanCurve([]);
    Check.Equal(FanCurve.DefaultPoints(CoolingProfile.Normal).Count, curve.Points.Count, "Se usa la curva normal");
});

// ---------- Preferencias ----------

Sync("preferencias: guardar y leer", () =>
{
    var store = new UserSettingsStore(TempDir());
    var settings = store.Load();
    settings.UpdateRepositoryUrl = "https://github.com/Cloudsmodprivate/optimizer";
    settings.BetaChannel = true;
    settings.GraceHours = 48;
    store.Save(settings);

    var reloaded = store.Load();
    Check.Equal("https://github.com/Cloudsmodprivate/optimizer", reloaded.UpdateRepositoryUrl, "Repositorio guardado");
    Check.True(reloaded.BetaChannel, "Canal beta guardado");
    Check.Equal(48, reloaded.GraceHours, "Ventana sin conexión");
});

Sync("preferencias: un archivo corrupto no rompe el arranque", () =>
{
    var folder = TempDir();
    File.WriteAllText(Path.Combine(folder, "settings.json"), "{ esto no es json");
    var settings = new UserSettingsStore(folder).Load();
    Check.True(settings.UpdateRepositoryUrl.StartsWith("https://github.com/", StringComparison.Ordinal),
        "Se usan los valores por defecto: " + settings.UpdateRepositoryUrl);
});

// ---------- Credenciales recordadas ----------

Sync("credenciales: se guardan cifradas y se recuperan", () =>
{
    var file = Path.Combine(TempDir(), "credentials.dat");
    Check.True(CredentialVault.TrySave("JugadorUno", "Clave_Secreta_123!", file), "Se guarda la credencial");
    var raw = File.ReadAllText(file);
    Check.True(!raw.Contains("Clave_Secreta_123!", StringComparison.Ordinal), "La contraseña no queda en claro");
    Check.True(!raw.Contains("JugadorUno", StringComparison.Ordinal), "El usuario no queda en claro");
    Check.True(CredentialVault.TryLoad(out var loaded, file), "Se puede leer la credencial");
    Check.Equal("JugadorUno", loaded!.UserName, "Usuario recuperado");
    Check.Equal("Clave_Secreta_123!", loaded.Password, "Contraseña recuperada");
});

Sync("credenciales: un archivo dañado no rompe el acceso", () =>
{
    var file = Path.Combine(TempDir(), "credentials.dat");
    File.WriteAllText(file, "{ basura");
    Check.True(!CredentialVault.TryLoad(out var loaded, file), "No se carga una credencial dañada");
    Check.True(loaded is null, "No devuelve datos");
});

Sync("credenciales: borrar elimina el archivo y no deja rastro", () =>
{
    var file = Path.Combine(TempDir(), "credentials.dat");
    CredentialVault.TrySave("JugadorUno", "Clave_Secreta_123!", file);
    CredentialVault.Clear(file);
    Check.True(!File.Exists(file), "El archivo se elimina");
    Check.True(!CredentialVault.TryLoad(out _, file), "Ya no se recupera");
});

// ---------- Diario ----------

Test("diario: registra, marca reversión y filtra pendientes", async () =>
{
    var journal = new FileJournal(Path.Combine(TempDir(), "journal"));
    var applied = await journal.RecordAsync(new JournalEntry
    {
        OperationId = JournalEntry.NewOperationId(),
        TweakId = "ext.prueba",
        TweakName = "Ajuste de prueba",
        Timestamp = DateTimeOffset.Now,
        Kind = OperationKind.Apply,
        Result = "Aplicado",
        Changes = [new JournalChange("cambio", "Cambio de prueba", "{}", true)]
    }, CancellationToken.None);

    var pending = await journal.GetAppliedEntriesAsync(CancellationToken.None);
    Check.Equal(1, pending.Count, "Pendientes tras aplicar");

    await journal.MarkRevertedAsync(applied.OperationId, CancellationToken.None);
    var afterRevert = await journal.GetAppliedEntriesAsync(CancellationToken.None);
    Check.Equal(0, afterRevert.Count, "Pendientes tras revertir");

    var all = await journal.GetAllEntriesAsync(10, CancellationToken.None);
    Check.Equal(1, all.Count, "Entradas totales");
});

// ---------- Comparación de rendimiento ----------

Sync("benchmark: la comparación distingue mejora y regresión", () =>
{
    var before = new BenchmarkRun("a", DateTimeOffset.Now, "equipo",
    [
        new BenchmarkMetric("cpu.single", "CPU un hilo", "ops/s", 1000, MetricSource.Measured, "medido"),
        new BenchmarkMetric("latency.timer", "Latencia del temporizador", "ms", 0.5, MetricSource.Measured, "medido")
    ]);
    var after = new BenchmarkRun("b", DateTimeOffset.Now.AddMinutes(5), "equipo",
    [
        new BenchmarkMetric("cpu.single", "CPU un hilo", "ops/s", 1200, MetricSource.Measured, "medido"),
        new BenchmarkMetric("latency.timer", "Latencia del temporizador", "ms", 0.4, MetricSource.Measured, "medido")
    ]);

    var deltas = BenchmarkSuite.Compare(before, after);
    Check.Equal(2, deltas.Count, "Métricas comparadas");
    Check.True(deltas.All(d => d.Improved), "Más operaciones y menos latencia son mejoras.");
    Check.True(deltas.Single(d => d.Id == "cpu.single").PercentChange > 0, "La CPU mejora");
});

Test("benchmark: mide datos reales del equipo y los guarda", async () =>
{
    var suite = new BenchmarkSuite(NullLogger<BenchmarkSuite>.Instance);
    var run = await suite.RunAsync("equipo-de-prueba", null, CancellationToken.None);
    Check.True(run.Metrics.Count > 0, "La batería devuelve métricas.");

    var store = new BenchmarkStore(TempDir());
    await store.SaveAsync(run, CancellationToken.None);
    var runs = await store.LoadAsync(10, CancellationToken.None);
    Check.Equal(1, runs.Count, "Mediciones guardadas");
    Check.Equal(run.Id, runs[0].Id, "Identificador conservado");
});

// ---------- Claves CKU ----------

const string ServerOwnerKey = "CKU-UDYR9-A8KDH-VYEYH-YQQHF";

Sync("CKU: una key real del servidor (checksum HMAC) se acepta localmente", () =>
{
    Check.True(CkuKey.IsCkuKey(ServerOwnerKey), "Prefijo CKU");
    Check.True(CkuKey.TryParse(ServerOwnerKey, out var ownerPayload, out var ownerError),
        $"La key del servidor debería validar su formato local ({ownerError}).");
    Check.Equal(ServerOwnerKey, ownerPayload.Canonical, "Forma canónica del owner");
    Check.True(ownerPayload.RawBytes.Length >= CkuKey.KeyIdBytes, "Bytes de identificador");

    for (var i = 0; i < 50; i++)
    {
        var key = CkuKey.Generate();
        Check.True(CkuKey.IsCkuKey(key), "Formato de key generada: " + key);
        Check.True(CkuKey.TryParse(key, out var payload, out var error), $"La key {key} debería ser válida ({error}).");
        Check.Equal(key, payload.Canonical, "Forma canónica");
        Check.True(payload.RawBytes.Length >= CkuKey.KeyIdBytes, "Bytes de identificador");
    }
});

Sync("CKU: mayúsculas, minúsculas, espacios y guiones se normalizan", () =>
{
    var messy = " " + ServerOwnerKey.ToLowerInvariant() + " ";
    var ungrouped = messy.Replace("-", string.Empty, StringComparison.Ordinal);
    var underscored = messy.Replace("-", "_");

    Check.True(CkuKey.TryParse(messy, out var withHyphens, out _), "Minúsculas con guiones");
    Check.True(CkuKey.TryParse(ungrouped, out var withoutHyphens, out _), "Sin guiones");
    Check.True(CkuKey.TryParse(underscored, out var withUnderscores, out _), "Con guiones bajos");
    Check.Equal(ServerOwnerKey, withHyphens.Canonical, "Normalización con minúsculas");
    Check.Equal(ServerOwnerKey, withoutHyphens.Canonical, "Normalización sin guiones");
    Check.Equal(ServerOwnerKey, withUnderscores.Canonical, "Normalización con guiones bajos");
});

Sync("CKU: el checksum HMAC lo valida el servidor, no el cliente", () =>
{
    var chars = ServerOwnerKey.ToCharArray();
    chars[^1] = chars[^1] == 'A' ? 'B' : 'A';
    Check.True(CkuKey.TryParse(new string(chars), out _, out _),
        "El cliente no debe rechazar por checksum local una key del servidor.");
});

Sync("CKU: formato incorrecto se rechaza con su motivo", () =>
{
    Check.False(CkuKey.TryParse("CMZ1-AAAAA-BBBBB-CCCCC-DDDDD", out _, out var prefix), "Prefijo ajeno");
    Check.Equal(CkuKeyError.BadPrefix, prefix, "Prefijo");
    Check.False(CkuKey.TryParse("CKU-2345", out _, out var length), "Demasiado corta");
    Check.Equal(CkuKeyError.BadLength, length, "Longitud");
    Check.False(CkuKey.TryParse("CKU-2345O-23456-789AB-CDEFG", out _, out var alphabet), "Letra O ambigua");
    Check.Equal(CkuKeyError.BadAlphabet, alphabet, "Alfabeto");
});

Sync("CKU: caracteres ambiguos 0, 1, I y O se rechazan; L y U son válidas", () =>
{
    foreach (var bad in new[] { '0', '1', 'I', 'O' })
    {
        var candidate = ServerOwnerKey[..^1] + bad;
        Check.False(CkuKey.TryParse(candidate, out _, out var error), $"Carácter {bad} debe rechazarse");
        Check.Equal(CkuKeyError.BadAlphabet, error, $"Motivo para {bad}");
    }

    Check.True(CkuKey.TryParse("CKU-2345L-23456-789AB-CDEFG", out var withL, out _), "La L es parte del alfabeto");
    Check.Equal("CKU-2345L-23456-789AB-CDEFG", withL.Canonical, "Forma canónica con L");
});

// ---------- Cuentas con servidor ----------

string NewAccountFile() => Path.Combine(TempDir(), "accounts.json");

(string Path, AuthenticationService Local, LicensingClient Client, FakeLicenseApi Api, PolicyStore Policy) Dual()
{
    var path = NewAccountFile();
    var local = new AuthenticationService(path);
    var api = new FakeLicenseApi();
    var policy = new PolicyStore();
    var client = new LicensingClient(local, api, LicenseServerOptions.Default, policy, new SessionTokenStore(), "maquina-de-prueba");
    return (path, local, client, api, policy);
}

Test("licencias: el registro con servidor guarda la cuenta como servidor", async () =>
{
    var (path, local, client, api, _) = Dual();
    var key = CkuKey.Generate();

    var result = await client.RegisterAsync("Olivia", "clave-segura-123", "clave-segura-123", key, CancellationToken.None);

    Check.True(result.Success, "Registro: " + result.Message);
    Check.Equal(AccessSource.Server, result.Access?.Source, "Origen del acceso");
    var account = local.Store.Load().Single();
    Check.Equal(AccountSource.Server, account.Source, "Fuente guardada");
    Check.True(account.KeyHash.Length > 0, "La key se guarda con hash.");
    Check.False(account.KeyHash.Contains(key, StringComparison.Ordinal), "La key no se guarda en claro.");
    Check.True(api.Calls.Contains("register:" + key), "Se llamó al registro del servidor.");
    Check.Equal(1, api.Calls.Count(c => c.StartsWith("activate:", StringComparison.Ordinal)), "Activaciones");
    Check.True(File.Exists(path), "La cuenta queda guardada en accounts.json.");
});

Test("licencias: la key duplicada en el servidor se rechaza con mensaje claro", async () =>
{
    var (path, _, client, api, _) = Dual();

    // El servidor rechaza el alta porque la key ya está en otra cuenta.
    api.AllowRegistration = false;

    var result = await client.RegisterAsync("Olivia", "clave-segura-123", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);
    await Task.Delay(50);

    Check.Equal(AuthOutcome.KeyInUse, result.Outcome, "Resultado: " + result.Message);
    Check.False(result.Success, "El registro debe fallar.");
    Check.True(result.Message.Contains("otra cuenta", StringComparison.OrdinalIgnoreCase), "Mensaje: " + result.Message);
    Check.False(File.Exists(path), "No se crea cuenta local.");
});

Test("licencias: key revocada y key caducada se distinguen", async () =>
{
    var (_, _, client, api, _) = Dual();

    // La cuenta se crea en el servidor; la key que se intenta activar ya no vale.
    api.ActivationFailureCode = "KEY_REVOKED";
    var revoked = await client.RegisterAsync("Ana", "clave-segura-123", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);
    await Task.Delay(50);

    api.ActivationFailureCode = "KEY_EXPIRED";
    var expired = await client.RegisterAsync("Bea", "clave-segura-123", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);
    await Task.Delay(50);

    Check.Equal(AuthOutcome.KeyRevoked, revoked.Outcome, "Revocada: " + revoked.Message);
    Check.False(revoked.Success, "Sin sesión con key revocada.");
    Check.Equal(AuthOutcome.Expired, expired.Outcome, "Caducada: " + expired.Message);
    Check.False(expired.Success, "Sin sesión con key caducada.");
});

Test("licencias: una key ligada a otro usuario no permite el alta", async () =>
{
    var (_, _, client, api, _) = Dual();
    api.ActivationFailureCode = "KEY_BOUND_TO_USER";

    var result = await client.RegisterAsync("Carlos", "clave-segura-123", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);
    await Task.Delay(50);

    Check.Equal(AuthOutcome.KeyBoundToAnotherUser, result.Outcome, "Resultado");
    Check.False(result.Success, "No hay sesión.");
});

Test("licencias: sin servidor no se inventa una entrada sin conexión", async () =>
{
    var (_, _, client, api, _) = Dual();
    api.Online = false;

    var result = await client.LoginAsync("Olivia", "clave-segura-123", CancellationToken.None);

    Check.False(result.Success, "No debería entrar.");
    Check.True(result.Outcome is AuthOutcome.ServerUnavailable or AuthOutcome.InvalidCredentials, "Resultado: " + result.Outcome);
});

Test("licencias: la política del servidor se guarda con la versión mínima", async () =>
{
    var (_, _, client, api, policy) = Dual();
    api.Policy = new PolicySnapshot("9.0.0", "9.1.0", true, false, "Versión obsoleta: actualiza para seguir usando el optimizador.");

    var result = await client.LoginAsync("Olivia", "clave-segura-123", CancellationToken.None);
    await Task.Delay(50);

    Check.True(result.Success, "Entrada: " + result.Message);
    Check.True(policy.Current.UpdateRequired, "La política exigía actualizar.");
    Check.Equal("9.0.0", policy.Current.MinimumVersion, "Versión mínima");
    Check.True(policy.Current.Message?.Contains("obsoleta", StringComparison.OrdinalIgnoreCase) == true, "Mensaje del servidor");
});

Test("licencias: la validación rechazada por licencia caducada detiene el acceso", async () =>
{
    var (_, _, client, api, _) = Dual();
    await client.RegisterAsync("Dani", "clave-segura-123", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);

    api.AllowValidation = false;
    api.ValidationCode = "LICENSE_EXPIRED";
    await Task.Delay(50);
    var validation = await client.ValidateAsync(CancellationToken.None);

    Check.Equal(ValidationOutcome.Expired, validation.Outcome, "Resultado de validación");
    Check.False(validation.Succeeded, "No sigue válida.");
});

Test("licencias: una cuenta CMZ1 antigua migra sin perder el archivo original", async () =>
{
    var path = NewAccountFile();
    using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var publicKey = signingKey.ExportSubjectPublicKeyInfo();
    var legacy = new AuthenticationService(path, new LicenseKeyValidator(publicKey));
    var key = LicenseKeyCodec.Create(LicensePlan.Lifetime, signingKey, DateTimeOffset.UtcNow);
    Check.True(legacy.Register("Miguel", "clave-segura-123", "clave-segura-123", key).Success, "Alta local previa");

    var api = new FakeLicenseApi();
    var client = new LicensingClient(legacy, api, LicenseServerOptions.Default, new PolicyStore(), new SessionTokenStore(), "maquina-de-prueba");
    var result = await client.MigrateAsync("Miguel", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);

    Check.True(result.Success, "Migración: " + result.Message);
    Check.Equal(AccountSource.Server, legacy.Store.Load().Single().Source, "La cuenta pasa a servidor");
    Check.True(File.Exists(path), "accounts.json sigue en su sitio tras migrar.");
    Check.True(api.Calls.Any(c => c.StartsWith("activate:", StringComparison.Ordinal)), "Se activó la key nueva");
});

Test("licencias: la parada de emergencia y el mantenimiento se distinguen del rechazo genérico", async () =>
{
    var (_, _, client, api, _) = Dual();
    await client.RegisterAsync("Dani", "clave-segura-123", "clave-segura-123", CkuKey.Generate(), CancellationToken.None);

    api.AllowValidation = false;
    api.ValidationCode = "EMERGENCY_STOP";
    await Task.Delay(50);
    var emergency = await client.ValidateAsync(CancellationToken.None);
    Check.Equal(ValidationOutcome.EmergencyStop, emergency.Outcome, "Parada de emergencia");
    Check.Equal("EMERGENCY_STOP", emergency.Code, "Código conservado");

    api.ValidationCode = "MAINTENANCE";
    var maintenance = await client.ValidateAsync(CancellationToken.None);
    Check.Equal(ValidationOutcome.Maintenance, maintenance.Outcome, "Mantenimiento");

    Check.Equal(AuthOutcome.ServerRejected, LicensingOutcomeMapper.ResolveOutcome("MAINTENANCE", true, false), "Login en mantenimiento");
    Check.Equal(AuthOutcome.ServerRejected, LicensingOutcomeMapper.ResolveOutcome("EMERGENCY_STOP", false, false), "Registro detenido");
    await Task.CompletedTask;
});

Test("licencias HTTP: notificaciones activas y códigos de bloqueo del servidor", async () =>
{
    var options = new LicenseServerOptions("https://cloudmodz.test", TimeSpan.FromHours(72), TimeSpan.FromSeconds(5));
    var handler = new StubHttpHandler
    {
        Responder = request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (path.EndsWith("/api/v1/auth/validate", StringComparison.Ordinal))
            {
                return StubHttpHandler.Json("""
                {
                  "ok": true, "valid": true,
                  "notifications": [
                    { "id": "n1", "title": "Aviso de mantenimiento", "body": "El sábado habrá parada.", "priority": "high", "publishUtc": "2026-01-15T10:00:00Z" },
                    { "id": "", "title": "Ignorada" }
                  ]
                }
                """);
            }

            if (path.EndsWith("/api/v1/auth/login", StringComparison.Ordinal))
            {
                return StubHttpHandler.Json("""{ "type": "about:blank", "title": "Servicio no disponible", "status": 503, "code": "MAINTENANCE", "detail": "Mantenimiento programado." }""",
                    System.Net.HttpStatusCode.ServiceUnavailable);
            }

            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }
    };

    using var http = new HttpClient(handler);
    using var api = new HttpLicenseApiClient(options, http, "1.3.0");
    var validation = await api.ValidateAsync("token-de-sesion", "maquina", CancellationToken.None);
    Check.True(validation.Valid, "Validación correcta");
    Check.Equal(1, validation.Notifications?.Count ?? 0, "Notificación válida");
    Check.Equal("Aviso de mantenimiento", validation.Notifications![0].Title, "Título");
    Check.Equal("high", validation.Notifications[0].Priority, "Prioridad");

    var login = await api.LoginAsync("Dani", "clave-segura-123", "maquina", CancellationToken.None);
    Check.False(login.Success, "Login bloqueado");
    Check.Equal("MAINTENANCE", login.ErrorCode, "Código de mantenimiento");
    Check.Equal("Mantenimiento programado.", login.Message, "Mensaje del servidor");
});

Test("licencias HTTP: política de optimizaciones y reporte de uso con Bearer", async () =>
{
    var options = new LicenseServerOptions("https://cloudmodz.test", TimeSpan.FromHours(72), TimeSpan.FromSeconds(5));
    var handler = new StubHttpHandler
    {
        Responder = request =>
        {
            var path = request.RequestUri?.AbsolutePath ?? string.Empty;
            if (request.Method == HttpMethod.Get && path.EndsWith("/api/v1/client/optimizations", StringComparison.Ordinal))
            {
                return StubHttpHandler.Json("""
                {
                  "ok": true,
                  "disabledIds": ["gpu.hags", "ext.telemetry.disabled"],
                  "optimizations": [
                    { "id": "cpu.timer-distribution", "name": "Timer", "status": "active", "risk": "low", "category": "CPU" }
                  ]
                }
                """);
            }

            if (request.Method == HttpMethod.Post && path.EndsWith("/api/v1/client/optimizations/usage", StringComparison.Ordinal))
            {
                return StubHttpHandler.Json("""{ "ok": true }""");
            }

            return new HttpResponseMessage(System.Net.HttpStatusCode.NotFound);
        }
    };

    using var http = new HttpClient(handler);
    using var api = new HttpLicenseApiClient(options, http, "1.3.0");
    var policy = await api.GetOptimizationsAsync("token-secreto", CancellationToken.None);
    Check.Equal(2, policy.DisabledIds.Count, "Deshabilitadas");
    Check.True(policy.IsDisabled("GPU.HAGS"), "Coincidencia sin distinguir mayúsculas");
    Check.Equal(1, policy.Optimizations.Count, "Catálogo activo");

    var reported = await api.ReportOptimizationUsageAsync("token-secreto", "gpu.hags", "success", CancellationToken.None);
    Check.True(reported, "Uso aceptado");
    var usageRequest = handler.Requests.Last(r => r.RequestUri!.AbsolutePath.EndsWith("/usage", StringComparison.Ordinal));
    Check.Equal("Bearer", usageRequest.Headers.Authorization?.Scheme, "Esquema Bearer");
    Check.Equal("token-secreto", usageRequest.Headers.Authorization?.Parameter, "Token enviado");
});

// ---------- Direcciones de GitHub ----------

Sync("GitHub: las direcciones válidas se normalizan", () =>
{
    Check.True(GitHubRepositoryUrl.TryParse("https://github.com/Cloudsmodprivate/optimizer", out var plain), "Dirección básica");
    Check.Equal("Cloudsmodprivate/optimizer", plain.Owner + "/" + plain.Repo, "Repositorio");
    Check.Equal("https://github.com/Cloudsmodprivate/optimizer", plain.Normalized, "Forma normalizada");
    Check.Equal("https://api.github.com/repos/Cloudsmodprivate/optimizer/releases", plain.ApiReleasesUrl, "API de releases");

    Check.True(GitHubRepositoryUrl.TryParse("https://github.com/Cloudsmodprivate/optimizer.git", out var withGit), "Sufijo .git");
    Check.Equal("optimizer", withGit.Repo, "El sufijo .git se descarta");

    Check.True(GitHubRepositoryUrl.TryParse("  https://github.com/Cloudsmodprivate/optimizer/  ", out var spaced), "Espacios");
    Check.Equal("Cloudsmodprivate/optimizer", spaced.Owner + "/" + spaced.Repo, "Recorte de espacios");
});

Sync("GitHub: una dirección inexistente o mal escrita se rechaza", () =>
{
    Check.False(GitHubRepositoryUrl.TryParse("https://github.com/Cloudsmodprivate", out _), "Falta el repositorio");
    Check.False(GitHubRepositoryUrl.TryParse("https://github.com/", out _), "Vacía");
    Check.False(GitHubRepositoryUrl.TryParse("Cloudsmodprivate/optimizer", out _), "Sin esquema");
    Check.False(GitHubRepositoryUrl.TryParse("https://github.com/a/b/tree/main", out _), "Rutas extra");
    Check.False(GitHubRepositoryUrl.TryParse("https://github.com/a/b?tab=readme", out _), "Consulta");
    Check.False(GitHubRepositoryUrl.TryParse("https://gitlab.com/a/b", out _), "Host ajeno");
});

Sync("GitHub: solo se acepta https", () =>
{
    Check.False(GitHubRepositoryUrl.TryParse("http://github.com/Cloudsmodprivate/optimizer", out _), "HTTP plano");
    Check.False(GitHubRepositoryUrl.TryParse("git@github.com:Cloudsmodprivate/optimizer.git", out _), "SSH");
    Check.True(GitHubRepositoryUrl.TryParse("https://GitHub.com/Cloudsmodprivate/optimizer", out _), "Host en mayúsculas");
});

// ---------- Versiones ----------

Sync("versiones: 1.10.0 es posterior a 1.9.2", () =>
{
    Check.True(SemVer.TryParse("1.10.0", out var newer), "1.10.0");
    Check.True(SemVer.TryParse("1.9.2", out var older), "1.9.2");
    Check.True(newer.CompareCore(older) > 0, "1.10.0 > 1.9.2");
    Check.True(older.CompareCore(newer) < 0, "Orden inverso");
});

Sync("versiones: la pre-release es anterior a la versión final", () =>
{
    Check.True(SemVer.TryParse("1.2.0", out var stable), "Estable");
    Check.True(SemVer.TryParse("1.2.0-beta.2", out var beta), "Beta");
    Check.True(SemVer.TryParse("1.2.0-beta.10", out var beta10), "Beta 10");
    Check.True(beta.CompareTo(stable) < 0, "beta < estable");
    Check.True(beta.CompareTo(beta10) < 0, "beta.2 < beta.10");
});

Sync("versiones: se rechazan formatos que no son SemVer", () =>
{
    Check.False(SemVer.TryParse("1.2", out _), "Dos componentes");
    Check.False(SemVer.TryParse("01.2.3", out _), "Ceros a la izquierda");
    Check.False(SemVer.TryParse("1.2.3.4", out _), "Cuatro componentes");
    Check.False(SemVer.TryParse("", out _), "Vacío");
    Check.True(SemVer.TryParse("v2.0.1+build.7", out var withBuild), "v con metadatos");
    Check.Equal("2.0.1", withBuild.ToString(), "Los metadatos de compilación se ignoran");
});

GitHubRelease FakeRelease(string tag, DateTimeOffset published, bool preRelease = false)
{
    if (!SemVer.TryParse(tag, out var version)) throw new InvalidOperationException("Versión de prueba inválida: " + tag);
    return new GitHubRelease(tag, version, tag, string.Empty, published, false, preRelease,
        [new GitHubReleaseAsset("CloudModzOptimizer.exe", "https://ejemplo.test/CloudModzOptimizer.exe", 1024, null)]);
}

Sync("versiones: sin actualización cuando la instalada es la última", () =>
{
    var releases = new[]
    {
        FakeRelease("v3.1.0", new DateTimeOffset(2026, 1, 10, 0, 0, 0, TimeSpan.Zero)),
        FakeRelease("v3.0.0", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
    };

    var selection = ReleaseSelector.Evaluate(releases, new SemVer(3, 1, 0, null), UpdateChannel.Stable, updateRequired: false);
    Check.Equal(VersionRelation.Same, selection.Relation, "Relación");
    Check.False(selection.HasUpdate, "No hay actualización");
});

Sync("versiones: la release más reciente se elige por SemVer, no por fecha", () =>
{
    var releases = new[]
    {
        FakeRelease("v1.9.2", new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero)),
        FakeRelease("v1.10.0", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
    };

    var selection = ReleaseSelector.Evaluate(releases, new SemVer(1, 9, 2, null), UpdateChannel.Stable, updateRequired: false);

    Check.True(selection.HasUpdate, "Hay actualización");
    Check.Equal("1.10.0", selection.Release?.DisplayVersion, "Versión elegida");
});

Sync("versiones: la beta solo aparece en el canal beta", () =>
{
    var releases = new[]
    {
        FakeRelease("v2.0.0", new DateTimeOffset(2026, 2, 1, 0, 0, 0, TimeSpan.Zero), preRelease: true),
        FakeRelease("v1.5.0", new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero))
    };

    var stable = ReleaseSelector.Evaluate(releases, new SemVer(1, 5, 0, null), UpdateChannel.Stable, updateRequired: false);
    var beta = ReleaseSelector.Evaluate(releases, new SemVer(1, 5, 0, null), UpdateChannel.Beta, updateRequired: false);

    Check.False(stable.HasUpdate, "Canal estable sin novedades");
    Check.True(beta.HasUpdate, "Canal beta con la pre-release");
    Check.Equal("2.0.0", beta.Release?.DisplayVersion, "Beta elegida");
});

// ---------- Descarga e instalación ----------

(byte[] Payload, string Sha256) RandomPayload(int size)
{
    var payload = new byte[size];
    Random.Shared.NextBytes(payload);
    return (payload, Convert.ToHexString(SHA256.HashData(payload)));
}

Test("instalación: una descarga cortada se reanuda con Range y termina íntegra", async () =>
{
    var root = TempDir();
    var (payload, expected) = RandomPayload(64 * 1024);
    var handler = new StubHttpHandler();
    var attempts = 0;
    handler.Responder = request =>
    {
        var range = request.Headers.Range;
        attempts++;
        if (range is null) return StubHttpHandler.Cut(payload, payload.Length / 2);

        var start = (int)range.Ranges.First().From!.Value;
        return StubHttpHandler.Tail(payload[start..]);
    };

    var downloader = new UpdateDownloader(new HttpClient(handler), updatesRoot: root);
    var reports = new List<DownloadProgress>();
    var result = await downloader.DownloadAsync("https://ejemplo.test/v/descargar/download", "1.2.3", payload.Length, expected,
        new Progress<DownloadProgress>(reports.Add), CancellationToken.None);

    Check.True(result.Ok, "Descarga: " + result.Message);
    Check.True(attempts >= 2, "Hubo reintento tras el corte.");
    Check.Equal(expected, result.Sha256, "Hash final");
    Check.True(File.Exists(result.Path!), "Archivo final presente");
    Check.Equal(payload.Length, new FileInfo(result.Path!).Length, "Tamaño descargado");
    Check.False(File.Exists(result.Path + ".part"), "No queda .part");
});

Test("instalación: un archivo descargado con hash incorrecto se borra", async () =>
{
    var root = TempDir();
    var (payload, _) = RandomPayload(2048);
    var handler = new StubHttpHandler { Responder = _ => StubHttpHandler.Full(payload) };
    var wrong = new string('A', 64);

    var downloader = new UpdateDownloader(new HttpClient(handler), updatesRoot: root);
    var result = await downloader.DownloadAsync("https://ejemplo.test/v/descargar/download", "2.0.0", payload.Length, wrong, null, CancellationToken.None);

    Check.False(result.Ok, "El hash no coincide.");
    Check.Equal(VerificationStatus.HashMismatch, result.Verification?.Status, "Motivo");
    Check.True(result.Message.Contains("descartado", StringComparison.OrdinalIgnoreCase), "Mensaje: " + result.Message);
    var folder = Path.Combine(root, "2.0.0");
    Check.False(Directory.Exists(folder) && Directory.EnumerateFiles(folder).Any(), "No queda ningún archivo de la versión descartada.");
});

Test("instalación: si el updater falla, la copia de seguridad restaura la versión anterior", async () =>
{
    var current = TempDir();
    var backupRoot = Path.Combine(TempDir(), "backup");
    var target = Path.Combine(current, "CloudModzOptimizer.exe");
    var originalBytes = new byte[4096];
    Random.Shared.NextBytes(originalBytes);
    File.WriteAllBytes(target, originalBytes);
    var oldHash = Convert.ToHexString(SHA256.HashData(originalBytes));

    var updaterPath = Path.Combine(current, "CloudModzUpdater.exe");
    File.WriteAllBytes(updaterPath, [0x4D, 0x5A]);
    var launcher = new FakeUpdaterLauncher { Succeeds = false, UpdaterPath = updaterPath };

    var installer = new UpdateInstaller(new UpdateDownloader(new HttpClient(new StubHttpHandler()), updatesRoot: TempDir()),
        launcher, new UpdateHistoryStore(Path.Combine(TempDir(), "updates")), backupRoot, target);

    var newFile = Path.Combine(TempDir(), "CloudModzOptimizer.exe");
    File.WriteAllBytes(newFile, [1, 2, 3]);
    var prepared = new PreparedUpdate("9.9.9", newFile, new string('B', 64),
        new VerificationResult(VerificationStatus.Verified, "listo", new string('B', 64)));

    var install = await installer.InstallAsync(prepared, CancellationToken.None);
    Check.Equal(InstallStatus.Failed, install.Status, "Estado de instalación");
    Check.True(install.Message.Contains("bloqueado", StringComparison.OrdinalIgnoreCase), "Mensaje: " + install.Message);

    // El ejecutable y el updater se movieron a la copia: la restauración se aplica en el sitio donde
    // indica la aplicación, sin volver a respaldar la copia que se está reinstalando.
    File.WriteAllBytes(target, [0x4D, 0x5A]);
    installer.RefreshExecutablePath();

    var backupVersion = installer.FindLatestBackupVersion();
    Check.True(backupVersion is not null, "Se localiza la copia de seguridad.");
    Check.True(File.Exists(Path.Combine(backupRoot, backupVersion!, "backup.json")), "Manifiesto de copia");

    // El updater se movió con la copia: se deja otra vez junto al ejecutable antes de restaurar.
    File.WriteAllBytes(updaterPath, [0x4D, 0x5A]);
    launcher.Succeeds = true;
    var restore = await installer.ApplyBackupAsync(backupVersion!, CancellationToken.None);
    Check.Equal(InstallStatus.Applied, restore.Status, "Restauración: " + restore.Message);
    Check.Equal(oldHash, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(target))), "El ejecutable vuelve a ser el anterior");
});
Sync("instalación: sin hash publicado no se instala nada", () =>
{
    var path = Path.Combine(TempDir(), "CloudModzOptimizer.exe");
    File.WriteAllBytes(path, [1, 2, 3]);

    var verification = UpdateVerifier.Verify(path, string.Empty, new SemVer(1, 0, 0, null));
    Check.Equal(VerificationStatus.NoHashPublished, verification.Status, "Estado");
    Check.False(verification.Ok, "No apto para instalar.");
});

// ---------- Sección de actualizaciones ----------

string ReleaseJson(string tag, string body, bool preRelease = false, long size = 1024, string? digest = null)
{
    var digestField = digest is null ? string.Empty : $",\n          \"digest\": \"sha256:{digest}\"";
    return $$"""
        [
          {
            "tag_name": "{{tag}}",
            "name": "Cloud Modz Optimizer {{tag}}",
            "body": {{JsonSerializer.Serialize(body)}},
            "draft": false,
            "prerelease": {{(preRelease ? "true" : "false")}},
            "published_at": "2026-02-01T10:00:00Z",
            "assets": [
              {
                "name": "CloudModzOptimizer.exe",
                "browser_download_url": "https://github.com/Cloudsmodprivate/optimizer/releases/download/{{tag}}/CloudModzOptimizer.exe",
                "size": {{size}}{{digestField}}
              }
            ]
          }
        ]
        """;
}

UpdaterService ServiceFor(string json, System.Net.HttpStatusCode status, SemVer installed, StubHttpHandler handler)
{
    handler.Responder = _ => status == System.Net.HttpStatusCode.OK
        ? StubHttpHandler.Json(json)
        : new HttpResponseMessage(status);
    var client = new GitHubReleaseClient(new HttpClient(handler), serverBaseUrl: null);
    return new UpdaterService(client, new UpdatePolicyProvider(), () => installed.ToString());
}

Test("actualizaciones: repositorio inexistente se explica con claridad", async () =>
{
    var service = ServiceFor(string.Empty, System.Net.HttpStatusCode.NotFound, new SemVer(1, 0, 0, null), new StubHttpHandler());
    var result = await service.CheckAsync("https://github.com/Cloudsmodprivate/no-existe", UpdateChannel.Stable, null, CancellationToken.None);

    Check.Equal(CheckOutcome.RepositoryNotFound, result.Outcome, "Resultado");
    Check.True(result.Message.Contains("no existe", StringComparison.OrdinalIgnoreCase), "Mensaje: " + result.Message);
});

Test("actualizaciones: un repositorio privado sin permiso se explica sin reintentos", async () =>
{
    var service = ServiceFor(string.Empty, System.Net.HttpStatusCode.Forbidden, new SemVer(1, 0, 0, null), new StubHttpHandler());
    var result = await service.CheckAsync("https://github.com/Cloudsmodprivate/privado", UpdateChannel.Stable, null, CancellationToken.None);

    Check.Equal(CheckOutcome.RepositoryPrivate, result.Outcome, "Resultado");
    Check.True(result.Message.Contains("privado", StringComparison.OrdinalIgnoreCase), "Mensaje: " + result.Message);
});

Test("actualizaciones: una dirección que no es de GitHub se rechaza sin ninguna petición", async () =>
{
    var handler = new StubHttpHandler();
    var service = ServiceFor(string.Empty, System.Net.HttpStatusCode.OK, new SemVer(1, 0, 0, null), handler);

    var result = await service.CheckAsync("http://github.com/Cloudsmodprivate/optimizer", UpdateChannel.Stable, null, CancellationToken.None);

    Check.False(result.HasUpdate, "No hay actualización.");
    Check.Equal(0, handler.Requests.Count, "No se hizo ninguna petición HTTP");
});

Test("actualizaciones: se detecta una versión nueva y se lee el hash publicado", async () =>
{
    var sha = new string('C', 64);
    var service = ServiceFor(ReleaseJson("v1.4.0", "## Cambios\n* Ajustes más rápidos\n- Corregido el arranque\nSHA256: " + sha, digest: sha),
        System.Net.HttpStatusCode.OK, new SemVer(1, 0, 0, null), new StubHttpHandler());

    var result = await service.CheckAsync("https://github.com/Cloudsmodprivate/optimizer", UpdateChannel.Stable, null, CancellationToken.None);

    Check.Equal(CheckOutcome.UpdateAvailable, result.Outcome, "Resultado");
    Check.Equal("1.4.0", result.Release?.DisplayVersion, "Versión nueva");
    Check.True(result.HasUpdate, "Hay actualización.");
    var asset = result.Release!.FindExecutable();
    Check.True(asset is not null, "La release publica el ejecutable.");
    Check.Equal(sha, await service.ResolveExpectedHashAsync(result.Release!, asset!, CancellationToken.None), "Hash esperado");
});

Test("actualizaciones: con la última versión instalada no se ofrece nada", async () =>
{
    var service = ServiceFor(ReleaseJson("v1.4.0", "Sin cambios"), System.Net.HttpStatusCode.OK, new SemVer(1, 4, 0, null), new StubHttpHandler());
    var result = await service.CheckAsync("https://github.com/Cloudsmodprivate/optimizer", UpdateChannel.Stable, null, CancellationToken.None);

    Check.Equal(CheckOutcome.UpToDate, result.Outcome, "Resultado");
    Check.True(result.Message.Contains("última", StringComparison.OrdinalIgnoreCase), "Mensaje: " + result.Message);
});

Test("actualizaciones: una política que exige actualizar bloquea antes de consultar GitHub", async () =>
{
    var handler = new StubHttpHandler();
    var policy = new UpdatePolicyProvider();
    policy.Apply(new UpdatePolicy("2.0.0", "2.1.0", true, false, "Versión no admitida.", UpdatePolicy.VersionBlockedCode, DateTimeOffset.UtcNow));
    var service = new UpdaterService(new GitHubReleaseClient(new HttpClient(handler), serverBaseUrl: null), policy, () => "1.0.0");

    var result = await service.CheckAsync("https://github.com/Cloudsmodprivate/optimizer", UpdateChannel.Stable, null, CancellationToken.None);

    Check.Equal(CheckOutcome.BlockedByPolicy, result.Outcome, "Resultado");
    Check.True(result.Blocked, "Marcado como bloqueado.");
    Check.Equal(0, handler.Requests.Count, "No se consultó GitHub con la versión bloqueada.");
});

// ---------- Firma y manifiesto del ejecutable ----------

Sync("firma: un ejecutable sin firma Authenticode se detecta", () =>
{
    var path = Path.Combine(TempDir(), "sin-firma.exe");
    File.WriteAllBytes(path, [0x4D, 0x5A, 0x90, 0x00, 0x03]);
    var signature = SignatureVerifier.Verify(path);
    Check.True(signature.Status is SignatureStatus.NotSigned or SignatureStatus.Untrusted or SignatureStatus.Error,
        "Estado de la firma: " + signature.Status);
});

Sync("manifiesto: exige versión SemVer y hash SHA-256 publicados", () =>
{
    var manifest = new UpdateManifest { Version = "1.4.0", DownloadUrl = "https://ejemplo.test/app.exe", Sha256 = new string('A', 64) };
    Check.True(SemVer.TryParse(manifest.Version, out var version), "La versión del manifiesto es SemVer.");
    Check.Equal("1.4.0", version.ToString(), "Versión del manifiesto");
    Check.True(ReleaseIntegrity.IsSha256(manifest.Sha256), "El hash es SHA-256.");
    Check.False(ReleaseIntegrity.IsSha256("no-es-un-hash"), "Un texto cualquiera no es un hash.");
});
// ---------- Claves y cuentas clásicas ----------

Sync("licencias: valida la firma y rechaza una key manipulada", () =>
{
    using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var validator = new LicenseKeyValidator(signingKey.ExportSubjectPublicKeyInfo());
    var valid = LicenseKeyCodec.Create(LicensePlan.Lifetime, signingKey, DateTimeOffset.UtcNow);

    var accepted = validator.TryValidate(valid, out _, out var acceptedError);
    Check.True(accepted, "La key firmada debería ser válida: " + acceptedError);

    var tampered = valid[..^1] + (valid[^1] == 'A' ? 'B' : 'A');
    var rejected = validator.TryValidate(tampered, out _, out var rejectedError);
    Check.False(rejected, "La key manipulada no cuela: " + rejectedError);
});

Test("cuentas: registra, entra y no reutiliza la key en otra cuenta", async () =>
{
    var path = Path.Combine(TempDir(), "accounts.json");
    using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var service = new AuthenticationService(path, new LicenseKeyValidator(signingKey.ExportSubjectPublicKeyInfo()));
    var key = LicenseKeyCodec.Create(LicensePlan.Lifetime, signingKey, DateTimeOffset.UtcNow);

    Check.True(service.Register("Olivia", "clave-segura-123", "clave-segura-123", key).Success, "Alta correcta");
    Check.True(service.Login("olivia", "clave-segura-123").Success, "Entrada correcta");
    var duplicate = service.Register("Otra", "clave-segura-123", "clave-segura-123", key);
    Check.Equal(AuthOutcome.KeyInUse, duplicate.Outcome, "Key ya en uso");
    await Task.CompletedTask;
});

Test("cuentas: la key semanal caduca a los 7 días y se puede renovar", async () =>
{
    var path = Path.Combine(TempDir(), "accounts.json");
    var now = new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero);
    var clock = new FixedTimeProvider(now);
    using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var publicKey = signingKey.ExportSubjectPublicKeyInfo();
    var service = new AuthenticationService(path, new LicenseKeyValidator(publicKey), clock);
    var weekly = LicenseKeyCodec.Create(LicensePlan.Weekly, signingKey, now);

    Check.True(service.Register("Olivia", "clave-segura-123", "clave-segura-123", weekly).Success, "Alta");

    var expired = new AuthenticationService(path, new LicenseKeyValidator(publicKey), new FixedTimeProvider(now.AddDays(8)));
    var login = expired.Login("Olivia", "clave-segura-123");
    Check.Equal(AuthOutcome.Expired, login.Outcome, "Caducada");

    var renewed = LicenseKeyCodec.Create(LicensePlan.Weekly, signingKey, now);
    var renewal = expired.Renew("Olivia", "clave-segura-123", renewed);
    Check.True(renewal.Success, "Renovación: " + renewal.Message);
    await Task.CompletedTask;
});

Test("cuentas: un archivo dañado no se sobrescribe", async () =>
{
    var path = Path.Combine(TempDir(), "accounts.json");
    File.WriteAllText(path, "{ esto no es json");
    using var signingKey = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    var service = new AuthenticationService(path, new LicenseKeyValidator(signingKey.ExportSubjectPublicKeyInfo()));

    var result = service.Login("Olivia", "clave-segura-123");
    Check.Equal(AuthOutcome.StorageError, result.Outcome, "Error de almacén");
    Check.Equal("{ esto no es json", File.ReadAllText(path), "El archivo original queda intacto");
    await Task.CompletedTask;
});

// ---------- Actualizador independiente ----------

UpdaterTests.Register(Test);

// ---------- Ejecución ----------

var failures = 0;
var watch = Stopwatch.StartNew();

foreach (var (name, body) in cases)
{
    try
    {
        await body();
        Console.WriteLine($"PASA   {name}");
    }
    catch (Exception ex)
    {
        failures++;
        Console.WriteLine($"FALLA  {name}\n       {ex.Message}");
    }
}

watch.Stop();

Console.WriteLine();
Console.WriteLine($"{cases.Count - failures} de {cases.Count} pruebas correctas en {watch.Elapsed.TotalSeconds:0.0} s.");
Console.WriteLine(failures == 0 ? "RESULTADO: TODO CORRECTO" : $"RESULTADO: {failures} PRUEBAS FALLIDAS");

return failures == 0 ? 0 : 1;

internal sealed class FixedTimeProvider(DateTimeOffset now) : TimeProvider
{
    public override DateTimeOffset GetUtcNow() => now;
}

internal static class Check
{
    public static void True(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    public static void False(bool condition, string message)
    {
        if (condition) throw new InvalidOperationException(message);
    }

    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"{what}: esperado {expected}, obtenido {actual}.");
        }
    }
}
