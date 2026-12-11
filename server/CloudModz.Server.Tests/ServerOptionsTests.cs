using System.Text;
using CloudModz.Server.Hosting;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>Lectura de configuración y valores por defecto de <see cref="ServerOptions"/>.</summary>
public sealed class ServerOptionsTests
{
    // El hook de la fábrica de pruebas es global al proceso: se anula mientras dura la lectura para
    // comprobar la configuración real (entorno, secreto, límites) sin sobrescrituras de otros tests.
    private static ServerOptions LoadWithoutTestHook(IConfiguration configuration)
    {
        var saved = ServerOptions.Configure;
        ServerOptions.Configure = null;
        try
        {
            return ServerOptions.Load(configuration);
        }
        finally
        {
            ServerOptions.Configure = saved;
        }
    }

    private static IConfiguration Config(params (string Key, string? Value)[] values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values.Where(item => item.Value is not null).ToDictionary(item => item.Key, item => item.Value))
            .Build();

    [Fact]
    public void En_desarrollo_sin_secreto_usa_el_secreto_local_y_no_redirige_a_https()
    {
        var options = LoadWithoutTestHook(Config(
            ("ASPNETCORE_ENVIRONMENT", "Development"),
            ("CloudModz:DataDir", "data-test"),
            ("contentRoot", Path.Combine(Path.GetTempPath(), "cloudmodz-root"))));

        Assert.True(options.IsDevelopment);
        Assert.Equal("Development", options.EnvironmentName);
        Assert.Equal(ServerOptions.DevelopmentChecksumSecret, Encoding.UTF8.GetString(options.ChecksumSecret));
        Assert.False(options.HttpsRedirection);
        Assert.EndsWith(Path.Combine("cloudmodz-root", "data-test"), options.DataDirectory);
        Assert.Equal(Path.Combine(options.DataDirectory, "cloudmodz.db"), options.DatabasePath);
        Assert.Equal(TimeSpan.FromDays(30), options.SessionLifetime);
        Assert.Equal(5, options.MaxFailedAttempts);
        Assert.Equal(TimeSpan.FromMinutes(15), options.LockoutDuration);
        Assert.Equal("https://api.github.com/", options.GitHubApiBaseUrl);
    }

    [Fact]
    public void En_produccion_sin_secreto_falla_al_arrancar()
    {
        var error = Assert.Throws<InvalidOperationException>(() =>
            LoadWithoutTestHook(Config(("ASPNETCORE_ENVIRONMENT", "Production"))));
        Assert.Contains("CLOUDMODZ_CHECKSUM_SECRET", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void En_produccion_con_secreto_corto_falla_al_arrancar()
    {
        var error = Assert.Throws<InvalidOperationException>(() => LoadWithoutTestHook(Config(
            ("ASPNETCORE_ENVIRONMENT", "Production"),
            ("CLOUDMODZ_CHECKSUM_SECRET", "corto"))));
        Assert.Contains("32", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Las_variables_de_entorno_mandan_sobre_los_valores_por_defecto()
    {
        var options = LoadWithoutTestHook(Config(
            ("ASPNETCORE_ENVIRONMENT", "Production"),
            ("CLOUDMODZ_CHECKSUM_SECRET", new string('x', 40)),
            ("CLOUDMODZ_DATA_DIR", Path.Combine(Path.GetTempPath(), "cloudmodz-prod")),
            ("CLOUDMODZ_SESSION_DAYS", "7"),
            ("CLOUDMODZ_MAX_FAILED_ATTEMPTS", "3"),
            ("CLOUDMODZ_LOCKOUT_MINUTES", "30"),
            ("CLOUDMODZ_HTTPS_REDIRECTION", "true"),
            ("CLOUDMODZ_GITHUB_API", "https://github.example/api/"),
            ("CLOUDMODZ_RATE_IP_PER_MINUTE", "9"),
            ("CLOUDMODZ_PBKDF2_ITERATIONS", "50000")));

        Assert.False(options.IsDevelopment);
        Assert.True(options.HttpsRedirection);
        Assert.Equal(TimeSpan.FromDays(7), options.SessionLifetime);
        Assert.Equal(3, options.MaxFailedAttempts);
        Assert.Equal(TimeSpan.FromMinutes(30), options.LockoutDuration);
        Assert.Equal("https://github.example/api/", options.GitHubApiBaseUrl);
        Assert.Equal(9, options.RateLimit.AuthPerIpPerMinute);
        Assert.Equal(50_000, options.PasswordIterations);
        Assert.EndsWith("cloudmodz-prod", options.DataDirectory);
    }

    [Theory]
    [InlineData("8080")]
    [InlineData("-5")]
    [InlineData("no-numero")]
    public void Un_valor_numerico_invalido_impiden_arrancar(string value)
    {
        Assert.Throws<InvalidOperationException>(() => LoadWithoutTestHook(Config(
            ("ASPNETCORE_ENVIRONMENT", "Development"),
            ("CLOUDMODZ_SESSION_DAYS", value))));
    }

    [Fact]
    public void La_whitelist_acepta_urls_nombres_y_repositorios_en_git()
    {
        var parsed = ServerOptions.ParseWhitelist(
            "https://github.com/Cloudsmodprivate/optimizer, Otro/Repo; git@github.com:Tercero/Tool.git  tercero/tool");

        Assert.Equal(new[] { "cloudsmodprivate/optimizer", "otro/repo", "tercero/tool" }, parsed);
        Assert.Empty(ServerOptions.ParseWhitelist("   "));
        Assert.Empty(ServerOptions.ParseWhitelist("repo-sin-propietario"));
    }

    [Fact]
    public void Las_politicas_de_rate_limit_se_leen_de_configuracion()
    {
        var limits = RateLimitOptions.FromConfiguration(Config(
            ("CLOUDMODZ_RATE_IP_PER_HOUR", "80"),
            ("CLOUDMODZ_RATE_USER_PER_MINUTE", "7"),
            ("CLOUDMODZ_RATE_API_PER_MINUTE", "300"),
            ("CLOUDMODZ_RATE_OWNER_PER_MINUTE", "200")));

        Assert.Equal(80, limits.AuthPerIpPerHour);
        Assert.Equal(7, limits.AuthPerUserLimit);
        Assert.Equal(300, limits.ApiPerIpPerMinute);
        Assert.Equal(200, limits.OwnerLimit);
        Assert.Equal(5, limits.AuthPerIpPerMinute);
    }
}
