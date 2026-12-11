using CloudModz.Licensing;

namespace CloudModz.Infrastructure.Licensing;

/// <summary>Estado de la política de versiones aplicable a este equipo.</summary>
public sealed class PolicyState
{
    public string? MinimumVersion { get; init; }
    public string? LatestVersion { get; init; }
    public bool UpdateRequired { get; init; }
    public bool BetaAllowed { get; init; }
    public string? Message { get; init; }
    public DateTimeOffset? ReceivedUtc { get; init; }

    public static PolicyState None { get; } = new();
}

/// <summary>Política de versiones que entrega el servidor. La guarda el contenedor de la aplicación.</summary>
public interface IPolicyStore
{
    PolicyState Current { get; }

    void Apply(PolicyState state);
}

public sealed class PolicyStore : IPolicyStore
{
    private readonly object _gate = new();
    private PolicyState _current = PolicyState.None;

    public PolicyState Current
    {
        get
        {
            lock (_gate) return _current;
        }
    }

    public void Apply(PolicyState state)
    {
        lock (_gate)
        {
            _current = new PolicyState
            {
                MinimumVersion = state.MinimumVersion ?? _current.MinimumVersion,
                LatestVersion = state.LatestVersion ?? _current.LatestVersion,
                UpdateRequired = state.UpdateRequired || _current.UpdateRequired,
                BetaAllowed = state.BetaAllowed || _current.BetaAllowed,
                Message = state.Message ?? _current.Message,
                ReceivedUtc = state.ReceivedUtc ?? DateTimeOffset.UtcNow
            };
        }
    }
}

/// <summary>Secreto de la sesión en curso, solo en memoria mientras el proceso vive.</summary>
public interface ISessionTokenStore
{
    string? Token { get; }

    void Set(string? token);
}

public sealed class SessionTokenStore : ISessionTokenStore
{
    public string? Token { get; private set; }

    public void Set(string? token) => Token = token;
}
