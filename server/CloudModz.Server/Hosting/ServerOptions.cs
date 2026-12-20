namespace CloudModz.Server.Hosting;

/// <summary>
/// Configuración completa del servidor. Se lee de <c>appsettings.json</c> (sección <c>CloudModz</c>) y se
/// sobrescribe con variables de entorno, que son la fuente de verdad en producción:
/// <list type="bullet">
/// <item><c>CLOUDMODZ_DATA_DIR</c></item>
/// <item><c>CLOUDMODZ_CHECKSUM_SECRET</c></item>
/// <item><c>CLOUDMODZ_OWNER_USER</c>, <c>CLOUDMODZ_OWNER_PASSWORD</c></item>
/// <item><c>CLOUDMODZ_GITHUB_TOKEN</c>, <c>CLOUDMODZ_GITHUB_WHITELIST</c>, <c>CLOUDMODZ_GITHUB_API</c></item>
/// <item><c>CLOUDMODZ_HTTPS_REDIRECTION</c>, <c>CLOUDMODZ_TRUSTED_PROXIES</c></item>
/// <item><c>CLOUDMODZ_SESSION_DAYS</c>, <c>CLOUDMODZ_MAX_FAILED_ATTEMPTS</c>, <c>CLOUDMODZ_LOCKOUT_MINUTES</c></item>
/// <item><c>CLOUDMODZ_RATE_IP_PER_MINUTE</c>, <c>CLOUDMODZ_RATE_IP_PER_HOUR</c>, <c>CLOUDMODZ_RATE_USER_PER_MINUTE</c>, <c>CLOUDMODZ_RATE_OWNER_PER_MINUTE</c></item>
/// </list>
/// Los tests sobrescriben valores mediante <see cref="Configure"/> antes de arrancar el host.
/// </summary>
public sealed record ServerOptions
{
    /// <summary>Secreto de checksum por defecto: solo para desarrollo local y tests.</summary>
    public const string DevelopmentChecksumSecret = "cloudmodz-desarrollo-checksum-no-usar-en-produccion";

    public const string OfficialRepository = "Cloudsmodprivate/optimizer";
    public const string ServerVersion = "1.3.1";

    public string EnvironmentName { get; init; } = "Production";
    public bool IsDevelopment { get; init; }
    public string DataDirectory { get; init; } = string.Empty;
    public string DatabasePath => Path.Combine(DataDirectory, "cloudmodz.db");
    public byte[] ChecksumSecret { get; init; } = [];
    public TimeSpan SessionLifetime { get; init; } = TimeSpan.FromDays(30);
    public TimeSpan SessionSlidingRenewal { get; init; } = TimeSpan.FromDays(1);
    public int MaxFailedAttempts { get; init; } = 5;
    public TimeSpan LockoutDuration { get; init; } = TimeSpan.FromMinutes(15);
    public int PasswordIterations { get; init; } = 210_000;
    public bool HttpsRedirection { get; init; }

    /// <summary>Redes CIDR de proxies de confianza para leer <c>X-Forwarded-For</c>. Vacío: cabecera ignorada.</summary>
    public IReadOnlyList<string> TrustedProxies { get; init; } = [];
    public string GitHubToken { get; init; } = string.Empty;
    public string GitHubApiBaseUrl { get; init; } = "https://api.github.com/";
    public string GitHubDefaultBranch { get; init; } = "main";
    public IReadOnlyList<string> GitHubRepositoryWhitelist { get; init; } = [];
    public RateLimitOptions RateLimit { get; init; } = new();
    public HttpClient? GitHubClient { get; init; }

    /// <summary>Reloj por defecto (tests con reloj controlado; en producción, el reloj del sistema).</summary>
    public TimeProvider? ClockOverride { get; init; }
    public string? OwnerUserName { get; init; }
    public string? OwnerPassword { get; init; }
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;

    /// <summary>
    /// Prueba de acceso al panel sin exigir la contraseña del owner. Solo se admite en Development para que
    /// los tests de integración no consuman el límite de intentos del login; con cualquier otro entorno es
    /// null y el endpoint siempre comprueba usuario y contraseña.
    /// </summary>
    public string? OwnerLoginProof { get; init; }

    /// <summary>Sobrescrituras aplicadas tras leer la configuración (tests, despliegues programáticos).</summary>
    public static Func<IConfiguration, ServerOptions, ServerOptions>? Configure { get; set; }

