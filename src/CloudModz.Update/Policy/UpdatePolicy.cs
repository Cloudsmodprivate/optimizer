namespace CloudModz.Update.Policy;

/// <summary>
/// Política de versiones que aplica el servidor: qué versión es la mínima aceptable, si la
/// actualización es obligatoria y si se admiten pre-release. El cliente la recibe en la respuesta
/// de <c>/api/v1/auth/validate</c> (o del proxy de GitHub) y la guarda para el arranque.
/// </summary>
public sealed record UpdatePolicy(
    string? MinimumVersion = null,
    string? LatestVersion = null,
    bool UpdateRequired = false,
    bool BetaAllowed = false,
    string? Message = null,
    string? Code = null,
    DateTimeOffset? ReceivedUtc = null)
{
    /// <summary>Código de servidor que también marca la actualización como obligatoria.</summary>
    public const string VersionBlockedCode = "VERSION_BLOCKED";

    public static UpdatePolicy None { get; } = new();

    public bool IsBlocking => UpdateRequired || string.Equals(Code, VersionBlockedCode, StringComparison.OrdinalIgnoreCase);

    public static UpdatePolicy Merge(UpdatePolicy? previous, UpdatePolicy incoming)
    {
        if (previous is null) return incoming;
        return incoming with
        {
            UpdateRequired = incoming.UpdateRequired || previous.UpdateRequired,
            BetaAllowed = incoming.BetaAllowed || previous.BetaAllowed,
            MinimumVersion = incoming.MinimumVersion ?? previous.MinimumVersion,
            LatestVersion = incoming.LatestVersion ?? previous.LatestVersion,
            Message = incoming.Message ?? previous.Message,
            Code = incoming.Code ?? previous.Code
        };
    }
}

/// <summary>
/// Fuente única de la política de versiones dentro del proceso. La escribe la validación de
/// licencia y la lee la sección Updater y el arranque de la aplicación.
/// </summary>
public interface IUpdatePolicyProvider
{
    UpdatePolicy Current { get; }

    /// <summary>Publica una política nueva y notifica a los suscriptores.</summary>
    void Apply(UpdatePolicy policy);

    event EventHandler<UpdatePolicy>? PolicyChanged;
}

public sealed class UpdatePolicyProvider : IUpdatePolicyProvider
{
    private readonly object _gate = new();
    private UpdatePolicy _current = UpdatePolicy.None;

    public UpdatePolicy Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public event EventHandler<UpdatePolicy>? PolicyChanged;

    public void Apply(UpdatePolicy policy)
    {
        ArgumentNullException.ThrowIfNull(policy);
        UpdatePolicy merged;
        lock (_gate)
        {
            merged = UpdatePolicy.Merge(_current, policy) with { ReceivedUtc = policy.ReceivedUtc ?? DateTimeOffset.UtcNow };
            _current = merged;
        }

        PolicyChanged?.Invoke(this, merged);
    }
}
