using CloudModz.Server.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Time.Testing;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Ventanas del limitador de <c>/api/v1/auth/*</c>: por IP (minuto y hora) y por cuenta, con reloj
/// controlado. Se ejercita el limitador con un <see cref="DefaultHttpContext"/> real para no depender de los
/// endpoints, y las pruebas de integración de <see cref="RateLimitTests"/> comprueban el 429 HTTP completo.
/// </summary>
public sealed class AuthRateLimiterTests
{
    private static readonly DateTimeOffset Start = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task Permite_cinco_y_rechaza_la_sexta_por_ip_y_minuto()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions());
        var results = new List<TimeSpan?>();

        for (var index = 0; index < 6; index++)
            results.Add(await limiter.AcquireAsync(Context("198.51.100.7")));

        Assert.All(results.Take(5), retry => Assert.Null(retry));
        Assert.Equal(TimeSpan.FromMinutes(1), results[5]);
    }

    [Fact]
    public async Task Cada_ip_tiene_su_propia_ventana()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions());

        for (var index = 0; index < 5; index++) await limiter.AcquireAsync(Context("203.0.113.10"));

        Assert.NotNull(await limiter.AcquireAsync(Context("203.0.113.10")));
        Assert.Null(await limiter.AcquireAsync(Context("203.0.113.11")));
    }

    [Fact]
    public async Task La_ventana_del_minuto_se_reinicia_y_devuelve_el_tiempo_restante()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions());

        for (var index = 0; index < 5; index++) await limiter.AcquireAsync(Context("192.0.2.1"));
        clock.Advance(TimeSpan.FromSeconds(20));
        Assert.Equal(TimeSpan.FromSeconds(40), await limiter.AcquireAsync(Context("192.0.2.1")));

        clock.Advance(TimeSpan.FromSeconds(41));
        Assert.Null(await limiter.AcquireAsync(Context("192.0.2.1")));
    }

    [Fact]
    public async Task La_ventana_de_la_cuenta_limita_aunque_rote_la_ip()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions());

        for (var index = 0; index < 5; index++)
            Assert.Null(await limiter.AcquireAsync(LoginContext($"10.0.0.{index + 1}", "Victima")));

        var blocked = await limiter.AcquireAsync(LoginContext("10.0.1.99", " victima "));
        Assert.NotNull(blocked);

        // La misma ventana se aplica con distintas mayúsculas: el nombre se normaliza.
        Assert.NotNull(await limiter.AcquireAsync(LoginContext("10.0.1.98", "VICTIMA")));

        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Null(await limiter.AcquireAsync(LoginContext("10.0.1.100", "Victima")));
    }

    [Fact]
    public async Task El_limite_por_cuenta_no_afecta_a_otras_cuentas_ni_a_rutas_sin_credenciales()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions());

        for (var index = 0; index < 6; index++) await limiter.AcquireAsync(LoginContext("172.16.0.5", "cuenta-a"));

        Assert.NotNull(await limiter.AcquireAsync(LoginContext("172.16.0.5", "cuenta-a")));
        Assert.Null(await limiter.AcquireAsync(LoginContext("172.16.1.6", "cuenta-c")));
        for (var index = 0; index < 5; index++)
            Assert.Null(await limiter.AcquireAsync(Context("172.16.2.5", "/api/v1/auth/validate")));
    }

    [Fact]
    public async Task La_ventana_horaria_corta_aunque_pase_el_minuto()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions { AuthPerIpPerMinute = 50, AuthPerIpPerHour = 6 });

        for (var index = 0; index < 6; index++)
        {
            Assert.Null(await limiter.AcquireAsync(Context("192.0.2.50")));
            clock.Advance(TimeSpan.FromMinutes(2));
        }

        var retry = await limiter.AcquireAsync(Context("192.0.2.50"));
        Assert.NotNull(retry);
        Assert.InRange(retry!.Value, TimeSpan.FromSeconds(1), TimeSpan.FromHours(1));

        clock.Advance(TimeSpan.FromHours(1));
        Assert.Null(await limiter.AcquireAsync(Context("192.0.2.50")));
    }

    [Fact]
    public async Task Una_peticion_rechazada_no_gasta_cupo_de_las_demas_ventanas()
    {
        var clock = new FakeTimeProvider(Start);
        var limiter = new AuthRateLimiter(clock, new RateLimitOptions { AuthPerIpPerMinute = 2, AuthPerIpPerHour = 3 });

        Assert.Null(await limiter.AcquireAsync(Context("192.0.2.9")));
        Assert.Null(await limiter.AcquireAsync(Context("192.0.2.9")));
        Assert.NotNull(await limiter.AcquireAsync(Context("192.0.2.9")));

        // Al pasar el minuto, el cupo horario que queda es el real (1), no el que habrían dejado los rechazos.
        clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Null(await limiter.AcquireAsync(Context("192.0.2.9")));
        Assert.NotNull(await limiter.AcquireAsync(Context("192.0.2.9")));
        Assert.NotNull(await limiter.AcquireAsync(Context("192.0.2.9")));
    }

    [Fact]
    public void Solo_se_protegen_las_rutas_de_autenticacion()
    {
        Assert.True(AuthRateLimiter.IsRateLimitedPath(new PathString("/api/v1/auth/login")));
        Assert.True(AuthRateLimiter.IsRateLimitedPath(new PathString("/api/v1/auth/validate")));
        Assert.True(AuthRateLimiter.IsRateLimitedPath(new PathString("/API/V1/AUTH/register")));
        Assert.False(AuthRateLimiter.IsRateLimitedPath(new PathString("/api/v1/licenses")));
        Assert.False(AuthRateLimiter.IsRateLimitedPath(new PathString("/api/v1/authx/login")));
        Assert.False(AuthRateLimiter.IsRateLimitedPath(new PathString("/admin/")));
    }

    [Theory]
    [InlineData("{\"userName\":\"Ana\"}", "ANA")]
    [InlineData("{\"username\":\"  ana  \"}", "ANA")]
    [InlineData("{\"UserName\":\"\"}", null)]
    [InlineData("{\"password\":\"x\"}", null)]
    [InlineData("no es json", null)]
    [InlineData("[]", null)]
    [InlineData("", null)]
    public void Lee_el_usuario_del_cuerpo_de_credenciales(string json, string? expected)
    {
        Assert.Equal(expected, AuthRateLimiter.ExtractUserName(json));
    }

    private static DefaultHttpContext Context(string ip, string path = "/api/v1/auth/register")
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
        context.Request.Method = HttpMethods.Post;
        context.Request.Path = path;
        return context;
    }

    private static DefaultHttpContext LoginContext(string ip, string userName)
    {
        var context = Context(ip, "/api/v1/auth/login");
        var body = System.Text.Encoding.UTF8.GetBytes($"{{\"userName\":\"{userName}\",\"password\":\"Secreta2026!\"}}");
        context.Request.Body = new MemoryStream(body);
        context.Request.ContentLength = body.Length;
        return context;
    }
}
