using CloudModz.Infrastructure.Licensing;
using CloudModz.Update.Policy;

namespace CloudModz.App.Services;

/// <summary>
/// Vigila la licencia mientras la aplicación está abierta: una validación al arrancar y otra cada
/// 15 minutos. Si el servidor indica actualización obligatoria, lo anuncia y la ventana principal
/// aplica el bloqueo sin opción de "seguir sin actualizar".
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

    /// <summary>Se dispara cuando la validación deja de ser válida (revocada, caducada, ventana agotada).</summary>
    public event EventHandler<ValidationOutcome>? AccessLapsed;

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
            result = await ValidateAsync(cancellationToken).ConfigureAwait(false);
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

        if (result.Outcome is ValidationOutcome.Revoked or ValidationOutcome.Expired or ValidationOutcome.Invalid)
        {
            AccessLapsed?.Invoke(this, result.Outcome);
        }

        if (_policy.Current.IsBlocking)
        {
            UpdateRequired?.Invoke(this, _policy.Current);
        }

        return result;
    }

    private async Task<ValidationResult> ValidateAsync(CancellationToken cancellationToken)
    {
        // La pasarela expone solo el resultado tipado; el mensaje corto se recompone aquí.
        var outcome = await _gateway.ValidateAsync(cancellationToken).ConfigureAwait(false);
        var message = outcome switch
        {
            ValidationOutcome.Valid => "Licencia validada con el servidor.",
            ValidationOutcome.Unreachable => "Modo sin conexión: se mantiene la ventana graciosa de las cuentas CMZ1.",
            ValidationOutcome.NotConfigured => "Sin servidor configurado.",
            _ => "El servidor ha rechazado la licencia (" + outcome + ")."
        };

        return new ValidationResult(outcome, message);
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
