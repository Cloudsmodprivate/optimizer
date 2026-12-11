namespace CloudModz.Infrastructure.Licensing;

/// <summary>Origen del acceso concedido en este proceso.</summary>
public enum AccessSource
{
    Offline,
    Server,
    OfflineGrace
}

/// <summary>
/// Cómo se ha concedido el acceso. Se muestra en la interfaz y lo usan las ventanas de transición.
/// </summary>
public sealed record AccessContext(AccessSource Source, string Notice, bool GraceActive, DateTimeOffset? GraceEndsUtc)
{
    public static AccessContext Server(string notice = "") => new(AccessSource.Server, notice, false, null);

    public static AccessContext Offline(string notice = "") => new(AccessSource.Offline, notice, false, null);

    public static AccessContext Grace(DateTimeOffset ends, string notice) => new(AccessSource.OfflineGrace, notice, true, ends);

    public bool IsOffline => Source is AccessSource.Offline or AccessSource.OfflineGrace;

    /// <summary>Aviso corto para la cabecera: "Modo sin conexión · quedan 12 h de ventana".</summary>
    public string ShortLabel => Source switch
    {
        AccessSource.Server => "Servidor conectado",
        AccessSource.OfflineGrace => "Modo sin conexión · ventana graciosa",
        _ => "Modo sin conexión"
    };
}

public static class GraceWindow
{
    /// <summary>
    /// La ventana graciosa solo se aplica a las cuentas antiguas CMZ1 mientras dure la transición:
    /// una vez dentro de la ventana (o antes de la primera conexión con servidor configurado).
    /// </summary>
    public static bool IsOpen(AccountRecord account, DateTimeOffset now, TimeSpan grace)
    {
        if (account.Source != AccountSource.Offline) return false;
        if (account.LastValidationUtc is not { } validated) return true;
        return now - validated <= grace;
    }

    public static DateTimeOffset? EndsAt(AccountRecord account, TimeSpan grace)
        => account.Source == AccountSource.Offline
            ? (account.LastValidationUtc ?? DateTimeOffset.MinValue) + grace
            : null;
}