    /// <summary>
    /// Variables que el servidor acepta del proceso. Se consultan al final de la cadena de configuración:
    /// una prueba o un despliegue puede pasar su propia <see cref="IConfiguration"/> sin variables del entorno.
    /// </summary>
    private static readonly string[] AmbientEnvironmentKeys =
    [
        "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT", "CLOUDMODZ_ENVIRONMENT",
        "CLOUDMODZ_DATA_DIR", "CLOUDMODZ_CHECKSUM_SECRET", "CLOUDMODZ_OWNER_USER", "CLOUDMODZ_OWNER_PASSWORD",
        "CLOUDMODZ_SESSION_DAYS", "CLOUDMODZ_SESSION_RENEW_AFTER_DAYS", "CLOUDMODZ_MAX_FAILED_ATTEMPTS",
        "CLOUDMODZ_LOCKOUT_MINUTES", "CLOUDMODZ_PBKDF2_ITERATIONS", "CLOUDMODZ_HTTPS_REDIRECTION",
        "CLOUDMODZ_GITHUB_TOKEN", "CLOUDMODZ_GITHUB_API", "CLOUDMODZ_GITHUB_WHITELIST", "CLOUDMODZ_GITHUB_DEFAULT_BRANCH",
        "CLOUDMODZ_RATE_IP_PER_MINUTE", "CLOUDMODZ_RATE_IP_PER_HOUR", "CLOUDMODZ_RATE_USER_PER_MINUTE",
        "CLOUDMODZ_RATE_API_PER_MINUTE", "CLOUDMODZ_RATE_OWNER_PER_MINUTE"
    ];

    public static ServerOptions Load(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        // Variables de proceso de la propia máquina de desarrollo no deben reescribir un archivo de
        // configuración explícito: solo mandan cuando la clave no viene ya en la configuración recibida.
        var ambient = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in AmbientEnvironmentKeys)
        {
            if (configuration[key] is not null) continue;
            var raw = Environment.GetEnvironmentVariable(key);
            if (!string.IsNullOrWhiteSpace(raw)) ambient[key] = raw.Trim();
        }

        if (ambient.Count > 0)
            configuration = new ConfigurationBuilder()
                .AddConfiguration(configuration)
                .AddInMemoryCollection(ambient)
                .Build();

        var environmentName = ReadString(configuration, "ASPNETCORE_ENVIRONMENT")
            ?? ReadString(configuration, "DOTNET_ENVIRONMENT")
            ?? ReadString(configuration, "CLOUDMODZ_ENVIRONMENT")
            ?? "Production";
        var isDevelopment = environmentName.Equals("Development", StringComparison.OrdinalIgnoreCase);

