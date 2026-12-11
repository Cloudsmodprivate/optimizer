namespace CloudModz.Infrastructure.Licensing;

/// <summary>Planes disponibles para una key de activación.</summary>
public enum LicensePlan
{
    Lifetime = 1,
    Weekly = 2
}

public static class LicensePlanLabels
{
    public static string Label(this LicensePlan plan) => plan switch
    {
        LicensePlan.Lifetime => "Lifetime",
        LicensePlan.Weekly => "Semanal",
        _ => "Desconocido"
    };

    public static string Description(this LicensePlan plan) => plan switch
    {
        LicensePlan.Lifetime => "Acceso permanente, sin caducidad.",
        LicensePlan.Weekly => "Acceso durante 7 días desde la activación.",
        _ => "Plan no reconocido."
    };

    public static int DurationDays(this LicensePlan plan) => plan == LicensePlan.Weekly ? 7 : 0;
}