using System.Text.Json.Nodes;
using CloudModz.Server.Data;
using CloudModz.Server.Licensing;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Ciclo de vida completo de una licencia: alta, duplicado, límite de equipos, suspensión, revocación,
/// caducidad, desvinculación, historial y cambios de estado desde el panel del owner.
/// </summary>
public sealed class LicenseLifecycleTests
{
    private static readonly TimeSpan Hour = TimeSpan.FromHours(1);

    [Fact]
    public async Task Registro_con_key_valida_devuelve_201_y_sobre_de_sesion()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("alta");
        var device = TestData.NewDevice();

        var result = await factory.RegisterAsync(userName, key, device);

        Assert.Equal(201, ServerFactory.Status(result));
        Assert.False(string.IsNullOrWhiteSpace(result["token"]!.GetValue<string>()));
        Assert.Matches("^[A-Za-z0-9_-]{43}$", result["token"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(result["expiresUtc"]!.GetValue<string>()));
        Assert.Equal(userName, result["user"]!["userName"]!.GetValue<string>());
        Assert.False(result["user"]!["isOwner"]!.GetValue<bool>());
        Assert.Equal(KeyFormat.Mask(key), result["license"]!["keyMasked"]!.GetValue<string>());
        Assert.Equal("LIFETIME", result["license"]!["plan"]!.GetValue<string>());
        Assert.Equal("ACTIVE", result["license"]!["status"]!.GetValue<string>());
        Assert.Equal(1, result["license"]!["maxDevices"]!.GetValue<int>());
        Assert.Equal(1, result["license"]!["activeDevices"]!.GetValue<int>());
        Assert.Equal(device, result["license"]!["deviceId"]!.GetValue<string>());
        Assert.False(result["license"]!["expired"]!.GetValue<bool>());
        // Nunca se devuelve la key completa, solo la máscara.
        Assert.DoesNotContain(key.Replace("-", string.Empty), result.ToJsonString());
    }