        // El host puede escribir su entorno como variable propia: se leen todas las fuentes disponibles para
        // que una configuración de producción nunca arrastre el secreto de desarrollo.
        foreach (var key in new[] { "ASPNETCORE_ENVIRONMENT", "DOTNET_ENVIRONMENT", "CLOUDMODZ_ENVIRONMENT", "Hosting:Environment", "environment" })
        {
            if (ReadString(configuration, key) is { } value && value.Equals("Development", StringComparison.OrdinalIgnoreCase))
            {
                environmentName = value;
                isDevelopment = true;
            }
        }
        var contentRoot = configuration["contentRoot"] ?? AppContext.BaseDirectory;
        var dataDirectory = ReadString(configuration, "CLOUDMODZ_DATA_DIR") ?? configuration["CloudModz:DataDir"];
        dataDirectory = string.IsNullOrWhiteSpace(dataDirectory)
            ? Path.Combine(contentRoot, "data")
            : Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.Combine(contentRoot, dataDirectory.Trim())));

        var checksumSecret = ReadString(configuration, "CLOUDMODZ_CHECKSUM_SECRET") ?? configuration["CloudModz:ChecksumSecret"];
        if (string.IsNullOrWhiteSpace(checksumSecret))
        {
            if (!isDevelopment)
            {
                throw new InvalidOperationException(
                    "Falta CLOUDMODZ_CHECKSUM_SECRET. En producción es obligatorio: configura una cadena " +
                    "aleatoria de al menos 32 caracteres. No la cambies después: todas las keys dejarían de validar.");
            }

            checksumSecret = DevelopmentChecksumSecret;
        }

        if (checksumSecret.Length < 32)
            throw new InvalidOperationException("CLOUDMODZ_CHECKSUM_SECRET debe tener al menos 32 caracteres.");

        var options = new ServerOptions
        {
            EnvironmentName = environmentName,
            IsDevelopment = isDevelopment,
            DataDirectory = dataDirectory,
            ChecksumSecret = System.Text.Encoding.UTF8.GetBytes(checksumSecret),
            SessionLifetime = TimeSpan.FromDays(ReadInt(configuration, "CLOUDMODZ_SESSION_DAYS", "CloudModz:Session:Days", 30, 1, 365)),
            SessionSlidingRenewal = TimeSpan.FromDays(
                ReadInt(configuration, "CLOUDMODZ_SESSION_RENEW_AFTER_DAYS", "CloudModz:Session:RenewAfterDays", 1, 1, 30)),
            MaxFailedAttempts = ReadInt(configuration, "CLOUDMODZ_MAX_FAILED_ATTEMPTS", "CloudModz:Auth:MaxFailedAttempts", 5, 1, 50),
            LockoutDuration = TimeSpan.FromMinutes(
                ReadInt(configuration, "CLOUDMODZ_LOCKOUT_MINUTES", "CloudModz:Auth:LockoutMinutes", 15, 1, 1440)),
            PasswordIterations = ReadInt(configuration, "CLOUDMODZ_PBKDF2_ITERATIONS", "CloudModz:Auth:PasswordIterations", 210_000, 10_000, 1_000_000),
            // Detrás de un proxy TLS (Render, Fly, Cloudflare, nginx) la redirección la hace el proxy: una
            // redirección a HTTPS dentro del contenedor produce un bucle 307 sobre la URL pública.
            HttpsRedirection = ReadBool(configuration, "CLOUDMODZ_HTTPS_REDIRECTION", "CloudModz:HttpsRedirection",
                !isDevelopment && string.IsNullOrWhiteSpace(ReadString(configuration, "CLOUDMODZ_TRUSTED_PROXIES") ?? configuration["CloudModz:TrustedProxies"])),
            TrustedProxies = ParseProxies(ReadString(configuration, "CLOUDMODZ_TRUSTED_PROXIES") ?? configuration["CloudModz:TrustedProxies"]),
            GitHubToken = (ReadString(configuration, "CLOUDMODZ_GITHUB_TOKEN") ?? configuration["CloudModz:GitHub:Token"] ?? string.Empty).Trim(),
            GitHubApiBaseUrl = (ReadString(configuration, "CLOUDMODZ_GITHUB_API") ?? configuration["CloudModz:GitHub:ApiBaseUrl"] ?? "https://api.github.com/")
                .Trim().TrimEnd('/') + "/",
            GitHubDefaultBranch = ReadString(configuration, "CLOUDMODZ_GITHUB_DEFAULT_BRANCH")
                ?? configuration["CloudModz:GitHub:DefaultBranch"]
                ?? "main",
            GitHubRepositoryWhitelist = WithOfficialRepository(ParseWhitelist(
                ReadString(configuration, "CLOUDMODZ_GITHUB_WHITELIST") ?? configuration["CloudModz:GitHub:RepositoryWhitelist"])),
            OwnerUserName = ReadString(configuration, "CLOUDMODZ_OWNER_USER"),
            OwnerPassword = ReadString(configuration, "CLOUDMODZ_OWNER_PASSWORD"),
            RateLimit = RateLimitOptions.FromConfiguration(configuration)
        };

        // La sobrescritura de tests manda también sobre el entorno: el host de prueba puede aplicar
        // UseEnvironment después de leer la configuración.
        var configured = Configure?.Invoke(configuration, options) ?? options;

        return configured.ClockOverride is null ? configured : configured with { TimeProvider = configured.ClockOverride };
    }

    private static string? ReadString(IConfiguration configuration, string key)
    {
        var value = configuration[key];
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static int ReadInt(IConfiguration configuration, string envKey, string sectionKey, int fallback, int min, int max)
    {
        var raw = ReadString(configuration, envKey) ?? configuration[sectionKey];
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        if (!int.TryParse(raw, System.Globalization.CultureInfo.InvariantCulture, out var value))
            throw new InvalidOperationException($"Valor numérico no válido en {envKey}/{sectionKey}: '{raw}'.");
        if (value < min || value > max)
            throw new InvalidOperationException($"El valor de {envKey}/{sectionKey} debe estar entre {min} y {max}.");
        return value;
    }

    private static bool ReadBool(IConfiguration configuration, string envKey, string sectionKey, bool fallback)
    {
        var raw = ReadString(configuration, envKey) ?? configuration[sectionKey];
        if (string.IsNullOrWhiteSpace(raw)) return fallback;
        return raw.Trim().ToLowerInvariant() switch
        {
            "1" or "true" or "yes" or "si" => true,
            "0" or "false" or "no" => false,
            _ => throw new InvalidOperationException($"Valor booleano no válido en {envKey}/{sectionKey}: '{raw}'.")
        };
    }

    /// <summary>Lista de redes de proxy de confianza separadas por coma, con prefijo opcional (CIDR).</summary>
    public static IReadOnlyList<string> ParseProxies(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        return raw
            .Split([',', ';', '|', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            // Valida el formato aquí para que un despliegue mal configurado falle al arrancar y no en la primera petición.
            .Select(item => new TrustedProxies([item]).Ranges[0])
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    /// <summary>Acepta nombres separados por coma, punto y coma, espacio o barra, con o sin URL completa.</summary>
    public static IReadOnlyList<string> ParseWhitelist(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return [];
        return raw
            .Split([',', ';', '|', ' ', '\n', '\r', '\t'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(item => item
                .Replace("https://github.com/", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("http://github.com/", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("www.github.com/", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace("git@github.com:", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Replace(".git", string.Empty, StringComparison.OrdinalIgnoreCase)
                .Trim('/'))
            .Where(item => item.Split('/').Length == 2)
            .Select(item => item.ToLowerInvariant())
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>
    /// Whitelist efectiva: el repositorio oficial se añade siempre (unión, nunca reemplazo) para que ni la
    /// configuración ni una base de datos vacía puedan dejarlo fuera.
    /// </summary>
    public static IReadOnlyList<string> WithOfficialRepository(IReadOnlyList<string> configured)
    {
        var result = new List<string> { OfficialRepository.ToLowerInvariant() };
        result.AddRange(configured.Where(item => !item.Equals(OfficialRepository, StringComparison.OrdinalIgnoreCase)));
        return result;
    }
}

/// <summary>Límites del rate limiter. Todos se pueden ajustar por variables de entorno.</summary>
public sealed record RateLimitOptions
{
    public int AuthPerIpPerMinute { get; init; } = 5;
    public int AuthPerIpPerHour { get; init; } = 50;
    public int AuthPerUserLimit { get; init; } = 5;
    public int ApiPerIpPerMinute { get; init; } = 240;
    public int OwnerLimit { get; init; } = 120;

    public static RateLimitOptions FromConfiguration(IConfiguration configuration)
    {
        static int Read(IConfiguration configuration, string env, string section, int fallback, int min, int max)
        {
            var raw = configuration[env] ?? configuration[section];
            if (string.IsNullOrWhiteSpace(raw)) return fallback;
            if (!int.TryParse(raw, out var value) || value < min || value > max)
                throw new InvalidOperationException($"Valor no válido para {env}/{section}: '{raw}' ({min}..{max}).");
            return value;
        }

        return new RateLimitOptions
        {
            AuthPerIpPerMinute = Read(configuration, "CLOUDMODZ_RATE_IP_PER_MINUTE", "CloudModz:RateLimit:AuthPerIpPerMinute", 5, 1, 10_000),
            AuthPerIpPerHour = Read(configuration, "CLOUDMODZ_RATE_IP_PER_HOUR", "CloudModz:RateLimit:AuthPerIpPerHour", 50, 1, 100_000),
            AuthPerUserLimit = Read(configuration, "CLOUDMODZ_RATE_USER_PER_MINUTE", "CloudModz:RateLimit:AuthPerUserPerMinute", 5, 1, 10_000),
            ApiPerIpPerMinute = Read(configuration, "CLOUDMODZ_RATE_API_PER_MINUTE", "CloudModz:RateLimit:ApiPerIpPerMinute", 240, 1, 100_000),
            OwnerLimit = Read(configuration, "CLOUDMODZ_RATE_OWNER_PER_MINUTE", "CloudModz:RateLimit:OwnerPerMinute", 120, 1, 100_000)
        };
    }
}
