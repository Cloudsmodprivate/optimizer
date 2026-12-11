namespace CloudModz.Infrastructure.Licensing;

/// <summary>Contenido firmado de una key. El identificador evita reutilizarla en otra cuenta.</summary>
public sealed record LicenseKeyPayload(
    byte Version,
    LicensePlan Plan,
    string KeyId,
    DateTimeOffset IssuedAtUtc,
    int DurationDays)
{
    public DateTimeOffset? ExpiryFrom(DateTimeOffset activationUtc) =>
        Plan == LicensePlan.Weekly ? activationUtc.AddDays(DurationDays) : null;
}
