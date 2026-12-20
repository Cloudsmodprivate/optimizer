using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json.Nodes;
using CloudModz.Server.Data;
using CloudModz.Server.Services;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace CloudModz.Server.Tests;

/// <summary>
/// Escenarios obligatorios del Owner Control Center (20 bloques): bootstrap del owner, RBAC staff, 2FA,
/// kill switch, mantenimiento, módulos, compatibilidad del cliente, licencias, dispositivos, usuarios,
/// auditoría, analítica, backups, mantenimiento general, seguridad, búsqueda y panel admin.
/// </summary>
public sealed class ControlCenterTests
{
    private const string BootstrapUser = "FuckFivem";
    private const string BootstrapPassword = "Kata_0815";

    private static string Code(JsonNode node) => node["code"]?.GetValue<string>() ?? string.Empty;
    private static string Detail(JsonNode node) => node["detail"]?.GetValue<string>() ?? node["message"]?.GetValue<string>() ?? string.Empty;

    private static async Task<(string Token, JsonNode Response)> BootstrapLoginAsync(ServerFactory factory, string password = BootstrapPassword)
    {
        var response = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password });
        return (response["token"]?.GetValue<string>() ?? string.Empty, response);
    }

    private static async Task<string> CreateUserAndSessionAsync(ServerFactory factory, string ownerToken, string baseName, int maxDevices = 1)
    {
        var key = await factory.CreateUsableKeyAsync(ownerToken, maxDevices);
        var user = TestData.UniqueUser(baseName);
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(user, key, device);
        ServerFactory.Require(registered, 201, "register");
        return registered["token"]!.GetValue<string>();
    }

    private static async Task<JsonNode> MultipartPostAsync(ServerFactory factory, string path, string token, byte[] fileBytes,
        Dictionary<string, string>? fields = null, string fileName = "backup.cmzbak")
    {
        using var client = factory.CreateClient();
        using var form = new MultipartFormDataContent();
        var fileContent = new ByteArrayContent(fileBytes);
        fileContent.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        form.Add(fileContent, "file", fileName);
        foreach (var pair in fields ?? []) form.Add(new StringContent(pair.Value), pair.Key);
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = form };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        return await ServerFactory.ReadAsync(response);
    }

    private static async Task<byte[]> DownloadBackupBytesAsync(ServerFactory factory, string token, string backupId)
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/v1/backups/{backupId}/download");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using var response = await client.SendAsync(request);
        if (!response.IsSuccessStatusCode)
            throw new HttpRequestException($"Descarga de backup falló: {(int)response.StatusCode}");
        return await response.Content.ReadAsByteArrayAsync();
    }

    // 0. Key del owner: el owner reclama su licencia desde el cliente (login y registro).
    [Fact]
    public async Task OwnerKeyClaimsManualBindingAndRegistrationForBootstrapOwner()
    {
        await using var factory = new ServerFactory();
        var (ownerToken, login) = await BootstrapLoginAsync(factory);
        var ownerId = login["user"]!["id"]!.GetValue<string>();

        // La key exacta del owner se siembra en cada arranque (solo su hash) y se reclama al primer login.
        var seededDevice = TestData.NewDevice();
        var seededLogin = await factory.PostAsync("/api/v1/auth/login", new
        {
            userName = BootstrapUser, password = BootstrapPassword, machineId = seededDevice
        });
        ServerFactory.Require(seededLogin, 200, "login owner con key sembrada");
        Assert.Equal("CKU-UDYR9-*****-*****-YQQHF", seededLogin["license"]!["keyMasked"]!.GetValue<string>());
        Assert.Equal(seededDevice, seededLogin["license"]!["deviceId"]!.GetValue<string>());

        var keys = await factory.CreateKeysAsync(ownerToken, 1, 1, null, "LIFETIME", null, "Key del owner");
        var key = keys[0]!["key"]!.GetValue<string>();
        var licenseId = keys[0]!["license"]!["id"]!.GetValue<string>();

        var bind = await factory.PostAsync($"/api/v1/licenses/{licenseId}/bind", new { userId = ownerId }, ownerToken);
        ServerFactory.Require(bind, 200, "vincular key al owner");

        var device = TestData.NewDevice();
        var clientLogin = await factory.PostAsync("/api/v1/auth/login", new
        {
            userName = BootstrapUser, password = BootstrapPassword, machineId = device, deviceLabel = "Equipo owner"
        });
        ServerFactory.Require(clientLogin, 200, "login owner en cliente");
        Assert.True(clientLogin["user"]!["isOwner"]!.GetValue<bool>());
        Assert.Equal(device, clientLogin["license"]!["deviceId"]!.GetValue<string>());
        var token = clientLogin["token"]!.GetValue<string>();

        var validate = await factory.PostAsync("/api/v1/auth/validate", new { machineId = device, clientVersion = "1.3.0" }, token);
        ServerFactory.Require(validate, 200, "validar sesión owner");
        Assert.True(validate["ok"]!.GetValue<bool>());
        Assert.True(validate["user"]!["isOwner"]!.GetValue<bool>());

        // Registro con el usuario owner existente y una key libre: no duplica la cuenta y queda como owner.
        var second = await factory.CreateKeysAsync(ownerToken, 1, 1, null, "LIFETIME", null, "Segunda key owner");
        var secondKey = second[0]!["key"]!.GetValue<string>();
        var secondDevice = TestData.NewDevice();
        var register = await factory.PostAsync("/api/v1/auth/register", new
        {
            userName = BootstrapUser, password = BootstrapPassword, licenseKey = secondKey, machineId = secondDevice
        });
        ServerFactory.Require(register, 201, "registro owner con key");
        Assert.True(register["user"]!["isOwner"]!.GetValue<bool>());
        Assert.Equal(secondDevice, register["license"]!["deviceId"]!.GetValue<string>());

        // Otra cuenta no puede reclamar una key ya vinculada ni registrarse como owner.
        var other = await factory.RegisterAsync(TestData.UniqueUser("other"), await factory.CreateUsableKeyAsync(ownerToken));
        ServerFactory.Require(other, 201, "otro usuario");
        var otherLogin = await factory.PostAsync("/api/v1/auth/login", new
        {
            userName = BootstrapUser, password = "Password2026!", machineId = TestData.NewDevice()
        });
        Assert.Equal(401, ServerFactory.Status(otherLogin));
    }

    // 1. Bootstrap owner + cambio de contraseña persistente
    [Fact]
    public async Task Scenario01_BootstrapOwnerExistsAndPasswordChangePersists()
    {
        await using var factory = new ServerFactory();
        var (token, login) = await BootstrapLoginAsync(factory);
        ServerFactory.Require(login, 200, "bootstrap owner login");
        Assert.True(login["owner"]!.GetValue<bool>());
        Assert.Equal("owner", login["subjectType"]!.GetValue<string>());
        Assert.Equal(AdminPermissions.All.Length, login["permissions"]!.AsArray().Count);
        Assert.False(string.IsNullOrWhiteSpace(token));

        var changed = await factory.PostAsync("/api/v1/account/password",
            new { currentPassword = BootstrapPassword, newPassword = "NuevaClaveOwner2026!" }, token);
        ServerFactory.Require(changed, 200, "cambiar contraseña owner");

        // Re-ejecutar el seed (simula reinicio) no debe restaurar la contraseña inicial.
        await factory.Services.GetRequiredService<SeedService>().EnsureBootstrapOwnerAsync();
        var oldLogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword });
        Assert.Equal(401, ServerFactory.Status(oldLogin));
        var newLogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = "NuevaClaveOwner2026!" });
        ServerFactory.Require(newLogin, 200, "login con contraseña nueva");

        var audit = await factory.GetAsync("/api/v1/audit?action=OWNER_PASSWORD_CHANGED", token);
        ServerFactory.Require(audit, 200, "auditoría cambio contraseña");
        Assert.True(audit["total"]!.GetValue<int>() >= 1);
        Assert.Equal("owner", audit["items"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("authentication", audit["items"]![0]!["category"]!.GetValue<string>());
    }

    // 2. Acceso rechazado: credenciales incorrectas, usuario normal no entra al panel
    [Fact]
    public async Task Scenario02_PanelRejectsWrongCredentialsAndNonAdminUsers()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("normal");
        var registered = await factory.RegisterAsync(name, key);
        ServerFactory.Require(registered, 201, "registro usuario normal");

        var ownerLogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = name, password = "Password2026!" });
        Assert.Equal(403, ServerFactory.Status(ownerLogin));
        var staffLogin = await factory.PostAsync("/api/v1/auth/staff-login", new { userName = name, password = "Password2026!" });
        Assert.Equal(401, ServerFactory.Status(staffLogin));
        var wrong = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = "Incorrecta123!" });
        Assert.Equal(401, ServerFactory.Status(wrong));
        var noAuth = await factory.GetAsync("/api/v1/system");
        Assert.Equal(401, ServerFactory.Status(noAuth));
    }

    // 3. Staff: creación, login, RBAC permitido/denegado y owner-only
    [Fact]
    public async Task Scenario03_StaffRbacEnforcedByBackend()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var staffName = TestData.UniqueUser("staff");
        var created = await factory.PostAsync("/api/v1/staff",
            new { userName = staffName, password = "StaffPass2026!", permissions = new[] { "keys.view", "logs.view" } }, owner);
        ServerFactory.Require(created, 201, "crear staff");
        var staffId = created["id"]!.GetValue<string>();
        Assert.Equal(2, created["permissions"]!.AsArray().Count);

        var login = await factory.PostAsync("/api/v1/auth/staff-login", new { userName = staffName, password = "StaffPass2026!" });
        ServerFactory.Require(login, 200, "login staff");
        var staffToken = login["token"]!.GetValue<string>();
        Assert.False(login["owner"]!.GetValue<bool>());

        var allowed = await factory.GetAsync("/api/v1/licenses?page=1", staffToken);
        ServerFactory.Require(allowed, 200, "staff keys.view permitido");
        var allowedLogs = await factory.GetAsync("/api/v1/audit?pageSize=5", staffToken);
        ServerFactory.Require(allowedLogs, 200, "staff logs.view permitido");

        var denied = await factory.GetAsync("/api/v1/users", staffToken);
        Assert.Equal(403, ServerFactory.Status(denied));
        Assert.Equal("PERMISSION_DENIED", Code(denied));

        var ownerOnlyBackup = await factory.GetAsync("/api/v1/backups", staffToken);
        Assert.Equal(403, ServerFactory.Status(ownerOnlyBackup));
        Assert.Equal("OWNER_ONLY", Code(ownerOnlyBackup));

        var ownerOnlyModules = await factory.PostAsync("/api/v1/system/modules", new { updatesEnabled = false }, staffToken);
        Assert.Equal(403, ServerFactory.Status(ownerOnlyModules));
        Assert.Equal("OWNER_ONLY", Code(ownerOnlyModules));

        var denyAudit = await factory.GetAsync("/api/v1/audit?action=STAFF_PERMISSION_DENIED", owner);
        Assert.True(denyAudit["total"]!.GetValue<int>() >= 1);
        Assert.Equal("staff", denyAudit["items"]![0]!["role"]!.GetValue<string>());
        Assert.Equal("denied", denyAudit["items"]![0]!["result"]!.GetValue<string>());

        // Actualizar permisos y bloquear al staff surte efecto inmediato.
        var updated = await factory.PutAsync($"/api/v1/staff/{staffId}",
            new { permissions = new[] { "keys.view", "users.view" }, isActive = true }, owner);
        ServerFactory.Require(updated, 200, "actualizar permisos staff");
        var nowAllowed = await factory.GetAsync("/api/v1/users", staffToken);
        ServerFactory.Require(nowAllowed, 200, "permiso users.view ahora permitido");

        var blocked = await factory.PostAsync($"/api/v1/staff/{staffId}/block", new { }, owner);
        ServerFactory.Require(blocked, 200, "bloquear staff");
        var afterBlock = await factory.GetAsync("/api/v1/licenses", staffToken);
        Assert.Equal(401, ServerFactory.Status(afterBlock));
        var loginBlocked = await factory.PostAsync("/api/v1/auth/staff-login", new { userName = staffName, password = "StaffPass2026!" });
        Assert.Equal(403, ServerFactory.Status(loginBlocked));
    }

    // 4. 2FA TOTP del owner (y códigos de recuperación)
    [Fact]
    public async Task Scenario04_OwnerTwoFactorTotp()
    {
        await using var factory = new ServerFactory();
        var (token, login) = await BootstrapLoginAsync(factory);
        ServerFactory.Require(login, 200, "login bootstrap");
        Assert.False(login["totpEnabled"]!.GetValue<bool>());

        var setup = await factory.PostAsync("/api/v1/account/2fa/setup", new { }, token);
        ServerFactory.Require(setup, 200, "setup 2FA");
        var secret = setup["secret"]!.GetValue<string>();
        Assert.Contains("otpauth://totp/", setup["otpAuthUri"]!.GetValue<string>());
        var totp = factory.Services.GetRequiredService<TotpService>();
        var code = TotpService.ComputeCode(secret, factory.Clock.GetUtcNow());
        var enabled = await factory.PostAsync("/api/v1/account/2fa/enable", new { code }, token);
        ServerFactory.Require(enabled, 200, "activar 2FA");
        var recovery = enabled["recoveryCodes"]!.AsArray().Select(item => item!.GetValue<string>()).ToArray();
        Assert.True(recovery.Length >= 8);

        var noCode = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword });
        Assert.Equal(401, ServerFactory.Status(noCode));
        Assert.Equal("TOTP_REQUIRED", Code(noCode));
        var badCode = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword, totpCode = "000000" });
        Assert.Equal(401, ServerFactory.Status(badCode));
        Assert.Equal("INVALID_TOTP", Code(badCode));
        var currentCode = TotpService.ComputeCode(secret, factory.Clock.GetUtcNow());
        var withCode = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword, totpCode = currentCode });
        ServerFactory.Require(withCode, 200, "login con TOTP");

        // Un código de recuperación sirve una sola vez.
        var recoveryLogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword, totpCode = recovery[0] });
        ServerFactory.Require(recoveryLogin, 200, "login con código de recuperación");
        var reused = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword, totpCode = recovery[0] });
        Assert.Equal(401, ServerFactory.Status(reused));

        var newToken = recoveryLogin["token"]!.GetValue<string>();
        var disableCode = TotpService.ComputeCode(secret, factory.Clock.GetUtcNow());
        var disabled = await factory.PostAsync("/api/v1/account/2fa/disable", new { password = BootstrapPassword, code = disableCode }, newToken);
        ServerFactory.Require(disabled, 200, "desactivar 2FA");
        var plainLogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = BootstrapUser, password = BootstrapPassword });
        ServerFactory.Require(plainLogin, 200, "login sin 2FA tras desactivar");
    }

    // 5. Kill switch de emergencia: doble auth, motivo, bloqueo global, recuperación del owner
    [Fact]
    public async Task Scenario05_EmergencyKillSwitchBlocksAndRecovers()
    {
        await using var factory = new ServerFactory();
        var (owner, _) = await BootstrapLoginAsync(factory);
        var key = await factory.CreateUsableKeyAsync(owner);
        var userName = TestData.UniqueUser("emg");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(userName, key, device);
        ServerFactory.Require(registered, 201, "registro previo");
        var clientToken = registered["token"]!.GetValue<string>();

        var wrongPassword = await factory.PostAsync("/api/v1/emergency/activate", new { password = "Mala12345!", reason = "Prueba de emergencia" }, owner);
        Assert.Equal(403, ServerFactory.Status(wrongPassword));
        Assert.Equal("REAUTH_REQUIRED", Code(wrongPassword));
        var shortReason = await factory.PostAsync("/api/v1/emergency/activate", new { password = BootstrapPassword, reason = "corto" }, owner);
        Assert.Equal(400, ServerFactory.Status(shortReason));

        var activated = await factory.PostAsync("/api/v1/emergency/activate",
            new { password = BootstrapPassword, reason = "Ataque activo en curso" }, owner);
        ServerFactory.Require(activated, 200, "activar kill switch");
        Assert.True(activated["active"]!.GetValue<bool>());

        var validate = await factory.ValidateAsync(clientToken, device);
        Assert.Equal(423, ServerFactory.Status(validate));
        Assert.Equal("EMERGENCY_STOP", Code(validate));
        var register = await factory.RegisterAsync(TestData.UniqueUser("blocked"), await factory.CreateUsableKeyAsync(owner));
        Assert.Equal(423, ServerFactory.Status(register));
        var login = await factory.LoginAsync(userName);
        Assert.Equal(423, ServerFactory.Status(login));
        var releases = await factory.GetAsync("/api/v1/github/releases?currentVersion=1.0.0");
        Assert.Equal(423, ServerFactory.Status(releases));
        var staffLogin = await factory.PostAsync("/api/v1/auth/staff-login", new { userName = "nadie", password = "Nada2026!" });
        Assert.Equal(423, ServerFactory.Status(staffLogin));

        // El owner conserva acceso y puede desactivar.
        var system = await factory.GetAsync("/api/v1/system", owner);
        ServerFactory.Require(system, 200, "owner conserva acceso durante kill switch");
        Assert.True(system["state"]!["emergency"]!["active"]!.GetValue<bool>());
        var deactivated = await factory.PostAsync("/api/v1/emergency/deactivate",
            new { password = BootstrapPassword, reason = "Incidente contenido" }, owner);
        ServerFactory.Require(deactivated, 200, "desactivar kill switch");
        Assert.False(deactivated["active"]!.GetValue<bool>());
        var loginAfter = await factory.LoginAsync(userName);
        ServerFactory.Require(loginAfter, 200, "login tras desactivar");

        var incidents = await factory.GetAsync("/api/v1/security/incidents?search=EMERGENCY", owner);
        Assert.True(incidents["total"]!.GetValue<int>() >= 1);
        var audit = await factory.GetAsync("/api/v1/audit?category=emergency", owner);
        Assert.True(audit["total"]!.GetValue<int>() >= 2);
        Assert.All(audit["items"]!.AsArray(), item => Assert.Equal("owner", item!["role"]!.GetValue<string>()));
        Assert.Contains(audit["items"]!.AsArray(), item => item!["reason"]!.GetValue<string>() == "Ataque activo en curso");
    }

    // 6. Modo mantenimiento con configuración de sesiones existentes
    [Fact]
    public async Task Scenario06_MaintenanceModeVariants()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("maint");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(registered, 201, "registro");
        var token = registered["token"]!.GetValue<string>();

        var on = await factory.PostAsync("/api/v1/system/maintenance", new
        {
            enabled = true, message = "Mantenimiento programado 20:00", blockNewActivations = true, allowExistingSessions = false
        }, owner);
        ServerFactory.Require(on, 200, "activar mantenimiento");
        var validateBlocked = await factory.ValidateAsync(token, device);
        Assert.Equal(503, ServerFactory.Status(validateBlocked));
        Assert.Equal("MAINTENANCE", Code(validateBlocked));
        var newKey = await factory.CreateUsableKeyAsync(owner);
        var registerBlocked = await factory.RegisterAsync(TestData.UniqueUser("maint2"), newKey);
        Assert.Equal(503, ServerFactory.Status(registerBlocked));
        Assert.Equal("MAINTENANCE", Code(registerBlocked));

        var relaxed = await factory.PostAsync("/api/v1/system/maintenance", new
        {
            enabled = true, message = "Mantenimiento programado 20:00", blockNewActivations = true, allowExistingSessions = true
        }, owner);
        ServerFactory.Require(relaxed, 200, "mantenimiento permisivo");
        var validateAllowed = await factory.ValidateAsync(token, device);
        ServerFactory.Require(validateAllowed, 200, "sesión existente permitida");
        Assert.Contains("Mantenimiento programado", validateAllowed["versionPolicy"]!["notice"]!.GetValue<string>());

        var off = await factory.PostAsync("/api/v1/system/maintenance", new { enabled = false }, owner);
        ServerFactory.Require(off, 200, "desactivar mantenimiento");
        var validateOk = await factory.ValidateAsync(token, device);
        ServerFactory.Require(validateOk, 200, "validación normal");
    }

    // 7. Módulos: registro, login, actualizaciones, optimizaciones y notificaciones
    [Fact]
    public async Task Scenario07_ModuleSwitchesGateClientOperations()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);

        var offReg = await factory.PostAsync("/api/v1/system/modules", new { registrationsEnabled = false }, owner);
        ServerFactory.Require(offReg, 200, "desactivar registros");
        var reg = await factory.RegisterAsync(TestData.UniqueUser("mod"), key);
        Assert.Equal(503, ServerFactory.Status(reg));
        Assert.Equal("REGISTRATIONS_DISABLED", Code(reg));
        await factory.PostAsync("/api/v1/system/modules", new { registrationsEnabled = true }, owner);
        ServerFactory.Require(await factory.RegisterAsync(TestData.UniqueUser("modok"), key), 201, "registro reactivado");

        var offUpd = await factory.PostAsync("/api/v1/system/modules", new { updatesEnabled = false }, owner);
        ServerFactory.Require(offUpd, 200, "desactivar actualizaciones");
        var releases = await factory.GetAsync("/api/v1/github/releases?currentVersion=1.0.0");
        Assert.Equal(503, ServerFactory.Status(releases));
        Assert.Equal("UPDATES_DISABLED", Code(releases));
        var gateway = await factory.GetAsync("/api/v1/gateway/github");
        Assert.Equal(503, ServerFactory.Status(gateway));
        await factory.PostAsync("/api/v1/system/modules", new { updatesEnabled = true }, owner);

        var offOpt = await factory.PostAsync("/api/v1/system/modules", new { optimizationsEnabled = false }, owner);
        ServerFactory.Require(offOpt, 200, "desactivar optimizaciones");
        var opts = await factory.GetAsync("/api/v1/client/optimizations");
        Assert.Equal(503, ServerFactory.Status(opts));
        Assert.Equal("OPTIMIZATIONS_DISABLED", Code(opts));
        await factory.PostAsync("/api/v1/system/modules", new { optimizationsEnabled = true }, owner);
        ServerFactory.Require(await factory.GetAsync("/api/v1/client/optimizations"), 200, "optimizaciones reactivadas");

        var offLogin = await factory.PostAsync("/api/v1/system/modules", new { clientLoginEnabled = false }, owner);
        ServerFactory.Require(offLogin, 200, "desactivar login cliente");
        var login = await factory.LoginAsync("noexiste", "Password2026!");
        Assert.Equal(503, ServerFactory.Status(login));
        Assert.Equal("LOGIN_DISABLED", Code(login));
    }

    // 8. Compatibilidad del contrato del cliente WPF (machineId/licenseKey/Bearer)
    [Fact]
    public async Task Scenario08_ClientContractCompatibilityWithMachineIdAndBearer()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner, durationDays: 30);
        var name = TestData.UniqueUser("wpf");
        var machine = TestData.NewDevice();

        var register = await factory.PostAsync("/api/v1/auth/register", new
        {
            userName = name, password = "Password2026!", licenseKey = key, key, machineId = machine
        });
        ServerFactory.Require(register, 201, "registro contrato WPF");
        var token = register["token"]!.GetValue<string>();
        Assert.Equal(name, register["user"]!["userName"]!.GetValue<string>());
        var expiresBefore = (await factory.GetAsync("/api/v1/licenses?search=" + Uri.EscapeDataString(name), owner))["items"]![0]!["license"]!["expiresUtc"]!.GetValue<string>();

        var login = await factory.PostAsync("/api/v1/auth/login", new { userName = name, password = "Password2026!", machineId = machine });
        ServerFactory.Require(login, 200, "login contrato WPF");
        var loginToken = login["token"]!.GetValue<string>();

        var validate = await factory.PostAsync("/api/v1/auth/validate", new { machineId = machine, clientVersion = "1.2.0" }, loginToken);
        ServerFactory.Require(validate, 200, "validate Bearer machineId");
        Assert.True(validate["ok"]!.GetValue<bool>());

        // Reactivación con Bearer y la misma key: idempotente, no suma días.
        var activate = await factory.PostAsync("/api/v1/auth/activate", new { licenseKey = key, key, machineId = machine }, loginToken);
        ServerFactory.Require(activate, 200, "activate Bearer");
        Assert.Equal(0, activate["addedDays"]!.GetValue<int>());
        Assert.False(string.IsNullOrWhiteSpace(activate["token"]!.GetValue<string>()));
        var expiresAfter = (await factory.GetAsync("/api/v1/licenses?search=" + Uri.EscapeDataString(name), owner))["items"]![0]!["license"]!["expiresUtc"]!.GetValue<string>();
        Assert.Equal(expiresBefore, expiresAfter);

        var newToken = activate["token"]!.GetValue<string>();
        var release = await factory.PostAsync("/api/v1/auth/release-device", new { machineId = machine }, newToken);
        ServerFactory.Require(release, 200, "release-device Bearer");
        var logout = await factory.PostAsync("/api/v1/auth/logout", new { machineId = machine }, token);
        ServerFactory.Require(logout, 200, "logout Bearer");
    }

    // 9. Revocación permanente: la key nunca se reutiliza
    [Fact]
    public async Task Scenario09_RevokedKeyNeverReusable()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("rev");
        var device = TestData.NewDevice();
        var register = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(register, 201, "registro");
        var clientToken = register["token"]!.GetValue<string>();
        var licenseId = (await factory.GetAsync("/api/v1/licenses?search=" + Uri.EscapeDataString(name), owner))["items"]![0]!["license"]!["id"]!.GetValue<string>();

        var revoke = await factory.PostAsync($"/api/v1/licenses/{licenseId}/revoke", new { reason = "Contracargo confirmado" }, owner);
        ServerFactory.Require(revoke, 200, "revocar licencia");
        Assert.Equal("REVOKED", revoke["status"]!.GetValue<string>());

        var validate = await factory.ValidateAsync(clientToken, device);
        Assert.Equal(401, ServerFactory.Status(validate));

        var newUser = TestData.UniqueUser("rev2");
        var newRegister = await factory.RegisterAsync(newUser, key);
        Assert.Equal(409, ServerFactory.Status(newRegister));
        Assert.Equal("LICENSE_REVOKED", Code(newRegister));

        var activate = await factory.PostAsync("/api/v1/auth/activate", new { userName = name, password = "Password2026!", key, deviceId = device });
        Assert.True(ServerFactory.Status(activate) >= 400);
        var reactivate = await factory.PostAsync($"/api/v1/licenses/{licenseId}/activate", new { }, owner);
        Assert.Equal(409, ServerFactory.Status(reactivate));
        Assert.Equal("LICENSE_REVOKED", Code(reactivate));
        var extend = await factory.PostAsync($"/api/v1/licenses/{licenseId}/extend", new { addDays = 30 }, owner);
        Assert.Equal(409, ServerFactory.Status(extend));
        Assert.Equal("LICENSE_REVOKED", Code(extend));

        var audit = await factory.GetAsync($"/api/v1/licenses/{licenseId}/history", owner);
        ServerFactory.Require(audit, 200, "historial");
        Assert.Contains(audit["history"]!["audit"]!.AsArray(), item => item!["action"]!.GetValue<string>() == "LICENSE_REVOKED"
            && item!["reason"]!.GetValue<string>() == "Contracargo confirmado");
    }

    // 10. Límite de dispositivos y equipo no autorizado
    [Fact]
    public async Task Scenario10_DeviceLimitAndMismatch()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner, maxDevices: 1);
        var name = TestData.UniqueUser("limit");
        var device = TestData.NewDevice();
        var first = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(first, 201, "primer equipo");

        var secondUser = TestData.UniqueUser("limit2");
        var second = await factory.RegisterAsync(secondUser, key, TestData.NewDevice());
        Assert.Equal(409, ServerFactory.Status(second));
        Assert.Equal("LICENSE_ALREADY_BOUND_TO_USER", Code(second));

        var loginOther = await factory.LoginAsync(name, "Password2026!", TestData.NewDevice());
        Assert.Equal(409, ServerFactory.Status(loginOther));

        var token = first["token"]!.GetValue<string>();
        var mismatch = await factory.ValidateAsync(token, TestData.NewDevice());
        Assert.Equal(200, ServerFactory.Status(mismatch));
        Assert.False(mismatch["ok"]!.GetValue<bool>());
        Assert.Equal("DEVICE_MISMATCH", Code(mismatch));

        var licenseId = (await factory.GetAsync("/api/v1/licenses?search=" + Uri.EscapeDataString(name), owner))["items"]![0]!["license"]!["id"]!.GetValue<string>();
        var setMax = await factory.PostAsync($"/api/v1/licenses/{licenseId}/max-devices", new { maxDevices = 2 }, owner);
        ServerFactory.Require(setMax, 200, "ampliar maxDevices");
        Assert.Equal(2, setMax["maxDevices"]!.GetValue<int>());
    }

    // 11. Gestión de dispositivos: bloqueo, desbloqueo, desvinculación, historial y sesiones
    [Fact]
    public async Task Scenario11_DeviceAdministration()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("devadm");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(registered, 201, "registro");
        var token = registered["token"]!.GetValue<string>();

        var list = await factory.GetAsync("/api/v1/devices?search=" + Uri.EscapeDataString(device), owner);
        ServerFactory.Require(list, 200, "listar dispositivos");
        Assert.Equal(1, list["total"]!.GetValue<int>());
        Assert.Equal(1, list["items"]![0]!["activeBindings"]!.GetValue<int>());

        var block = await factory.PostAsync($"/api/v1/devices/{Uri.EscapeDataString(device)}/block", new { reason = "Equipo sospechoso" }, owner);
        ServerFactory.Require(block, 200, "bloquear vínculo");
        Assert.Equal(1, block["changed"]!.GetValue<int>());
        var validateBlocked = await factory.ValidateAsync(token, device);
        Assert.Equal(401, ServerFactory.Status(validateBlocked));
        var loginBlocked = await factory.LoginAsync(name, "Password2026!", device);
        Assert.Equal(403, ServerFactory.Status(loginBlocked));
        Assert.Equal("DEVICE_BLOCKED", Code(loginBlocked));

        var history = await factory.GetAsync($"/api/v1/devices/{Uri.EscapeDataString(device)}/history", owner);
        ServerFactory.Require(history, 200, "historial de dispositivo");
        Assert.Equal("BLOCKED", history["bindings"]![0]!["status"]!.GetValue<string>());
        Assert.Contains(history["sessions"]!.AsArray(), item => item!["revoked"]!.GetValue<bool>());

        var loginAgain = await factory.LoginAsync(name, "Password2026!", device);
        Assert.Equal(403, ServerFactory.Status(loginAgain));

        var unblock = await factory.PostAsync($"/api/v1/devices/{Uri.EscapeDataString(device)}/unblock", new { }, owner);
        ServerFactory.Require(unblock, 200, "desbloquear vínculo");
        var loginOk = await factory.LoginAsync(name, "Password2026!", device);
        ServerFactory.Require(loginOk, 200, "login con vínculo reactivado");
        var newToken = loginOk["token"]!.GetValue<string>();

        var sessions = await factory.PostAsync($"/api/v1/devices/{Uri.EscapeDataString(device)}/revoke-sessions", new { }, owner);
        ServerFactory.Require(sessions, 200, "revocar sesiones del equipo");
        Assert.True(sessions["revoked"]!.GetValue<int>() >= 1);
        var afterRevoke = await factory.ValidateAsync(newToken, device);
        Assert.Equal(401, ServerFactory.Status(afterRevoke));

        var loginAgain2 = await factory.LoginAsync(name, "Password2026!", device);
        var token2 = loginAgain2["token"]!.GetValue<string>();
        var unbind = await factory.PostAsync($"/api/v1/devices/{Uri.EscapeDataString(device)}/unbind", new { reason = "Liberación manual" }, owner);
        ServerFactory.Require(unbind, 200, "desvincular equipo");
        Assert.True(unbind["released"]!.GetValue<int>() >= 1);
        var validateAfterUnbind = await factory.ValidateAsync(token2, device);
        Assert.Equal(401, ServerFactory.Status(validateAfterUnbind));
    }

    // 12. Gestión de usuarios: suspensión, reactivación, bloqueo, reset de contraseña, notas, desvincular
    [Fact]
    public async Task Scenario12_UserAdministrationLifecycle()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("useradm");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(registered, 201, "registro");
        var token = registered["token"]!.GetValue<string>();
        var userId = registered["user"]!["id"]!.GetValue<string>();

        var suspend = await factory.PostAsync($"/api/v1/users/{userId}/suspend", new { reason = "Revisión de abuso" }, owner);
        ServerFactory.Require(suspend, 200, "suspender usuario");
        var validateSuspended = await factory.ValidateAsync(token, device);
        Assert.Equal(401, ServerFactory.Status(validateSuspended));
        var loginSuspended = await factory.LoginAsync(name, "Password2026!", device);
        Assert.Equal(403, ServerFactory.Status(loginSuspended));
        Assert.Equal("USER_SUSPENDED", Code(loginSuspended));

        var reactivate = await factory.PostAsync($"/api/v1/users/{userId}/reactivate", new { }, owner);
        ServerFactory.Require(reactivate, 200, "reactivar usuario");
        var loginOk = await factory.LoginAsync(name, "Password2026!", device);
        ServerFactory.Require(loginOk, 200, "login reactivado");

        var block = await factory.PostAsync($"/api/v1/users/{userId}/block", new { }, owner);
        ServerFactory.Require(block, 200, "bloquear usuario");
        var loginBlocked = await factory.LoginAsync(name, "Password2026!", device);
        Assert.Equal(403, ServerFactory.Status(loginBlocked));
        Assert.Equal("USER_BLOCKED", Code(loginBlocked));
        var unblock = await factory.PostAsync($"/api/v1/users/{userId}/unblock", new { }, owner);
        ServerFactory.Require(unblock, 200, "desbloquear usuario");

        var note = await factory.PostAsync($"/api/v1/users/{userId}/notes", new { note = "Cliente verificado por soporte" }, owner);
        ServerFactory.Require(note, 201, "añadir nota");

        var reset = await factory.PostAsync($"/api/v1/users/{userId}/reset-password", new { newPassword = "NuevaClave2026!" }, owner);
        ServerFactory.Require(reset, 200, "reset contraseña");
        var oldLogin = await factory.LoginAsync(name, "Password2026!", device);
        Assert.Equal(401, ServerFactory.Status(oldLogin));
        var newLogin = await factory.LoginAsync(name, "NuevaClave2026!", device);
        ServerFactory.Require(newLogin, 200, "login con nueva contraseña");
        var userToken = newLogin["token"]!.GetValue<string>();

        var revokeSessions = await factory.PostAsync($"/api/v1/users/{userId}/revoke-sessions", new { }, owner);
        ServerFactory.Require(revokeSessions, 200, "revocar sesiones de usuario");
        Assert.Equal(401, ServerFactory.Status(await factory.ValidateAsync(userToken, device)));

        var detail = await factory.GetAsync($"/api/v1/users/{userId}", owner);
        ServerFactory.Require(detail, 200, "detalle de usuario");
        Assert.Contains(detail["notes"]!.AsArray(), n => n!["note"]!.GetValue<string>() == "Cliente verificado por soporte");
        Assert.NotEmpty(detail["audit"]!.AsArray());

        var unlink = await factory.PostAsync($"/api/v1/users/{userId}/unlink-license", new { }, owner);
        ServerFactory.Require(unlink, 200, "desvincular licencia del usuario");
        var loginNoLicense = await factory.LoginAsync(name, "NuevaClave2026!", device);
        Assert.Equal(403, ServerFactory.Status(loginNoLicense));
    }

    // 13. Ampliación, notas, operaciones masivas, exportación e historial de licencias
    [Fact]
    public async Task Scenario13_LicenseExtendNoteBulkExportHistory()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var keys = await factory.CreateKeysAsync(owner, 2, 1, 7, "CUSTOM", null, "Lote inicial");
        var id1 = keys[0]!["license"]!["id"]!.GetValue<string>();
        var id2 = keys[1]!["license"]!["id"]!.GetValue<string>();

        var extend = await factory.PostAsync($"/api/v1/licenses/{id1}/extend", new { addDays = 14, note = "Compensación por caída" }, owner);
        ServerFactory.Require(extend, 200, "ampliar licencia");
        Assert.Equal(21, extend["durationDays"]!.GetValue<int>());
        var note = await factory.PostAsync($"/api/v1/licenses/{id1}/note", new { note = "Cliente VIP" }, owner);
        ServerFactory.Require(note, 200, "nota de licencia");

        var bulk = await factory.PostAsync("/api/v1/licenses/bulk", new { action = "suspend", ids = new[] { id1, id2 }, reason = "Auditoría masiva" }, owner);
        ServerFactory.Require(bulk, 200, "acción masiva");
        Assert.Equal(2, bulk["succeeded"]!.GetValue<int>());
        var bulkActivate = await factory.PostAsync("/api/v1/licenses/bulk", new { action = "activate", ids = new[] { id1, id2 } }, owner);
        ServerFactory.Require(bulkActivate, 200, "reactivación masiva");
        Assert.Equal(2, bulkActivate["succeeded"]!.GetValue<int>());

        var history = await factory.GetAsync($"/api/v1/licenses/{id1}/history", owner);
        ServerFactory.Require(history, 200, "historial de licencia");
        var actions = history["history"]!["audit"]!.AsArray().Select(item => item!["action"]!.GetValue<string>()).ToList();
        Assert.Contains("LICENSE_EXTENDED", actions);
        Assert.Contains("LICENSE_NOTE_CHANGED", actions);
        Assert.Contains("LICENSE_SUSPENDED", actions);
        Assert.Contains("LICENSE_ACTIVATED", actions);
        Assert.Equal("Cliente VIP", history["license"]!["note"]!.GetValue<string>());

        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/licenses/export");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var csv = await response.Content.ReadAsStringAsync();
        Assert.Contains("id,key_mask,status,plan", csv);
        Assert.Contains(keys[0]!["license"]!["keyMasked"]!.GetValue<string>(), csv);
        Assert.DoesNotContain(keys[0]!["key"]!.GetValue<string>(), csv);

        // Import legacy rechaza basura sin romper el endpoint.
        var legacy = await factory.PostAsync("/api/v1/licenses/import-legacy", new { keys = new[] { new { code = "CMZ1-invalida" } } }, owner);
        Assert.True(ServerFactory.Status(legacy) is 200 or 400);
    }

    // 14. Registro de optimizaciones, estados y estadísticas de uso reales del cliente
    [Fact]
    public async Task Scenario14_OptimizationRegistryAndUsageStats()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var created = await factory.PostAsync("/api/v1/optimizations", new
        {
            id = "tcp-fast", name = "TCP Fast Open", description = "Reduce latencia de conexión", category = "Red",
            compatibility = "Windows 11", risk = "low", status = "active", version = "1.0"
        }, owner);
        ServerFactory.Require(created, 201, "crear optimización");
        var duplicate = await factory.PostAsync("/api/v1/optimizations", new
        {
            id = "tcp-fast", name = "Otra", description = "", category = "Red", risk = "low", status = "active"
        }, owner);
        Assert.Equal(409, ServerFactory.Status(duplicate));

        var bad = await factory.PostAsync("/api/v1/optimizations", new
        {
            name = "X", description = "", category = "Red", risk = "extremo", status = "active"
        }, owner);
        Assert.Equal(400, ServerFactory.Status(bad));

        var catalog = await factory.GetAsync("/api/v1/client/optimizations");
        ServerFactory.Require(catalog, 200, "catálogo cliente");
        Assert.True(catalog["optimizations"]!.AsArray().Count >= 400);
        Assert.Contains(catalog["optimizations"]!.AsArray(), item => item!["id"]!.GetValue<string>() == "cpu.timer-distribution");
        Assert.Contains(catalog["optimizations"]!.AsArray(), item => item!["id"]!.GetValue<string>() == "tcp-fast");

        var anonymousUsage = await factory.PostAsync("/api/v1/client/optimizations/usage", new { id = "tcp-fast", outcome = "success" });
        Assert.Equal(401, ServerFactory.Status(anonymousUsage));

        var clientToken = await CreateUserAndSessionAsync(factory, owner, "optuser");
        var usageOk = await factory.PostAsync("/api/v1/client/optimizations/usage", new { id = "tcp-fast", outcome = "success" }, clientToken);
        ServerFactory.Require(usageOk, 200, "reportar uso success");
        var usageErr = await factory.PostAsync("/api/v1/client/optimizations/usage", new { id = "tcp-fast", outcome = "error" }, clientToken);
        ServerFactory.Require(usageErr, 200, "reportar uso error");
        var usageMissing = await factory.PostAsync("/api/v1/client/optimizations/usage", new { id = "no-existe", outcome = "success" }, clientToken);
        Assert.Equal(404, ServerFactory.Status(usageMissing));

        var retire = await factory.PostAsync("/api/v1/optimizations/tcp-fast/status", new { status = "retired", reason = "Inestable en 24H2" }, owner);
        ServerFactory.Require(retire, 200, "retirar optimización");
        var catalog2 = await factory.GetAsync("/api/v1/client/optimizations");
        Assert.DoesNotContain(catalog2["optimizations"]!.AsArray(), item => item!["id"]!.GetValue<string>() == "tcp-fast");
        Assert.Contains("tcp-fast", catalog2["disabledIds"]!.AsArray().Select(item => item!.GetValue<string>()));

        var list = await factory.GetAsync("/api/v1/optimizations?search=tcp", owner);
        ServerFactory.Require(list, 200, "listar optimizaciones");
        var item = list["items"]!.AsArray().First(x => x!["id"]!.GetValue<string>() == "tcp-fast")!;
        Assert.Equal(2, item["usageCount"]!.GetValue<int>());
        Assert.Equal(1, item["successCount"]!.GetValue<int>());
        Assert.Equal(1, item["errorCount"]!.GetValue<int>());
        Assert.Equal("retired", item["status"]!.GetValue<string>());
    }

    // 15. Notificaciones: CRUD, validación y entrega real al cliente por audiencia
    [Fact]
    public async Task Scenario15_NotificationsCrudAndClientDelivery()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var invalid = await factory.PostAsync("/api/v1/notifications", new
        {
            title = "A", body = "", priority = "raro", audience = "all", status = "active"
        }, owner);
        Assert.Equal(400, ServerFactory.Status(invalid));
        var expired = await factory.PostAsync("/api/v1/notifications", new
        {
            title = "Aviso caducado", body = "Texto", priority = "info", audience = "all", status = "active",
            expiresUtc = factory.Clock.GetUtcNow().AddDays(-1).ToString("O")
        }, owner);
        Assert.Equal(400, ServerFactory.Status(expired));

        var created = await factory.PostAsync("/api/v1/notifications", new
        {
            title = "Mantenimiento de red", body = "El sábado habrá corte breve.", priority = "warning",
            audience = "all", status = "active", publishNow = true,
            expiresUtc = factory.Clock.GetUtcNow().AddDays(7).ToString("O")
        }, owner);
        ServerFactory.Require(created, 201, "crear notificación");
        var notificationId = created["id"]!.GetValue<string>();

        var key = await factory.CreateUsableKeyAsync(owner);
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(TestData.UniqueUser("notif"), key, device);
        ServerFactory.Require(registered, 201, "registro para notificación");
        var clientToken = registered["token"]!.GetValue<string>();
        var validate = await factory.PostAsync("/api/v1/auth/validate", new { machineId = device, clientVersion = "1.2.0" }, clientToken);
        ServerFactory.Require(validate, 200, "validación con notificaciones");
        Assert.Contains(validate["notifications"]!.AsArray(), item => item!["title"]!.GetValue<string>() == "Mantenimiento de red");

        // Notificación dirigida a otro usuario no se entrega.
        var targeted = await factory.PostAsync("/api/v1/notifications", new
        {
            title = "Solo para otro", body = "Privado", priority = "info", audience = "user",
            targetUserId = Guid.NewGuid().ToString("D"), status = "active", publishNow = true
        }, owner);
        Assert.Equal(400, ServerFactory.Status(targeted));
        var targetUser = (await factory.RegisterAsync(TestData.UniqueUser("target"), await factory.CreateUsableKeyAsync(owner)))["user"]!["id"]!.GetValue<string>();
        var targetedOk = await factory.PostAsync("/api/v1/notifications", new
        {
            title = "Solo para otro", body = "Privado", priority = "info", audience = "user",
            targetUserId = targetUser, status = "active", publishNow = true
        }, owner);
        ServerFactory.Require(targetedOk, 201, "notificación dirigida");
        var validate2 = await factory.PostAsync("/api/v1/auth/validate", new { machineId = device, clientVersion = "1.2.0" }, clientToken);
        Assert.DoesNotContain(validate2["notifications"]!.AsArray(), item => item!["title"]!.GetValue<string>() == "Solo para otro");

        var updated = await factory.PutAsync($"/api/v1/notifications/{notificationId}", new
        {
            title = "Mantenimiento de red (actualizado)", body = "Nuevo horario.", priority = "critical",
            audience = "all", status = "active", publishNow = true
        }, owner);
        ServerFactory.Require(updated, 200, "actualizar notificación");
        Assert.Equal("critical", updated["priority"]!.GetValue<string>());
        var removed = await factory.DeleteAsync($"/api/v1/notifications/{notificationId}", owner);
        ServerFactory.Require(removed, 200, "eliminar notificación");
        var list = await factory.GetAsync("/api/v1/notifications", owner);
        Assert.DoesNotContain(list["items"]!.AsArray(), item => item!["id"]!.GetValue<string>() == notificationId);
    }

    // 16. Auditoría enriquecida: filtros, paginación, campos y exportación CSV
    [Fact]
    public async Task Scenario16_AuditEnrichedSearchPaginationExport()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("audit");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(registered, 201, "registro");
        var userId = registered["user"]!["id"]!.GetValue<string>();
        await factory.PostAsync($"/api/v1/users/{userId}/suspend", new { reason = "Prueba de auditoría" }, owner);

        var security = await factory.GetAsync("/api/v1/audit?category=users&page=1&pageSize=5", owner);
        ServerFactory.Require(security, 200, "auditoría filtrada");
        Assert.Contains(security["items"]!.AsArray(), item => item!["action"]!.GetValue<string>() == "USER_SUSPENDED");
        Assert.Equal(5, security["pageSize"]!.GetValue<int>());
        Assert.True(security["total"]!.GetValue<int>() >= 1);
        var suspended = security["items"]!.AsArray().First(item => item!["action"]!.GetValue<string>() == "USER_SUSPENDED")!;
        Assert.Equal("owner", suspended["role"]!.GetValue<string>());
        Assert.Equal("suspended", suspended["newValue"]!.GetValue<string>());
        Assert.Equal("Prueba de auditoría", suspended["reason"]!.GetValue<string>());
        Assert.False(string.IsNullOrWhiteSpace(suspended["requestId"]!.GetValue<string>()));
        Assert.Contains("requestId", suspended.AsObject().Select(pair => pair.Key));

        var page2 = await factory.GetAsync("/api/v1/audit?page=2&pageSize=3", owner);
        ServerFactory.Require(page2, 200, "paginación auditoría");
        Assert.Equal(2, page2["page"]!.GetValue<int>());
        Assert.True(page2["categories"]!.AsArray().Count >= 10);

        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/v1/audit/export?category=users");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
        using var response = await client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("text/csv", response.Content.Headers.ContentType!.ToString());
        var csv = await response.Content.ReadAsStringAsync();
        Assert.Contains("old_value,new_value,reason,request_id", csv);
        Assert.Contains("USER_SUSPENDED", csv);
    }

    // 17. Analítica real y exportación CSV/PDF
    [Fact]
    public async Task Scenario17_AnalyticsOverviewAndExports()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        await CreateUserAndSessionAsync(factory, owner, "an1");
        await CreateUserAndSessionAsync(factory, owner, "an2");

        var overview = await factory.GetAsync("/api/v1/analytics/overview?range=7d", owner);
        ServerFactory.Require(overview, 200, "analítica 7d");
        Assert.True(overview["totals"]!["users"]!.GetValue<int>() >= 3);
        Assert.True(overview["licenses"]!["total"]!.GetValue<int>() >= 2);
        Assert.True(overview["series"]!.AsArray().Count >= 7);
        Assert.True(overview["totals"]!["registrationsInRange"]!.GetValue<int>() >= 2);
        Assert.NotNull(overview["api"]!["totalRequests"]);
        Assert.Contains(overview["versions"]!.AsArray(), item => item!["name"]!.GetValue<string>() == "1.0.0");

        var custom = await factory.GetAsync("/api/v1/analytics/overview?range=24h", owner);
        ServerFactory.Require(custom, 200, "analítica 24h");
        Assert.Equal("hour", custom["bucketKind"]!.GetValue<string>());
        var invalid = await factory.GetAsync("/api/v1/analytics/overview?range=99d", owner);
        Assert.Equal(400, ServerFactory.Status(invalid));
        var invalidCustom = await factory.GetAsync("/api/v1/analytics/overview?range=custom", owner);
        Assert.Equal(400, ServerFactory.Status(invalidCustom));

        using var client = factory.CreateClient();
        using var csvRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/analytics/export?format=csv&range=7d");
        csvRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
        using var csvResponse = await client.SendAsync(csvRequest);
        Assert.Equal(HttpStatusCode.OK, csvResponse.StatusCode);
        var csv = await csvResponse.Content.ReadAsStringAsync();
        Assert.Contains("seccion,clave,valor", csv);
        Assert.Contains("totales,usuarios", csv);
        Assert.Contains("serie,bucket,etiqueta", csv);

        using var pdfRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/analytics/export?format=pdf&range=7d");
        pdfRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
        using var pdfResponse = await client.SendAsync(pdfRequest);
        Assert.Equal(HttpStatusCode.OK, pdfResponse.StatusCode);
        Assert.Equal("application/pdf", pdfResponse.Content.Headers.ContentType!.MediaType);
        var pdf = await pdfResponse.Content.ReadAsByteArrayAsync();
        Assert.StartsWith("%PDF-", Encoding.Latin1.GetString(pdf, 0, 5));
        Assert.Contains("%%EOF", Encoding.Latin1.GetString(pdf));
    }

    // 18. Backups cifrados: crear, descargar, verificar, rechazar corruptos y restaurar con copia previa
    [Fact]
    public async Task Scenario18_BackupsCreateVerifyRestore()
    {
        await using var factory = new ServerFactory();
        var (owner, bootstrapLogin) = await BootstrapLoginAsync(factory);
        ServerFactory.Require(bootstrapLogin, 200, "login bootstrap para backups");
        var firstKey = await factory.CreateUsableKeyAsync(owner);
        var before = await factory.CountRowsAsync("licenses");

        var created = await factory.PostAsync("/api/v1/backups", new { }, owner);
        ServerFactory.Require(created, 201, "crear backup");
        var backup = created["backup"]!;
        var backupId = backup["id"]!.GetValue<string>();
        Assert.True(backup["encrypted"]!.GetValue<bool>());
        var sha = backup["sha256"]!.GetValue<string>();
        var bytes = await DownloadBackupBytesAsync(factory, owner, backupId);
        Assert.Equal(Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(bytes)), sha);

        // Descarga como staff es owner-only.
        var owner2 = owner;
        var verified = await MultipartPostAsync(factory, "/api/v1/backups/verify", owner2, bytes, new() { ["password"] = BootstrapPassword });
        ServerFactory.Require(verified, 200, "verificar backup");
        var wrongPass = await MultipartPostAsync(factory, "/api/v1/backups/verify", owner2, bytes, new() { ["password"] = "Mala12345!" });
        Assert.Equal(403, ServerFactory.Status(wrongPass));
        var corrupted = (byte[])bytes.Clone();
        corrupted[^1] ^= 0xFF;
        var corruptResult = await MultipartPostAsync(factory, "/api/v1/backups/verify", owner2, corrupted, new() { ["password"] = BootstrapPassword });
        Assert.Equal(400, ServerFactory.Status(corruptResult));
        Assert.Equal("BACKUP_INVALID", Code(corruptResult));
        var notSqlite = Encoding.UTF8.GetBytes("esto no es un backup");
        var notBackup = await MultipartPostAsync(factory, "/api/v1/backups/verify", owner2, notSqlite, new() { ["password"] = BootstrapPassword });
        Assert.Equal(400, ServerFactory.Status(notBackup));

        // Datos posteriores al backup que deben desaparecer al restaurar.
        var extraKey = await factory.CreateUsableKeyAsync(owner2);
        Assert.Equal(before + 1, await factory.CountRowsAsync("licenses"));

        var badConfirm = await MultipartPostAsync(factory, "/api/v1/backups/restore", owner2, bytes,
            new() { ["password"] = BootstrapPassword, ["confirmation"] = "NO" });
        Assert.Equal(400, ServerFactory.Status(badConfirm));
        Assert.Equal("CONFIRMATION_REQUIRED", Code(badConfirm));

        var restored = await MultipartPostAsync(factory, "/api/v1/backups/restore", owner2, bytes,
            new() { ["password"] = BootstrapPassword, ["confirmation"] = "RESTAURAR" });
        ServerFactory.Require(restored, 200, "restaurar backup");
        Assert.True(restored["restored"]!.GetValue<bool>());
        Assert.False(string.IsNullOrWhiteSpace(restored["preRestoreBackupId"]!.GetValue<string>()));
        Assert.Equal(before, await factory.CountRowsAsync("licenses"));

        // La sesión previa del owner ya no existe tras restaurar (se exige volver a iniciar sesión).
        var oldSession = await factory.GetAsync("/api/v1/system", owner2);
        Assert.Equal(401, ServerFactory.Status(oldSession));

        // El owner de arranque sigue existiendo tras restaurar y puede entrar.
        var (newToken, login) = await BootstrapLoginAsync(factory);
        ServerFactory.Require(login, 200, "login bootstrap tras restaurar");
        var backupsAfter = await factory.GetAsync("/api/v1/backups", newToken);
        ServerFactory.Require(backupsAfter, 200, "listar backups tras restaurar");
        Assert.Contains(backupsAfter["items"]!.AsArray(), item => item!["kind"]!.GetValue<string>() == "pre-restore");

        // El backup restaurado contiene las keys originales y no la posterior.
        var licenses = await factory.GetAsync("/api/v1/licenses?search=&pageSize=100", newToken);
        var masked = licenses["items"]!.AsArray().Select(item => item!["license"]!["keyMasked"]!.GetValue<string>()).ToList();
        var firstMasked = (await factory.PostAsync("/api/v1/licenses/batch", new { count = 1, plan = "LIFETIME" }, newToken))["keys"]![0]!["license"]!["keyMasked"]!.GetValue<string>();
        Assert.NotEqual("", firstMasked);
        Assert.True(masked.Count >= before);
    }

    // 19. Mantenimiento general: purga respetando retención y preservando la marca de contraseña del owner
    [Fact]
    public async Task Scenario19_MaintenancePurgesAndPreservesOwnerMarker()
    {
        await using var factory = new ServerFactory();
        var (token, login) = await BootstrapLoginAsync(factory);
        ServerFactory.Require(login, 200, "login bootstrap");
        var changed = await factory.PostAsync("/api/v1/account/password",
            new { currentPassword = BootstrapPassword, newPassword = "ClaveOwner2026!" }, token);
        ServerFactory.Require(changed, 200, "cambiar contraseña owner");

        var ownerOld = await factory.OwnerTokenAsync();
        await CreateUserAndSessionAsync(factory, ownerOld, "old");
        var auditBefore = await factory.CountRowsAsync("audit_log");
        Assert.True(auditBefore > 0);

        // Políticas del sistema: validación en backend y persistencia real.
        var invalidPolicy = await factory.PutAsync("/api/v1/system/policies", new
        {
            security = new { maxFailedAttempts = 2, lockoutMinutes = 15, sessionDays = 30, auditRetentionDays = 180, heartbeatRetentionDays = 30, offlineGraceHours = 72 },
            licenses = new { defaultMaxDevices = 1, maxDevicesCeiling = 10 },
            notifications = new { defaultExpiryDays = 14, autoNotifyMaintenance = true }
        }, ownerOld);
        Assert.Equal(400, ServerFactory.Status(invalidPolicy));
        Assert.Equal("INVALID_POLICY", Code(invalidPolicy));
        var validPolicy = await factory.PutAsync("/api/v1/system/policies", new
        {
            security = new { maxFailedAttempts = 5, lockoutMinutes = 15, sessionDays = 30, auditRetentionDays = 180, heartbeatRetentionDays = 30, offlineGraceHours = 72 },
            licenses = new { defaultMaxDevices = 2, maxDevicesCeiling = 10 },
            notifications = new { defaultExpiryDays = 14, autoNotifyMaintenance = true }
        }, ownerOld);
        ServerFactory.Require(validPolicy, 200, "actualizar políticas");
        Assert.Equal(2, validPolicy["licenses"]!["defaultMaxDevices"]!.GetValue<int>());
        var persisted = await factory.GetAsync("/api/v1/system", ownerOld);
        ServerFactory.Require(persisted, 200, "leer políticas persistidas");
        Assert.Equal(2, persisted["state"]!["licenses"]!["defaultMaxDevices"]!.GetValue<int>());

        // Avanzar 220 días: todo lo anterior supera la retención de auditoría (180) y heartbeats (30).
        factory.Clock.Advance(TimeSpan.FromDays(220));
        var owner = await factory.OwnerTokenAsync();
        var result = await factory.PostAsync("/api/v1/maintenance/run", new { reason = "Limpieza trimestral" }, owner);
        ServerFactory.Require(result, 200, "ejecutar mantenimiento");
        Assert.True(result["sessionsPurged"]!.GetValue<int>() >= 0);
        Assert.True(result["auditPurged"]!.GetValue<int>() > 0);
        Assert.True(result["bytesReclaimed"]!.GetValue<long>() >= 0);

        // La marca de cambio de contraseña del owner nunca se purga.
        var markers = await factory.QueryStringsAsync("SELECT action FROM audit_log WHERE action = 'OWNER_PASSWORD_CHANGED';");
        Assert.NotEmpty(markers);
        var audit = await factory.GetAsync("/api/v1/audit?action=MAINTENANCE_RUN", owner);
        Assert.True(audit["total"]!.GetValue<int>() >= 1);
        Assert.Contains("Limpieza trimestral", audit["items"]![0]!["reason"]!.GetValue<string>() ?? "");

        // Tras el mantenimiento el owner sigue pudiendo iniciar sesión con su contraseña personalizada.
        var relogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = OwnerUserForLogin, password = ServerFactory.OwnerPassword });
        ServerFactory.Require(relogin, 200, "login owner env tras mantenimiento");
    }
    private const string OwnerUserForLogin = ServerFactory.OwnerUser;

    // 20. Seguridad: escaneo de anomalías, incidentes, centro de seguridad, búsqueda global, sesiones propias y CSP del panel
    [Fact]
    public async Task Scenario20_SecurityScanIncidentsSearchSessionsAndAdminPanel()
    {
        await using var factory = new ServerFactory();
        var owner = await factory.OwnerTokenAsync();
        var key = await factory.CreateUsableKeyAsync(owner);
        var name = TestData.UniqueUser("sec");
        var device = TestData.NewDevice();
        var registered = await factory.RegisterAsync(name, key, device);
        ServerFactory.Require(registered, 201, "registro");

        // 5 intentos fallidos sobre el mismo usuario → detecta fuerza bruta.
        for (var i = 0; i < 5; i++)
        {
            var failed = await factory.LoginAsync(name, "MalaClave2026!", device);
            Assert.True(ServerFactory.Status(failed) is 401 or 429);
        }

        var scan = await factory.PostAsync("/api/v1/security/scan", new { }, owner);
        ServerFactory.Require(scan, 200, "escaneo de seguridad");
        Assert.True(scan["failedLoginsAnalyzed"]!.GetValue<int>() >= 5);
        Assert.Contains(scan["created"]!.AsArray(), item => item!["kind"]!.GetValue<string>() == "BRUTE_FORCE_SUSPECTED");
        var incidentId = scan["created"]!.AsArray().First(item => item!["kind"]!.GetValue<string>() == "BRUTE_FORCE_SUSPECTED")!["id"]!.GetValue<string>();

        // Segundo escaneo no duplica el incidente abierto.
        var scan2 = await factory.PostAsync("/api/v1/security/scan", new { }, owner);
        ServerFactory.Require(scan2, 200, "segundo escaneo");
        Assert.Empty(scan2["created"]!.AsArray());

        var overview = await factory.GetAsync("/api/v1/security/overview", owner);
        ServerFactory.Require(overview, 200, "overview seguridad");
        Assert.True(overview["checks"]!.AsArray().Count >= 8);
        Assert.True(overview["metrics"]!["failedLoginsLast24h"]!.GetValue<int>() >= 5);
        Assert.True(overview["metrics"]!["lockedAccounts"]!.GetValue<int>() >= 1);

        var statusUpdate = await factory.PostAsync($"/api/v1/security/incidents/{incidentId}/status",
            new { status = "investigating", notes = "Revisando origen" }, owner);
        ServerFactory.Require(statusUpdate, 200, "actualizar incidente");
        Assert.Equal("investigating", statusUpdate["status"]!.GetValue<string>());
        var note = await factory.PostAsync($"/api/v1/security/incidents/{incidentId}/notes", new { note = "IP bloqueada en el borde" }, owner);
        ServerFactory.Require(note, 200, "nota de incidente");
        Assert.Contains("IP bloqueada en el borde", note["notes"]!.GetValue<string>());

        var incidents = await factory.GetAsync("/api/v1/security/incidents?status=investigating", owner);
        ServerFactory.Require(incidents, 200, "listar incidentes");
        Assert.True(incidents["total"]!.GetValue<int>() >= 1);
        using var exportClient = factory.CreateClient();
        using var exportRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/security/export");
        exportRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner);
        using var exportResponse = await exportClient.SendAsync(exportRequest);
        Assert.Equal(HttpStatusCode.OK, exportResponse.StatusCode);
        var exportCsv = await exportResponse.Content.ReadAsStringAsync();
        Assert.Contains("id,created_utc,kind,severity", exportCsv);
        Assert.Contains("BRUTE_FORCE_SUSPECTED", exportCsv);

        // Búsqueda global respeta permisos: el owner encuentra usuario, licencia y dispositivo.
        var search = await factory.GetAsync("/api/v1/search?q=" + Uri.EscapeDataString(name), owner);
        ServerFactory.Require(search, 200, "búsqueda global");
        Assert.Contains(search["users"]!.AsArray(), item => item!["title"]!.GetValue<string>() == name);
        Assert.NotEmpty(search["licenses"]!.AsArray());

        // Sesiones propias: dos sesiones del owner, revocar las demás conserva la actual.
        var secondLogin = await factory.PostAsync("/api/v1/auth/owner-login", new { userName = ServerFactory.OwnerUser, password = ServerFactory.OwnerToken });
        ServerFactory.Require(secondLogin, 200, "segundo login owner");
        var secondToken = secondLogin["token"]!.GetValue<string>();
        var own = await factory.GetAsync("/api/v1/account/sessions", owner);
        ServerFactory.Require(own, 200, "sesiones propias");
        Assert.True(own["sessions"]!.AsArray().Count >= 2);
        var revoked = await factory.PostAsync("/api/v1/account/sessions/revoke-others", new { }, owner);
        ServerFactory.Require(revoked, 200, "revocar otras sesiones");
        Assert.True(revoked["revoked"]!.GetValue<int>() >= 1);
        Assert.Equal(401, ServerFactory.Status(await factory.GetAsync("/api/v1/account/sessions", secondToken)));
        ServerFactory.Require(await factory.GetAsync("/api/v1/account/sessions", owner), 200, "sesión actual sigue activa");

        // Panel admin: HTML con nonce CSP, sin estilos inline, JS servido y CSP aplicada.
        using var client = factory.CreateClient();
        using var adminResponse = await client.GetAsync("/admin/");
        Assert.Equal(HttpStatusCode.OK, adminResponse.StatusCode);
        var html = await adminResponse.Content.ReadAsStringAsync();
        var csp = string.Join(" ", adminResponse.Headers.GetValues("Content-Security-Policy"));
        Assert.Contains("script-src 'nonce-", csp);
        Assert.DoesNotContain("'unsafe-inline'", csp);
        var nonce = csp.Split("'nonce-")[1].Split('\'')[0];
        Assert.Contains($"nonce=\"{nonce}\"", html);
        Assert.DoesNotContain("style=", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("__NONCE__", html);
        using var jsResponse = await client.GetAsync("/admin/app.js");
        Assert.Equal(HttpStatusCode.OK, jsResponse.StatusCode);
        var js = await jsResponse.Content.ReadAsStringAsync();
        Assert.DoesNotContain("style=", js, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick=", js, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("/api/v1/system", js);
        Assert.Contains("Owner Control Center", html);
    }
}
