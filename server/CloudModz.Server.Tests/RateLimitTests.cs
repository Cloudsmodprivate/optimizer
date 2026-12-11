using System.Text.Json.Nodes;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Límites de intentos: ventana por IP y por cuenta en <c>/auth/*</c> (429 + <c>Retry-After</c>) y bloqueo
/// progresivo de la cuenta (5 fallos → 15 minutos). Todos los relojes son <see cref="Microsoft.Extensions.Time.Testing.FakeTimeProvider"/>.
/// </summary>
public sealed class RateLimitTests
{
    [Fact]
    public async Task El_registro_se_limita_por_ip_por_minuto()
    {
        using var factory = new ServerFactory();
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 5, AuthPerIpPerHour = 50, AuthPerUserLimit = 100 };
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        factory.ClientIp = "198.51.100.7";

        // 5 peticiones por minuto y por IP: las 5 primeras llegan al endpoint, la sexta es 429.
        for (var index = 0; index < 5; index++)
        {
            var result = await factory.PostAsync("/api/v1/auth/register", new
            {
                userName = TestData.UniqueUser("ip"),
                password = "Password2026!",
                key = "CKU-invalida",
                deviceId = TestData.NewDevice()
            });

            Assert.NotEqual(429, ServerFactory.Status(result));
            Assert.Equal("KEY_INVALID", ServerFactory.Code(result));
        }

        var limited = await factory.PostAsync("/api/v1/auth/register", new
        {
            userName = TestData.UniqueUser("ip"),
            password = "Password2026!",
            key = key,
            deviceId = TestData.NewDevice()
        });

        Assert.Equal(429, ServerFactory.Status(limited));
        Assert.Equal("RATE_LIMITED", ServerFactory.Code(limited));
        var retryAfter = limited["_retryAfterSeconds"]!.GetValue<int>();
        Assert.InRange(retryAfter, 1, 60);
        Assert.Equal(retryAfter, limited["retryAfterSeconds"]!.GetValue<int>());

        // La ventana se reinicia al pasar el minuto.
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        var afterWindow = await factory.PostAsync("/api/v1/auth/register", new
        {
            userName = TestData.UniqueUser("ip"),
            password = "Password2026!",
            // Key existente y equipo nuevo: tras reiniciar la ventana la petición llega al endpoint.
            key,
            deviceId = TestData.NewDevice()
        });
        Assert.Equal(201, ServerFactory.Status(afterWindow));
    }

    [Fact]
    public async Task Cada_ip_tiene_su_propia_ventana()
    {
        using var factory = new ServerFactory();
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 5, AuthPerIpPerHour = 50, AuthPerUserLimit = 100 };
        for (var index = 0; index < 5; index++)
            await SendLoginAsync(factory, "203.0.113.10", "cuenta-compartida", "Mala2026!");

        Assert.Equal(429, ServerFactory.Status(await SendLoginAsync(factory, "203.0.113.10", "cuenta-compartida", "Mala2026!")));
        Assert.NotEqual(429, ServerFactory.Status(await SendLoginAsync(factory, "203.0.113.11", "cuenta-compartida", "Mala2026!")));
    }

    [Fact]
    public async Task El_limite_por_ip_por_hora_actua_tras_el_minuto()
    {
        using var factory = new ServerFactory();
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 50, AuthPerIpPerHour = 12, AuthPerUserLimit = 100 };
        factory.ClientIp = "192.0.2.50";

        // La ventana de un minuto se mantiene holgada (50) para que aquí solo intervenga la ventana horaria.
        for (var index = 0; index < 12; index++)
        {
            var result = await factory.PostAsync("/api/v1/auth/register", new { userName = "nadie", password = "Cualquiera2026!", key = "X", deviceId = "d" });
            Assert.NotEqual(429, ServerFactory.Status(result));
        }

        factory.ClientIp = "192.0.2.50";
        var hourly = await factory.PostAsync("/api/v1/auth/register", new { userName = "nadie", password = "Cualquiera2026!", key = "X", deviceId = "d" });
        Assert.Equal(429, ServerFactory.Status(hourly));
        Assert.Equal("RATE_LIMITED", ServerFactory.Code(hourly));
        Assert.InRange(hourly["_retryAfterSeconds"]!.GetValue<int>(), 1, 3600);
    }

    [Fact]
    public async Task Cinco_fallos_bloquean_la_cuenta_15_minutos()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 1000, AuthPerIpPerHour = 1000, AuthPerUserLimit = 100 };
        var userName = TestData.UniqueUser("bloqueo");
        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(userName, key)));

        // Cuatro fallos aun devuelven 401; el quinto (limite 5) bloquea la cuenta y responde 429.
        for (var index = 0; index < 4; index++)
        {
            var attempt = await SendLoginAsync(factory, $"172.16.0.{index + 1}", userName, "Incorrecta2026!");
            Assert.Equal(401, ServerFactory.Status(attempt));
            Assert.Equal("INVALID_CREDENTIALS", ServerFactory.Code(attempt));
        }

        var fifth = await SendLoginAsync(factory, "172.16.0.5", userName, "Incorrecta2026!");
        Assert.Equal(429, ServerFactory.Status(fifth));
        Assert.Equal("ACCOUNT_LOCKED", ServerFactory.Code(fifth));

        // El bloqueo es por cuenta: la contraseña correcta también se rechaza con 429 y Retry-After.
        var locked = await SendLoginAsync(factory, "172.16.1.1", userName, "Password2026!");
        Assert.Equal(429, ServerFactory.Status(locked));
        Assert.Equal("ACCOUNT_LOCKED", ServerFactory.Code(locked));
        Assert.InRange(locked["_retryAfterSeconds"]!.GetValue<int>(), 1, 900);

        factory.Clock.Advance(TimeSpan.FromMinutes(14));
        Assert.Equal(429, ServerFactory.Status(await SendLoginAsync(factory, "172.16.1.2", userName, "Password2026!")));

        factory.Clock.Advance(TimeSpan.FromMinutes(2));
        Assert.Equal(200, ServerFactory.Status(await SendLoginAsync(factory, "172.16.1.3", userName, "Password2026!")));
    }

    [Fact]
    public async Task Un_login_correcto_reinicia_el_contador_de_fallos()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 1000, AuthPerIpPerHour = 1000, AuthPerUserLimit = 100 };
        var userName = TestData.UniqueUser("reinicia");
        var device = TestData.NewDevice();
        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(userName, key, device)));

        for (var index = 0; index < 4; index++)
            Assert.Equal(401, ServerFactory.Status(await SendLoginAsync(factory, $"172.17.0.{index + 1}", userName, "Incorrecta2026!")));

        Assert.Equal(200, ServerFactory.Status(await SendLoginAsync(factory, "172.17.1.1", userName, "Password2026!", device)));

        for (var index = 0; index < 4; index++)
            Assert.Equal(401, ServerFactory.Status(await SendLoginAsync(factory, $"172.17.1.{index + 10}", userName, "Incorrecta2026!")));

        // 4 + 4 fallos con un acierto en medio: el contador se reinicia y la cuenta no se bloquea.
        Assert.Equal(200, ServerFactory.Status(await SendLoginAsync(factory, "172.17.2.1", userName, "Password2026!", device)));
    }

    [Fact]
    public async Task El_owner_puede_desbloquear_una_cuenta_por_intentos()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 1000, AuthPerIpPerHour = 1000, AuthPerUserLimit = 100 };
        var userName = TestData.UniqueUser("desbloquea");
        var registered = await factory.RegisterAsync(userName, key);
        Assert.Equal(201, ServerFactory.Status(registered));

        for (var index = 0; index < 5; index++)
            await SendLoginAsync(factory, $"172.18.0.{index + 1}", userName, "Incorrecta2026!");
        Assert.Equal(429, ServerFactory.Status(await SendLoginAsync(factory, "172.18.1.1", userName, "Password2026!")));

        var userId = registered["user"]!["id"]!.GetValue<string>();
        var cleared = await factory.PostAsync($"/api/v1/users/{userId}/clear-lockout", new { userId }, owner);
        Assert.Equal(200, ServerFactory.Status(cleared));

        Assert.Equal(200, ServerFactory.Status(await SendLoginAsync(factory, "172.18.1.2", userName, "Password2026!")));
    }

    [Fact]
    public async Task La_ventana_por_cuenta_limita_intentos_desde_muchas_ips()
    {
        using var factory = new ServerFactory();
        factory.RateLimits = new CloudModz.Server.Hosting.RateLimitOptions { AuthPerIpPerMinute = 1000, AuthPerIpPerHour = 1000, AuthPerUserLimit = 3 };
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("ventana");
        factory.ClientIp = "10.30.0.1";
        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(userName, key)));

        // Cada intento desde una IP distinta: la ventana por IP no interviene, la de cuenta sí.
        // El registro también cuenta para la cuenta (permite 3 peticiones por minuto).
        for (var index = 0; index < 2; index++)
        {
            var attempt = await SendLoginAsync(factory, $"10.31.0.{index + 1}", userName, "Incorrecta2026!");
            Assert.Equal(401, ServerFactory.Status(attempt));
        }

        var blocked = await SendLoginAsync(factory, "10.32.0.1", userName, "Password2026!");
        Assert.Equal(429, ServerFactory.Status(blocked));
        Assert.Equal("RATE_LIMITED", ServerFactory.Code(blocked));
        Assert.True(blocked["_headers"]!.AsObject().ContainsKey("Retry-After"));

        // Reiniciada la ventana, la cuenta no está bloqueada y la contraseña correcta entra.
        factory.Clock.Advance(TimeSpan.FromSeconds(61));
        Assert.Equal(200, ServerFactory.Status(await SendLoginAsync(factory, "10.32.0.2", userName, "Password2026!")));
    }

    [Fact]
    public async Task Una_cuenta_bloqueada_por_el_owner_no_puede_entrar()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("bloqueada");
        var registered = await factory.RegisterAsync(userName, key);
        Assert.Equal(201, ServerFactory.Status(registered));
        var userId = registered["user"]!["id"]!.GetValue<string>();

        var block = await factory.PostAsync($"/api/v1/users/{userId}/block", new { blocked = true }, owner);
        Assert.Equal(200, ServerFactory.Status(block));
        Assert.True(block["user"]!["isBlocked"]!.GetValue<bool>());

        var login = await factory.LoginAsync(userName);
        Assert.Equal(403, ServerFactory.Status(login));
        Assert.Equal("USER_BLOCKED", ServerFactory.Code(login));

        // El token emitido antes del bloqueo deja de valer (sesiones revocadas).
        var validation = await factory.ValidateAsync(registered["token"]!.GetValue<string>(),
            registered["license"]!["deviceId"]!.GetValue<string>());
        Assert.Equal(401, ServerFactory.Status(validation));

        var ownerSelf = await factory.GetAsync("/api/v1/users?search=" + ServerFactory.OwnerUser, owner);
        Assert.Equal(200, ServerFactory.Status(ownerSelf));
        var ownerId = ownerSelf["items"]!.AsArray().First(item => item!["isOwner"]!.GetValue<bool>())!["id"]!.GetValue<string>();
        var forbidden = await factory.PostAsync($"/api/v1/users/{ownerId}/block", new { blocked = true }, owner);
        Assert.Equal(403, ServerFactory.Status(forbidden));
        Assert.Equal("FORBIDDEN", ServerFactory.Code(forbidden));

        var unblock = await factory.PostAsync($"/api/v1/users/{userId}/unblock", new { blocked = false }, owner);
        Assert.Equal(200, ServerFactory.Status(unblock));
        Assert.Equal(200, ServerFactory.Status(await factory.LoginAsync(userName)));
    }

    [Fact]
    public async Task El_mensaje_de_credenciales_no_revela_si_el_usuario_existe()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("existe");
        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(userName, key)));

        var wrongPassword = await SendLoginAsync(factory, "10.9.0.1", userName, "Incorrecta2026!");
        var unknownUser = await SendLoginAsync(factory, "10.9.0.2", "usuario-que-no-existe", "Incorrecta2026!");

        Assert.Equal(401, ServerFactory.Status(wrongPassword));
        Assert.Equal(401, ServerFactory.Status(unknownUser));
        Assert.Equal(
            wrongPassword["detail"]!.GetValue<string>(),
            unknownUser["detail"]!.GetValue<string>());
        Assert.Equal("INVALID_CREDENTIALS", ServerFactory.Code(unknownUser));
    }

    private static Task<JsonNode> SendLoginAsync(ServerFactory factory, string ip, string userName, string password, string? deviceId = null)
    {
        factory.ClientIp = ip;
        return factory.LoginAsync(userName, password, deviceId);
    }

    private static async Task<string> CreateUsableKeyAsync(ServerFactory factory, string ownerToken)
    {
        var candidate = (await factory.CreateKeysAsync(ownerToken, 1))[0]!["key"]!.GetValue<string>();
        return candidate;
    }
}
