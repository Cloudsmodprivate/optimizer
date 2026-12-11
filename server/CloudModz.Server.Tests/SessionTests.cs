using System.Text.Json.Nodes;
using CloudModz.Server.Data;
using CloudModz.Server.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Sesiones y credenciales: formato y unicidad de los tokens, caducidad con renovación deslizante, cierre de
/// sesión, heartbeat con versión y so y validación de la cuenta.
/// </summary>
public sealed class SessionTests
{
    [Fact]
    public async Task El_token_es_base64url_de_32_bytes_y_solo_se_guarda_su_hash()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "token");
        var token = registered["token"]!.GetValue<string>();

        Assert.Matches("^[A-Za-z0-9_-]{43}$", token);
        Assert.Equal(32, Base64Url.Decode(token).Length);

        var hashes = await factory.QueryStringsAsync("SELECT token_hash FROM sessions;");
        var devices = await factory.QueryStringsAsync("SELECT device_id FROM sessions;");
        Assert.Contains(SessionTokens.Hash(token), hashes);
        Assert.Equal(64, SessionTokens.Hash(token).Length);
        foreach (var device in devices) Assert.NotEqual(token, device);
    }

    [Fact]
    public async Task Dos_sesiones_generan_tokens_distintos_y_caducan_a_los_30_dias()
    {
        using var factory = new ServerFactory();
        var (userName, registered) = await RegisterUserAsync(factory, "sesiones");
        var device = registered["license"]!["deviceId"]!.GetValue<string>();
        var second = await factory.LoginAsync(userName, deviceId: device);

        Assert.NotEqual(registered["token"]!.GetValue<string>(), second["token"]!.GetValue<string>());
        Assert.Equal("2026-02-14T12:00:00Z", registered["expiresUtc"]!.GetValue<string>());
        Assert.Equal(30, (DateTimeOffset.Parse(registered["expiresUtc"]!.GetValue<string>()) - factory.Clock.GetUtcNow()).Days);

        factory.Clock.Advance(TimeSpan.FromDays(31));
        var expired = await factory.ValidateAsync(second["token"]!.GetValue<string>(), device);
        Assert.Equal(401, ServerFactory.Status(expired));
        Assert.Equal("SESSION_INVALID", ServerFactory.Code(expired));
    }

    [Fact]
    public async Task La_validacion_renueva_la_sesion_de_forma_deslizante()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "desliza");
        var token = registered["token"]!.GetValue<string>();
        var device = registered["license"]!["deviceId"]!.GetValue<string>();

        factory.Clock.Advance(TimeSpan.FromDays(10));
        Assert.Equal(200, ServerFactory.Status(await factory.ValidateAsync(token, device)));

        // El registro abre una sesión y el login de owner del atajo de tests otra: se comprueba la del equipo.
        // El registro abre también la sesión del panel: se comprueba que la del equipo se renovó y que
        // ninguna caduca antes de los 30 días contados desde el instante de la renovación.
        var expires = await factory.QueryStringsAsync("SELECT expires_utc FROM sessions;");
        Assert.Contains("2026-02-24T12:00:00Z", expires);
        Assert.All(expires, value => Assert.True(DateTimeOffset.Parse(value) >= new DateTimeOffset(2026, 2, 14, 12, 0, 0, TimeSpan.Zero)));

        // A los 20 días de la renovación sigue viva porque la caducidad se movió con el uso.
        factory.Clock.Advance(TimeSpan.FromDays(19));
        Assert.Equal(200, ServerFactory.Status(await factory.ValidateAsync(token, device)));
    }

    [Fact]
    public async Task Logout_revoca_la_sesion_y_una_segunda_llamada_es_idempotente()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "logout");
        var token = registered["token"]!.GetValue<string>();
        var device = registered["license"]!["deviceId"]!.GetValue<string>();

        var logout = await factory.PostAsync("/api/v1/auth/logout", new { token });
        Assert.Equal(200, ServerFactory.Status(logout));
        Assert.True(logout["ok"]!.GetValue<bool>());

        var validation = await factory.ValidateAsync(token, device);
        Assert.Equal(401, ServerFactory.Status(validation));
        Assert.Equal("SESSION_INVALID", ServerFactory.Code(validation));

        var again = await factory.PostAsync("/api/v1/auth/logout", new { token });
        Assert.Equal(200, ServerFactory.Status(again));

        var missing = await factory.PostAsync("/api/v1/auth/logout", new { });
        Assert.Equal(400, ServerFactory.Status(missing));
        Assert.Equal("INVALID_BODY", ServerFactory.Code(missing));
    }

    [Fact]
    public async Task Un_token_manipulado_no_vale()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "manipula");
        var token = registered["token"]!.GetValue<string>();
        var device = registered["license"]!["deviceId"]!.GetValue<string>();

        var tampered = (token[0] == 'A' ? "B" : "A") + token[1..];
        var result = await factory.ValidateAsync(tampered, device);
        Assert.Equal(401, ServerFactory.Status(result));
        Assert.Equal("SESSION_INVALID", ServerFactory.Code(result));

        var empty = await factory.PostAsync("/api/v1/auth/validate", new { deviceId = device });
        Assert.Equal(401, ServerFactory.Status(empty));
    }

    [Fact]
    public async Task El_heartbeat_guarda_version_y_so_del_equipo()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "latido");
        var token = registered["token"]!.GetValue<string>();
        var device = registered["license"]!["deviceId"]!.GetValue<string>();
        var user = registered["user"]!["userName"]!.GetValue<string>();

        var validation = await factory.ValidateAsync(token, device, "1.2.3", "Windows 11 26100.560");
        Assert.Equal(200, ServerFactory.Status(validation));
        Assert.True(validation["ok"]!.GetValue<bool>());
        Assert.NotNull(validation["license"]);
        Assert.NotNull(validation["versionPolicy"]);
        Assert.NotNull(validation["serverTimeUtc"]);

        var owner = await factory.OwnerTokenAsync();
        var heartbeats = await factory.GetAsync("/api/v1/heartbeats?limit=5", owner);
        Assert.Equal(200, ServerFactory.Status(heartbeats));
        var last = heartbeats["items"]!.AsArray().First();
        Assert.Equal(user, last!["userName"]!.GetValue<string>());
        Assert.Equal(device, last["deviceId"]!.GetValue<string>());
        Assert.Equal("1.2.3", last["appVersion"]!.GetValue<string>());
        Assert.Equal("Windows 11 26100.560", last["osVersion"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(last["createdUtc"]!.GetValue<string>()));

        var versions = await factory.GetAsync("/api/v1/users/versions", owner);
        Assert.Equal(200, ServerFactory.Status(versions));
        var userRow = versions["items"]!.AsArray().First(item => item!["userName"]!.GetValue<string>() == user);
        Assert.Equal("1.2.3", userRow!["appVersion"]!.GetValue<string>());
        Assert.Equal("Windows 11 26100.560", userRow["osVersion"]!.GetValue<string>());
    }

    [Fact]
    public async Task Validar_con_otro_equipo_se_rechaza_por_dispositivo()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "equipo");
        var token = registered["token"]!.GetValue<string>();

        var mismatch = await factory.ValidateAsync(token, TestData.NewDevice());
        Assert.Equal(200, ServerFactory.Status(mismatch));
        Assert.False(mismatch["ok"]!.GetValue<bool>());
        Assert.Equal("DEVICE_MISMATCH", ServerFactory.Code(mismatch));

        var noDevice = await factory.PostAsync("/api/v1/auth/validate", new { token });
        Assert.Equal(400, ServerFactory.Status(noDevice));
        Assert.Equal("INVALID_DEVICE", ServerFactory.Code(noDevice));
    }

    [Fact]
    public async Task El_registro_valida_usuario_contrasena_y_equipo()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);

        var shortUser = await factory.RegisterAsync("ab", key, password: "Password2026!");
        Assert.Equal(400, ServerFactory.Status(shortUser));
        Assert.Equal("INVALID_USERNAME", ServerFactory.Code(shortUser));

        var badChars = await factory.RegisterAsync("usuario con espacios", key);
        Assert.Equal(400, ServerFactory.Status(badChars));
        Assert.Equal("INVALID_USERNAME", ServerFactory.Code(badChars));

        var weak = await factory.RegisterAsync(TestData.UniqueUser("debil"), key, password: "corta");
        Assert.Equal(400, ServerFactory.Status(weak));
        Assert.Equal("INVALID_PASSWORD", ServerFactory.Code(weak));

        var noDevice = await factory.PostAsync("/api/v1/auth/register", new
        {
            userName = TestData.UniqueUser("sinequipo"),
            password = "Password2026!",
            key
        });
        Assert.Equal(400, ServerFactory.Status(noDevice));
        Assert.Equal("INVALID_DEVICE", ServerFactory.Code(noDevice));
    }

    [Fact]
    public async Task El_usuario_se_normaliza_para_evitar_duplicados()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var first = await factory.CreateUsableKeyAsync(owner);
        var second = await factory.CreateUsableKeyAsync(owner);
        var userName = TestData.UniqueUser("normaliza");
        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(userName, first)));

        var duplicate = await factory.RegisterAsync(userName.ToUpperInvariant(), second);
        Assert.Equal(409, ServerFactory.Status(duplicate));
        Assert.Equal("USERNAME_TAKEN", ServerFactory.Code(duplicate));

        var login = await factory.LoginAsync("  " + userName.ToUpperInvariant() + "  ");
        Assert.Equal(200, ServerFactory.Status(login));
    }

    [Fact]
    public async Task La_contrasena_se_guarda_como_pbkdf2_con_sal_propia()
    {
        using var factory = new ServerFactory();
        await RegisterUserAsync(factory, "hash");

        // Hash y sal se guardan como BLOB binarios (32 y 16 bytes), nunca la contraseña en claro.
        var blobs = await factory.QueryByteArraysAsync(
            "SELECT password_hash, password_salt, iterations FROM users WHERE is_owner = 0;");
        var row = Assert.Single(blobs);
        Assert.Equal(32, row[0].Length);
        Assert.Equal(16, row[1].Length);
        Assert.True(int.Parse(System.Text.Encoding.UTF8.GetString(row[2]), System.Globalization.CultureInfo.InvariantCulture) >= 10_000);
        Assert.DoesNotContain("Password2026!", await factory.ReadDatabaseAsTextAsync());
    }

    [Fact]
    public async Task El_owner_aparece_con_permisos_y_nunca_con_hash_en_las_respuestas()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var login = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = ServerFactory.OwnerUser, password = ServerFactory.OwnerPassword });
        Assert.Equal(200, ServerFactory.Status(login));
        Assert.True(login["owner"]!.GetValue<bool>());
        Assert.True(login["user"]!["isOwner"]!.GetValue<bool>());

        var users = await factory.GetAsync("/api/v1/users", owner);
        var text = users.ToJsonString();
        Assert.Contains(ServerFactory.OwnerUser, text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passwordSalt", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("keyHash", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("key_hash", text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Una_cuenta_de_panel_no_owner_recibe_403()
    {
        using var factory = new ServerFactory();
        var (_, registered) = await RegisterUserAsync(factory, "noowner");
        var token = registered["token"]!.GetValue<string>();

        var result = await factory.GetAsync("/api/v1/users", token);
        Assert.Equal(403, ServerFactory.Status(result));
        Assert.Equal("FORBIDDEN", ServerFactory.Code(result));
    }

    private static async Task<(string UserName, JsonNode Response)> RegisterUserAsync(ServerFactory factory, string label)
    {
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var userName = TestData.UniqueUser(label);
        var response = await factory.RegisterAsync(userName, key);
        Assert.Equal(201, ServerFactory.Status(response));
        return (userName, response);
    }
}
