namespace CloudModz.Infrastructure.Licensing;

public enum AuthOutcome
{
    Success,
    InvalidInput,
    InvalidCredentials,
    KeyInvalid,
    KeyInUse,
    Expired,
    StorageError,
    KeyRevoked,
    KeyBoundToAnotherUser,
    KeyNotFound,
    KeyAlreadyRedeemed,
    ServerUnavailable,
    ServerRejected
}

/// <summary>Sesión de una cuenta ya autenticada. No contiene la contraseña ni la key.</summary>
public sealed record AuthSession(
    Guid AccountId,
    string UserName,
    LicensePlan Plan,
    DateTimeOffset ActivatedUtc,
    DateTimeOffset? ExpiresUtc)
{
    public bool IsExpired => ExpiresUtc is { } expires && expires <= DateTimeOffset.UtcNow;

    public int? DaysRemaining => ExpiresUtc is { } expires
        ? Math.Max(0, (int)Math.Ceiling((expires - DateTimeOffset.UtcNow).TotalDays))
        : null;

    public string PlanLabel => Plan.Label();

    public string PlanDescription => Plan.Description();

    public string ExpiryLabel => Plan == LicensePlan.Lifetime
        ? "Sin caducidad"
        : ExpiresUtc is { } expires
            ? $"Caduca el {expires.ToLocalTime():dd/MM/yyyy}"
            : "Caducidad pendiente";

    public string CompactPlan => Plan == LicensePlan.Lifetime
        ? "Lifetime"
        : IsExpired
            ? "Semanal · caducado"
            : DaysRemaining is { } days and <= 1
                ? "Semanal · último día"
                : $"Semanal · {DaysRemaining} d";

    public string Initial => string.IsNullOrWhiteSpace(UserName)
        ? "?"
        : char.ToUpperInvariant(UserName.Trim()[0]).ToString();
}

public sealed record AuthResult(bool Success, AuthSession? Session, string Message, AuthOutcome Outcome)
{
    /// <summary>Contexto del acceso (servidor, sin conexión o ventana graciosa). Null en los fallos.</summary>
    public AccessContext? Access { get; init; }

    /// <summary>Secreto de sesión del servidor. Solo vive en memoria.</summary>
    public string? SessionToken { get; init; }

    /// <summary>Instrucción pendiente para la interfaz: "migrate" pide registrar la key CMZ1 en el servidor.</summary>
    public string? NextAction { get; init; }

    public static AuthResult Ok(AuthSession session) => new(true, session, string.Empty, AuthOutcome.Success);

    public static AuthResult Fail(AuthOutcome outcome, string message) => new(false, null, message, outcome);
}