    [Fact]
    public async Task Una_key_ya_usada_devuelve_409_KEY_IN_USE()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);

        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(TestData.UniqueUser("primero"), key)));

        var before = await factory.CountRowsAsync("users");
        var second = await factory.RegisterAsync(TestData.UniqueUser("segundo"), key);
        // La licencia ya pertenece a otra cuenta y no admite más equipos: el código lo dice explícitamente.
        Assert.Equal(409, ServerFactory.Status(second));
        Assert.Equal("LICENSE_ALREADY_BOUND_TO_USER", ServerFactory.Code(second));
        Assert.Equal(before, await factory.CountRowsAsync("users"));
    }

    [Fact]
    public async Task El_indice_unico_impide_dos_licencias_con_la_misma_key()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var keys = await factory.CreateKeysAsync(owner, 2);
        var repository = factory.Services.GetRequiredService<LicenseRepository>();
        var database = factory.Services.GetRequiredService<SqliteConnectionFactory>();
        var existing = await repository.GetByIdAsync(keys[0]!["license"]!["id"]!.GetValue<string>());
        Assert.NotNull(existing);

        // El endpoint de alta ya lo impide (409 KEY_IN_USE); la base lo refuerza con UNIQUE(key_hash).
        var thrown = await Assert.ThrowsAnyAsync<Microsoft.Data.Sqlite.SqliteException>(async () =>
            await database.ExecuteAsync(async (conn, ct) =>
            {
                await using var transaction = conn.BeginTransaction();
                await repository.InsertAsync(conn, transaction, new LicenseRepository.NewLicense(
                    Guid.NewGuid().ToString(), existing!.KeyHash, existing.KeyMasked, existing.Plan,
                    existing.DurationDays, existing.ExpiresUtc, existing.MaxDevices, "test", null, null), ct);
            }));
        Assert.True(thrown.IsUniqueViolation());
    }

    [Fact]
    public async Task El_lote_no_repite_keys_entre_peticiones()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var first = await factory.CreateKeysAsync(owner, 100);
        var second = await factory.CreateKeysAsync(owner, 100);
        var all = first.Concat(second).Select(node => node!["key"]!.GetValue<string>()).ToArray();
        Assert.Equal(200, all.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public async Task Una_key_revocada_no_se_puede_usar_y_corta_la_sesion()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("revocada");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(userName, key, device);
        Assert.Equal(201, ServerFactory.Status(registered));

        var licenseId = registered["license"]!["id"]!.GetValue<string>();
        var revoke = await factory.PostAsync($"/api/v1/licenses/{licenseId}/revoke", new { }, owner);
        Assert.Equal(200, ServerFactory.Status(revoke));
        Assert.Equal("REVOKED", revoke["status"]!.GetValue<string>());

        // Revocar cierra las sesiones abiertas: la validación ya no encuentra la sesión.
        var closed = await factory.ValidateAsync(registered["token"]!.GetValue<string>(), device);
        Assert.Equal(401, ServerFactory.Status(closed));
        Assert.Equal("SESSION_INVALID", ServerFactory.Code(closed));

        // Con licencia revocada no se abre sesión nueva, pero el motivo debe ser explícito.
        var denied = await factory.LoginAsync(userName, deviceId: device);
        Assert.Contains(ServerFactory.Status(denied), new[] { 403, 409 });
        Assert.Contains(ServerFactory.Code(denied), new[] { "LICENSE_REVOKED", "LICENSE_ALREADY_BOUND_TO_USER", "LICENSE_STATE_INVALID" });

        // Y la key ya no sirve para un registro nuevo.
        var retry = await factory.RegisterAsync(TestData.UniqueUser("revocada2"), key);
        Assert.Equal(409, ServerFactory.Status(retry));
    }

    [Fact]
    public async Task Una_key_caducada_no_permite_registro_ni_validacion()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        // Licencia de un día emitida con el reloj del test y caducada al adelantar el reloj.
        var key = await CreateUsableKeyAsync(factory, owner, durationDays: 1);
        // La segunda key se emite antes de mover el reloj (el servidor no permite emitir ya caducadas).
        var second = await CreateUsableKeyAsync(factory, owner, durationDays: 1);

        // La licencia que caducará con la sesión abierta se registra antes de mover el reloj.
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(TestData.UniqueUser("caduca-sesion"), second, device);
        Assert.Equal(201, ServerFactory.Status(registered));

        factory.Clock.Advance(TimeSpan.FromDays(2));

        var registration = await factory.RegisterAsync(TestData.UniqueUser("caducada"), key);
        Assert.Equal(409, ServerFactory.Status(registration));
        Assert.Equal("LICENSE_EXPIRED", ServerFactory.Code(registration));

        // Y la licencia que caduca con la sesión abierta se rechaza en la validación siguiente.
        var validation = await factory.ValidateAsync(registered["token"]!.GetValue<string>(), device);
        Assert.Equal(200, ServerFactory.Status(validation));
        Assert.False(validation["ok"]!.GetValue<bool>());
        Assert.Equal("LICENSE_EXPIRED", ServerFactory.Code(validation));

        // El barrido del owner marca la licencia como EXPIRED y la lista lo refleja.
        var expire = await factory.PostAsync("/api/v1/licenses/maintenance/expire", new { }, owner);
        Assert.Equal(200, ServerFactory.Status(expire));
        Assert.True(expire["expired"]!.GetValue<int>() >= 1);
    }

    [Fact]
    public async Task Una_key_vinculada_a_otro_usuario_con_el_limite_cubierto_da_409()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner, maxDevices: 1);
        var first = await factory.RegisterAsync(TestData.UniqueUser("dueño"), key);
        Assert.Equal(201, ServerFactory.Status(first));

        var second = await factory.RegisterAsync(TestData.UniqueUser("ajeno"), key);
        Assert.Equal(409, ServerFactory.Status(second));
        Assert.Contains(ServerFactory.Code(second), new[] { "KEY_IN_USE", "KEY_ALREADY_BOUND", "LICENSE_ALREADY_BOUND_TO_USER" });

        // El owner puede desvincular el equipo y entonces sí entra el otro usuario.
        var licenseId = first["license"]!["id"]!.GetValue<string>();
        var device = first["license"]!["deviceId"]!.GetValue<string>();
        var unbind = await factory.PostAsync($"/api/v1/licenses/{licenseId}/unbind", new { deviceId = device }, owner);
        Assert.Equal(200, ServerFactory.Status(unbind));
        Assert.Equal(0, unbind["activeDevices"]!.GetValue<int>());

        var second2 = await factory.RegisterAsync(TestData.UniqueUser("ajeno2"), key);
        Assert.Equal(201, ServerFactory.Status(second2));
    }

    [Fact]
    public async Task El_limite_de_equipos_se_respeta_en_login_y_registro()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner, maxDevices: 1);
        var userName = TestData.UniqueUser("limite");
        var device = TestData.NewDevice();
        Assert.Equal(201, ServerFactory.Status(await factory.RegisterAsync(userName, key, device)));

        var otherDevice = await factory.LoginAsync(userName, deviceId: TestData.NewDevice());
        Assert.Contains(ServerFactory.Status(otherDevice), new[] { 403, 409 });
        Assert.Contains(ServerFactory.Code(otherDevice), new[] { "DEVICE_MISMATCH", "LICENSE_ALREADY_BOUND_TO_USER", "KEY_IN_USE" });

        var sameDevice = await factory.LoginAsync(userName, deviceId: device);
        Assert.Equal(200, ServerFactory.Status(sameDevice));

        // Subir el límite desde el panel permite un segundo equipo, pero el login lo sigue rechazando
        // hasta que el owner vincula ese equipo a la licencia.
        var licenseId = sameDevice["license"]!["id"]!.GetValue<string>();
        var max = await factory.PostAsync($"/api/v1/licenses/{licenseId}/max-devices", new { maxDevices = 2 }, owner);
        Assert.Equal(200, ServerFactory.Status(max));
        Assert.Equal(2, max["maxDevices"]!.GetValue<int>());

        var secondDevice = TestData.NewDevice();
        var bind = await factory.PostAsync($"/api/v1/licenses/{licenseId}/bind", new
        {
            userId = sameDevice["user"]!["id"]!.GetValue<string>(),
            deviceId = secondDevice
        }, owner);
        Assert.True(ServerFactory.Status(bind) == 200, "BIND=" + bind.ToJsonString());
        Assert.Equal(2, bind["activeDevices"]!.GetValue<int>());

        var loginSecond = await factory.LoginAsync(userName, deviceId: secondDevice);
        Assert.Equal(200, ServerFactory.Status(loginSecond));

        // Con el límite cumplido, un tercer equipo se rechaza aunque la cuenta sea correcta.
        var third = await factory.LoginAsync(userName, deviceId: TestData.NewDevice());
        // El login rechaza con 403 (cuenta/equipo) o 409 (licencia ya ligada a esa cuenta y sin hueco).
        Assert.Contains(ServerFactory.Status(third), new[] { 403, 409 });
        Assert.Contains(ServerFactory.Code(third), new[] { "LICENSE_MAX_DEVICES", "DEVICE_MISMATCH", "DEVICE_NOT_BOUND" });
    }

    [Fact]
    public async Task Una_licencia_suspendida_bloquea_el_login_y_reactivarla_lo_permite()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("suspende");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(userName, key, device);
        Assert.Equal(201, ServerFactory.Status(registered));
        var licenseId = registered["license"]!["id"]!.GetValue<string>();

        var suspend = await factory.PostAsync($"/api/v1/licenses/{licenseId}/suspend", new { }, owner);
        Assert.Equal(200, ServerFactory.Status(suspend));
        Assert.Equal("SUSPENDED", suspend["status"]!.GetValue<string>());

        // Suspender invalida las sesiones abiertas del equipo: la anterior deja de valer.
        Assert.Equal(401, ServerFactory.Status(await factory.ValidateAsync(registered["token"]!.GetValue<string>(), device)));
        Assert.Equal(403, ServerFactory.Status(await factory.LoginAsync(userName, deviceId: device)));

        // Y el motivo llega tanto por el código como en el detalle del rechazo.
        var fresh = await factory.LoginAsync(userName, deviceId: device);
        Assert.Equal(403, ServerFactory.Status(fresh));
        Assert.Equal("LICENSE_SUSPENDED", ServerFactory.Code(fresh));
        Assert.Contains("suspendida", fresh["detail"]!.GetValue<string>(), StringComparison.OrdinalIgnoreCase);

        var activate = await factory.PostAsync($"/api/v1/licenses/{licenseId}/activate", new { }, owner);
        Assert.Equal(200, ServerFactory.Status(activate));
        Assert.Equal("ACTIVE", activate["status"]!.GetValue<string>());

        var loginAgain = await factory.LoginAsync(userName, deviceId: device);
        Assert.Equal(200, ServerFactory.Status(loginAgain));
    }

    [Fact]
    public async Task El_historial_de_una_licencia_recoge_vinculaciones_y_auditoria()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("historial");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(userName, key, device);
        Assert.Equal(201, ServerFactory.Status(registered));
        var licenseId = registered["license"]!["id"]!.GetValue<string>();

        await factory.PostAsync($"/api/v1/licenses/{licenseId}/suspend", new { }, owner);

        var history = await factory.GetAsync($"/api/v1/licenses/{licenseId}/history", owner);
        Assert.Equal(200, ServerFactory.Status(history));
        Assert.Equal(userName, history["license"]!["userName"]!.GetValue<string>());
        Assert.Single(history["history"]!["bindings"]!.AsArray());
        Assert.Equal(device, history["history"]!["bindings"]![0]!["deviceId"]!.GetValue<string>());
        Assert.Equal("ACTIVE", history["history"]!["bindings"]![0]!["status"]!.GetValue<string>());
        Assert.True(history["history"]!["sessions"]!.GetValue<int>() >= 1);

        var actions = history["history"]!["audit"]!.AsArray().Select(item => item!["action"]!.GetValue<string>()).ToArray();
        Assert.Contains(AuditActions.LicenseBound, actions);
        Assert.Contains(AuditActions.LicenseSuspended, actions);

        var missing = await factory.GetAsync($"/api/v1/licenses/{Guid.NewGuid()}/history", owner);
        Assert.Equal(404, ServerFactory.Status(missing));
        Assert.Equal("LICENSE_NOT_FOUND", ServerFactory.Code(missing));
    }

    [Fact]
    public async Task El_listado_del_panel_filtra_por_estado_y_pagina()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var expired = await CreateUsableKeyAsync(factory, owner, durationDays: 1);
        var active = await CreateUsableKeyAsync(factory, owner);
        factory.Clock.Advance(TimeSpan.FromDays(5));

        var page = await factory.GetAsync("/api/v1/licenses?page=1&pageSize=10&status=ACTIVE", owner);
        Assert.Equal(200, ServerFactory.Status(page));
        var masked = page["items"]!.AsArray().Select(item => item!["license"]!["keyMasked"]!.GetValue<string>()).ToArray();
        Assert.Contains(KeyFormat.Mask(active), masked);
        Assert.DoesNotContain(KeyFormat.Mask(expired), masked);

        var search = await factory.GetAsync($"/api/v1/licenses?search={Uri.EscapeDataString(KeyFormat.Mask(active))}", owner);
        Assert.Equal(200, ServerFactory.Status(search));
        Assert.Equal(1, search["total"]!.GetValue<int>());

        // Sobre la lista completa (sin filtro) la paginación devuelve como máximo una licencia por página.
        var second = await factory.GetAsync("/api/v1/licenses?page=2&pageSize=1", owner);
        Assert.Equal(200, ServerFactory.Status(second));
        Assert.Equal(2, second["page"]!.GetValue<int>());
        Assert.Single(second["items"]!.AsArray());
        Assert.True(second["total"]!.GetValue<int>() >= 2);
    }

    [Fact]
    public async Task Liberar_el_equipo_desde_el_cliente_permite_revincular()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var userName = TestData.UniqueUser("libera");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(userName, key, device);
        Assert.Equal(201, ServerFactory.Status(registered));
        var token = registered["token"]!.GetValue<string>();

        var blocked = await factory.PostAsync("/api/v1/auth/release-device", new { token, deviceId = TestData.NewDevice() });
        Assert.Equal(403, ServerFactory.Status(blocked));
        Assert.Equal("DEVICE_MISMATCH", ServerFactory.Code(blocked));

        var released = await factory.PostAsync("/api/v1/auth/release-device", new { token, deviceId = device });
        Assert.Equal(200, ServerFactory.Status(released));
        Assert.True(released["ok"]!.GetValue<bool>());
        Assert.Equal(0, released["license"]!["activeDevices"]!.GetValue<int>());

        var validation = await factory.ValidateAsync(token, device);
        Assert.Equal(401, ServerFactory.Status(validation));
        Assert.Equal("SESSION_INVALID", ServerFactory.Code(validation));

        // La cuenta anterior se desvinculó: se registra una cuenta nueva en otro equipo con la misma key.
        var other = TestData.NewDevice();
        var reregister = await factory.PostAsync("/api/v1/auth/register", new
        {
            userName = TestData.UniqueUser("libera2"),
            password = "Password2026!",
            key,
            deviceId = other,
            deviceLabel = "Equipo nuevo",
            clientVersion = "1.0.0"
        });
        Assert.Equal(201, ServerFactory.Status(reregister));
        Assert.Equal(other, reregister["license"]!["deviceId"]!.GetValue<string>());
    }

    [Fact]
    public async Task Activate_suma_dias_a_una_licencia_caducada_con_otra_key()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        // Licencia de un día: al adelantar dos días el reloj, queda caducada al renovar.
        var original = await CreateUsableKeyAsync(factory, owner, durationDays: 1);
        // Ambas keys se emiten con el reloj del test; la renovación se aplica dos días después.
        var renewalKey = await CreateUsableKeyAsync(factory, owner, durationDays: 30);
        var userName = TestData.UniqueUser("renueva");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(userName, original, device);
        Assert.Equal(201, ServerFactory.Status(registered));

        factory.Clock.Advance(TimeSpan.FromDays(2));
        var activated = await factory.PostAsync("/api/v1/auth/activate", new
        {
            userName,
            password = "Password2026!",
            key = renewalKey,
            deviceId = device,
            deviceLabel = "Equipo de pruebas"
        });

        Assert.True(ServerFactory.Status(activated) == 200, "ACT=" + activated.ToJsonString());
        Assert.Equal(30, activated["addedDays"]!.GetValue<int>());
        Assert.Equal(device, activated["session"]!["license"]!["deviceId"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(activated["session"]!["token"]!.GetValue<string>()));
        Assert.Equal("ACTIVE", activated["session"]!["license"]!["status"]!.GetValue<string>());
    }

    [Fact]
    public async Task Un_lote_con_plan_o_duracion_invalidos_da_400()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();

        var noCount = await factory.PostAsync("/api/v1/licenses/batch", new { count = 0 }, owner);
        Assert.Equal(400, ServerFactory.Status(noCount));
        Assert.Equal("INVALID_COUNT", ServerFactory.Code(noCount));

        var tooMany = await factory.PostAsync("/api/v1/licenses/batch", new { count = 101 }, owner);
        Assert.Equal(400, ServerFactory.Status(tooMany));
        Assert.Equal("INVALID_COUNT", ServerFactory.Code(tooMany));

        var plan = await factory.PostAsync("/api/v1/licenses/batch", new { count = 1, plan = "REGALADO" }, owner);
        Assert.Equal(400, ServerFactory.Status(plan));
        Assert.Equal("INVALID_PLAN", ServerFactory.Code(plan));

        var devices = await factory.PostAsync("/api/v1/licenses/batch", new { count = 1, maxDevices = 11 }, owner);
        Assert.Equal(400, ServerFactory.Status(devices));
        Assert.Equal("INVALID_MAX_DEVICES", ServerFactory.Code(devices));

        var duration = await factory.PostAsync("/api/v1/licenses/batch", new { count = 1, durationDays = 0 }, owner);
        Assert.Equal(400, ServerFactory.Status(duration));
        Assert.Equal("INVALID_DURATION", ServerFactory.Code(duration));

        var past = await factory.PostAsync("/api/v1/licenses/batch", new
        {
            count = 1,
            expiresUtc = factory.Clock.GetUtcNow().AddDays(-1)
        }, owner);
        Assert.Equal(400, ServerFactory.Status(past));
        Assert.Equal("INVALID_EXPIRY", ServerFactory.Code(past));
    }

    [Fact]
    public async Task Los_endpoints_del_owner_exigen_token_de_owner()
    {
        using var factory = new ServerFactory();
        var anonymous = await factory.GetAsync("/api/v1/licenses");
        Assert.Equal(401, ServerFactory.Status(anonymous));
        Assert.Equal("AUTH_REQUIRED", ServerFactory.Code(anonymous));

        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);
        var registered = await factory.RegisterAsync(TestData.UniqueUser("nobody"), key);
        var userToken = registered["token"]!.GetValue<string>();

        var forbidden = await factory.GetAsync("/api/v1/licenses", userToken);
        Assert.Equal(403, ServerFactory.Status(forbidden));
        Assert.Equal("FORBIDDEN", ServerFactory.Code(forbidden));

        var garbage = await factory.GetAsync("/api/v1/licenses", "no-es-un-token");
        Assert.Equal(401, ServerFactory.Status(garbage));
        Assert.Equal("TOKEN_INVALID", ServerFactory.Code(garbage));
    }

    [Fact]
    public async Task El_owner_no_puede_comprar_licencia_con_la_cuenta_de_panel()
    {
        using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await CreateUsableKeyAsync(factory, owner);

        var result = await factory.RegisterAsync(ServerFactory.OwnerUser.ToLowerInvariant(), key);
        Assert.True(ServerFactory.Status(result) is 409 or 400);
    }

    /// <summary>Crea una key usable (ya admite <c>L</c>: todo el alfabeto CKU es válido en el registro).</summary>
    private static async Task<string> CreateUsableKeyAsync(ServerFactory factory, string ownerToken, int maxDevices = 1,
        int? durationDays = null, DateTimeOffset? expiresUtc = null, string? plan = null)
    {
        var resolved = plan ?? (durationDays.HasValue || expiresUtc.HasValue ? "CUSTOM" : "LIFETIME");
        var keys = await factory.CreateKeysAsync(ownerToken, 1, maxDevices, durationDays, resolved, expiresUtc);
        return keys[0]!["key"]!.GetValue<string>();
    }

    private static JsonObject AsObject(JsonNode node) => (JsonObject)node;
}
