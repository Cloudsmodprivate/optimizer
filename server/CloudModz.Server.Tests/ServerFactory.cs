using CloudModz.Server;
using CloudModz.Server.Hosting;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;

namespace CloudModz.Server.Tests;

/// <summary>
/// Servidor en memoria para un test: carpeta temporal propia, base de datos SQLite propia (borrada al
/// terminar), reloj controlado (<see cref="FakeTimeProvider"/>) y cliente HTTP con IP fija.
/// </summary>
public sealed partial class ServerFactory : WebApplicationFactory<Program>
{
    public const string OwnerUser = "owner";
    public const string OwnerPassword = "OwnerPruebas2026!";
    public const string ChecksumSecret = "checksum-de-pruebas-con-32-caracteres-0234";

    /// <summary>Prueba de acceso del owner en Development (igual en toda la ejecución de tests).</summary>
    public static readonly string OwnerToken = "prueba-de-owner-2026";

    public string DataDirectory { get; }
    public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 15, 12, 0, 0, TimeSpan.Zero));
    /// <summary>
    /// Límites amplios por defecto: los tests funcionales no deben chocar con la ventana por IP. Los tests
    /// del limitador fijan sus propios valores antes de arrancar el servidor.
    /// </summary>
    public RateLimitOptions RateLimits { get; set; } = new()
    {
        AuthPerIpPerMinute = 1_000,
        AuthPerIpPerHour = 10_000,
        AuthPerUserLimit = 1_000
    };
    public string GitHubToken { get; private set; } = string.Empty;
    public IReadOnlyList<string> ConfiguredWhitelist { get; set; } = [];
    public const string DefaultIp = "127.0.0.1";

    public string ClientIp { get; set; } = DefaultIp;

    public ServerFactory()
    {
        DataDirectory = Path.Combine(Path.GetTempPath(), "cloudmodz-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(DataDirectory);

        // El delegado se fija en el constructor: Startup.ConfigureServices llama a ServerOptions.Load antes de
        // que el host de prueba ejecute las acciones registradas con ConfigureServices.
        var factory = this;
        ServerOptions.Configure = (configuration, baseOptions) =>
        {
            // El hook es global al proceso: solo se aplica a la configuración de un host de prueba (SIEMPRE
            // lleva CLOUDMODZ_DATA_DIR apuntando a su carpeta temporal). Los tests de ServerOptions construyen
            // su propia IConfiguration y deben leer el entorno real sin estas sobrescrituras.
            if (string.IsNullOrWhiteSpace(configuration["CLOUDMODZ_DATA_DIR"])) return baseOptions;

            var configured = baseOptions with
            {
                EnvironmentName = "Development",
                IsDevelopment = true,
                GitHubToken = factory.GitHubToken,
                RateLimit = factory.RateLimits,
                GitHubRepositoryWhitelist = factory.ConfiguredWhitelist,
                ClockOverride = factory.Clock,
                ChecksumSecret = System.Text.Encoding.UTF8.GetBytes(ChecksumSecret),
                GitHubClient = factory.GitHubClient,
                // Prueba de acceso del owner en Development: no consume el limite de intentos entre tests.
                OwnerLoginProof = OwnerToken
            };
            configured = configured with { TimeProvider = factory.Clock };
            factory.OptionsOverride = configured;
            System.IO.File.AppendAllText(@"C:\Users\JANDRIEL\AppData\Local\Temp\cloudmodz-hook.txt", "hook applied dev=" + configured.IsDevelopment + " secret=" + System.Text.Encoding.UTF8.GetString(configured.ChecksumSecret).Substring(0, 8) + " clock=" + configured.TimeProvider.GetUtcNow().ToString("O") + Environment.NewLine);
            return configured;
        };
    }

    public string DatabasePath => Path.Combine(DataDirectory, "cloudmodz.db");

    /// <summary>Opciones efectivas del servidor ya arrancado (sin arrancarlo solo para leerlas).</summary>
    public ServerOptions Options => OptionsOverride ?? Server.Services.GetRequiredService<ServerOptions>();

    private ServerOptions? OptionsOverride { get; set; }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Development");
        builder.ConfigureAppConfiguration((_, configuration) =>
        {
            configuration.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["CloudModz:DataDir"] = ".",
                ["CLOUDMODZ_DATA_DIR"] = DataDirectory,
                ["CLOUDMODZ_CHECKSUM_SECRET"] = ChecksumSecret,
                ["CLOUDMODZ_OWNER_USER"] = OwnerUser,
                ["CLOUDMODZ_OWNER_PASSWORD"] = OwnerPassword,
                ["CLOUDMODZ_HTTPS_REDIRECTION"] = "false",
                ["CLOUDMODZ_ENVIRONMENT"] = "Development",
                ["ASPNETCORE_ENVIRONMENT"] = "Development",
                ["DOTNET_ENVIRONMENT"] = "Development",
                ["CLOUDMODZ_PBKDF2_ITERATIONS"] = "10000",
                ["CloudModz:Auth:PasswordIterations"] = "10000"
            });
        });

        builder.UseSetting("CloudModz:DataDir", DataDirectory);
        builder.ConfigureServices(services =>
        {
            services.AddSingleton<IHostLifetime, NoopLifetime>();
            services.AddSingleton<IStartupFilter>(new RemoteIpStartupFilter(this));
        });
    }

    /// <summary>Cliente HTTP cuyos paquetes salen con la IP indicada (partición de rate limit).</summary>
    public HttpClient CreateClient(string ip)
    {
        ClientIp = ip;
        return CreateClient();
    }

    public sealed override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        CleanupDataDirectory();
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) CleanupDataDirectory();
    }

    private void CleanupDataDirectory()
    {
        try
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            if (Directory.Exists(DataDirectory)) Directory.Delete(DataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Windows puede retener el archivo WAL unos milisegundos; el sistema limpia %TEMP%.
        }
    }

    private sealed class NoopLifetime : IHostLifetime
    {
        public Task WaitForStartAsync(CancellationToken cancellationToken) => Task.CompletedTask;
        public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
    }

    /// <summary>Fija <c>Connection.RemoteIpAddress</c> con la IP del test para que el rate limit sea determinista.</summary>
    private sealed class RemoteIpStartupFilter : IStartupFilter
    {
        private readonly ServerFactory _factory;

        public RemoteIpStartupFilter(ServerFactory factory) => _factory = factory;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(_factory.ClientIp);
                await nextMiddleware(context).ConfigureAwait(false);
            });
            next(app);
        };
    }
}

/// <summary>Utilidades de prueba: nombres únicos de usuario y dispositivos.</summary>
internal static class TestData
{
    private static int Counter;

    /// <summary>Usuario válido (letras y dígitos, 3..24) y único por test.</summary>
    public static string UniqueUser(string baseName)
    {
        var suffix = Interlocked.Increment(ref Counter).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var clean = new string(baseName.Where(char.IsAsciiLetterOrDigit).ToArray());
        var trimmed = clean.Length > 16 ? clean[..16] : clean;
        return trimmed + "-" + suffix;
    }

    public static string NewDevice() => "dev-" + Guid.NewGuid().ToString("N")[..12];
}
