using System.IO;
using System.Net.Http;
using CloudModz.Infrastructure.Licensing;
using CloudModz.Update.Policy;

namespace CloudModz.App.Services;

/// <summary>
/// Vigila la licencia mientras la aplicación está abierta: una validación al arrancar y otra cada
/// 15 minutos. Si el servidor indica actualización obligatoria, lo anuncia y la ventana principal
/// aplica el bloqueo sin opción de "seguir sin actualizar". También refresca las notificaciones y
/// las optimizaciones deshabilitadas por el servidor.
/// </summary>
public sealed class LicenseValidationService : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(15);

    private readonly ILicensingGateway _gateway;
    private readonly IUpdatePolicyProvider _policy;
    private readonly CancellationTokenSource _lifetime = new();
    private Task? _loop;

    public LicenseValidationService(ILicensingGateway gateway, IUpdatePolicyProvider policy)
    {
        _gateway = gateway;
        _policy = policy;
        _policy.PolicyChanged += OnPolicyChanged;
    }

    /// <summary>Token del ciclo de vida: se cancela al cerrar la aplicación.</summary>
    public CancellationToken LifetimeToken => _lifetime.Token;

    /// <summary>Última validación completada; la interfaz puede mostrarla.</summary>
    public ValidationOutcome? LastOutcome { get; private set; }

    public string LastMessage { get; private set; } = "Licencia sin validar en esta sesión.";

    public DateTimeOffset? LastRunUtc { get; private set; }

    /// <summary>Se dispara cuando la validación deja de ser válida (revocada, caducada, bloqueada, mantenimiento).</summary>
    public event EventHandler<ValidationResult>? AccessLapsed;

    /// <summary>Se dispara cuando el servidor exige actualizar antes de seguir.</summary>
    public event EventHandler<UpdatePolicy>? UpdateRequired;

    public void Start()
    {
        _loop ??= RunAsync();
    }

    public async Task<ValidationResult?> RunOnceAsync(CancellationToken cancellationToken)
    {
        if (!_gateway.IsServerConfigured)
        {
            LastMessage = "Sin servidor de licencias configurado: se mantiene el acceso local.";
            return null;
        }

        ValidationResult result;
        try
        {
            result = await _gateway.ValidateDetailedAsync(cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null;
        }
        catch (Exception ex)
        {
            LastOutcome = ValidationOutcome.Unreachable;
            LastMessage = "No se pudo validar la licencia: " + ex.Message;
            return null;
        }

        LastOutcome = result.Outcome;
        LastMessage = result.Message;
        LastRunUtc = DateTimeOffset.UtcNow;

        if (result.Notifications is not null)
        {
            ServerContentState.SetNotifications(result.Notifications);
        }

        if (result.Outcome == ValidationOutcome.Valid)
        {
            await RefreshOptimizationPolicyAsync(cancellationToken).ConfigureAwait(false);
        }

        if (result.Outcome is ValidationOutcome.Revoked or ValidationOutcome.Expired or ValidationOutcome.Invalid
            or ValidationOutcome.AccountBlocked or ValidationOutcome.Maintenance or ValidationOutcome.EmergencyStop)
        {
            AccessLapsed?.Invoke(this, result);
        }

        if (_policy.Current.IsBlocking)
        {
            UpdateRequired?.Invoke(this, _policy.Current);
        }

        return result;
    }

    private async Task RefreshOptimizationPolicyAsync(CancellationToken cancellationToken)
    {
        try
        {
            var policy = await _gateway.GetOptimizationsAsync(cancellationToken).ConfigureAwait(false);
            if (policy.ErrorCode is null)
            {
                ServerContentState.SetDisabledOptimizationIds(policy.DisabledIds);
            }
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            // Sin conexión se conserva la última política conocida en memoria.
        }
    }

    private async Task RunAsync()
    {
        using var timer = new PeriodicTimer(Interval);
        try
        {
            while (await timer.WaitForNextTickAsync(_lifetime.Token).ConfigureAwait(false))
            {
                await RunOnceAsync(_lifetime.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Cierre normal.
        }
    }

    private void OnPolicyChanged(object? sender, UpdatePolicy policy)
    {
        if (!policy.IsBlocking) return;
        UpdateRequired?.Invoke(this, policy);
    }

    public void Dispose()
    {
        _policy.PolicyChanged -= OnPolicyChanged;
        try
        {
            _lifetime.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ya cerrado.
        }

        _lifetime.Dispose();
        _ = _loop;
    }
}
