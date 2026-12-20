using System.Text.Json.Serialization;
using CloudModz.Licensing;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>
/// Contrato entre la capa local (CMZ1, ventana graciosa) y la capa de servidor (CKU). La disposición
/// real vive en <see cref="LicensingClient"/>: la interfaz de acceso no necesita saber cuál responde.
/// </summary>
public interface ILicensingGateway
{
    bool IsServerConfigured { get; }

    LicenseServerOptions Options { get; }

    string MachineId { get; }

    AccountRecord? SessionAccount { get; }

    bool TryHasAccounts(out bool hasAccounts, out string error);

    Task<AuthResult> RegisterAsync(string userName, string password, string confirmPassword, string key, CancellationToken cancellationToken);

    Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken);

    Task<AuthResult> RenewAsync(string userName, string password, string key, CancellationToken cancellationToken);

    Task<AuthResult> MigrateAsync(string userName, string password, string key, CancellationToken cancellationToken);

    Task<ValidationOutcome> ValidateAsync(CancellationToken cancellationToken);

    /// <summary>Validación completa con mensaje del servidor, código y notificaciones activas.</summary>
    Task<ValidationResult> ValidateDetailedAsync(CancellationToken cancellationToken);

    /// <summary>Optimizaciones deshabilitadas por el servidor y catálogo activo.</summary>
    Task<ClientOptimizationPolicy> GetOptimizationsAsync(CancellationToken cancellationToken);

    /// <summary>Comunica al servidor el resultado real de aplicar, fallar o revertir una optimización.</summary>
    Task<bool> ReportOptimizationUsageAsync(string id, string outcome, CancellationToken cancellationToken);

    Task<bool> LogoutAsync(CancellationToken cancellationToken);
}

/// <summary>
/// Implementación de <see cref="ILicensingGateway"/> sobre <see cref="LicensingClient"/>. La renovación
/// con una key nueva intenta primero el servidor y cae a la renovación local con CMZ1.
/// </summary>
public sealed class ServerAwareLicensingGateway : ILicensingGateway
{
    private readonly LicensingClient _client;
    private readonly AuthenticationService _local;

    public ServerAwareLicensingGateway(LicensingClient client, AuthenticationService local)
    {
        _client = client;
        _local = local;
    }

    public bool IsServerConfigured => _client.IsServerConfigured;

    public LicenseServerOptions Options => _client.Options;

    public string MachineId => _client.MachineId;

    public AccountRecord? SessionAccount => _client.SessionAccount;

    public bool TryHasAccounts(out bool hasAccounts, out string error) => _local.TryHasAccounts(out hasAccounts, out error);

    public Task<AuthResult> RegisterAsync(string userName, string password, string confirmPassword, string key, CancellationToken cancellationToken)
        => _client.RegisterAsync(userName, password, confirmPassword, key, cancellationToken);

    public Task<AuthResult> LoginAsync(string userName, string password, CancellationToken cancellationToken)
        => _client.LoginAsync(userName, password, cancellationToken);

    public async Task<AuthResult> RenewAsync(string userName, string password, string key, CancellationToken cancellationToken)
    {
        if (_client.IsServerConfigured)
        {
            var migrated = await _client.MigrateAsync(userName, password, key, cancellationToken).ConfigureAwait(false);
            if (migrated.Success || migrated.Outcome != AuthOutcome.ServerUnavailable) return migrated;
        }

        var local = _local.Renew(userName, password, key);
        return local.Success ? local with { Access = AccessContext.Offline("Renovación local con key CMZ1.") } : local;
    }

    public Task<AuthResult> MigrateAsync(string userName, string password, string key, CancellationToken cancellationToken)
        => _client.MigrateAsync(userName, password, key, cancellationToken);

    public async Task<ValidationOutcome> ValidateAsync(CancellationToken cancellationToken)
        => (await _client.ValidateAsync(cancellationToken).ConfigureAwait(false)).Outcome;

    public Task<ValidationResult> ValidateDetailedAsync(CancellationToken cancellationToken)
        => _client.ValidateAsync(cancellationToken);

    public Task<ClientOptimizationPolicy> GetOptimizationsAsync(CancellationToken cancellationToken)
        => _client.GetOptimizationsAsync(cancellationToken);

    public Task<bool> ReportOptimizationUsageAsync(string id, string outcome, CancellationToken cancellationToken)
        => _client.ReportOptimizationUsageAsync(id, outcome, cancellationToken);

    public Task<bool> LogoutAsync(CancellationToken cancellationToken) => _client.LogoutAsync(cancellationToken);
}

/// <summary>Preferencias de licencia guardadas junto al resto de la configuración.</summary>
public sealed class LicensePreferences
{
    /// <summary>URL del servidor de licencias. Vacía en desarrollo con servidor local por defecto.</summary>
    public string? ServerUrl { get; set; }

    /// <summary>Horas de ventana graciosa para cuentas CMZ1 cuando el servidor no responde.</summary>
    public int GraceHours { get; set; } = 72;

    /// <summary>Modo beta aceptado por el usuario para ver pre-release.</summary>
    public bool BetaChannel { get; set; }

    /// <summary>Última cuenta que eligió el canal beta (el canal es por usuario, no por equipo).</summary>
    public string? BetaChannelUser { get; set; }

    public string? LastUserName { get; set; }
}
