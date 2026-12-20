using System.Text.Json;
using System.Text.Json.Serialization;

namespace CloudModz.Licensing;

/// <summary>Canal de licencia que el servidor concede al usuario.</summary>
public enum ServerLicensePlan
{
    Lifetime,
    Weekly,
    Unknown
}

public sealed record LicenseUser(string Id, string UserName);

/// <summary>Sesión emitida por el servidor. El token viaja en cada petición autenticada.</summary>
public sealed record LicenseSession(string Token, DateTimeOffset? ExpiresUtc, LicenseUser User)
{
    public bool IsExpired => ExpiresUtc is { } expires && expires <= DateTimeOffset.UtcNow;
}

public sealed record LicenseActivation(
    string UserName,
    ServerLicensePlan Plan,
    string? KeyId,
    DateTimeOffset ActivatedUtc,
    DateTimeOffset? ExpiresUtc,
    string? Status);

public sealed record PolicySnapshot(
    string? MinimumVersion,
    string? LatestVersion,
    bool UpdateRequired,
    bool BetaAllowed,
    string? Message);

public sealed record LicenseValidationResult(
    bool Valid,
    PolicySnapshot? Policy,
    string? Code,
    string? Reason,
    bool ShouldReRegister,
    IReadOnlyList<ServerNotification>? Notifications = null);

/// <summary>Aviso activo que el servidor entrega junto a la validación de la licencia.</summary>
public sealed record ServerNotification(
    string Id,
    string Title,
    string Body,
    string Priority,
    DateTimeOffset? PublishUtc,
    DateTimeOffset? ExpiresUtc);

/// <summary>Catálogo de optimizaciones deshabilitadas por el servidor para este cliente.</summary>
public sealed record ClientOptimizationPolicy(
    IReadOnlyList<string> DisabledIds,
    IReadOnlyList<ServerOptimizationInfo> Optimizations,
    string? ErrorCode)
{
    public static readonly ClientOptimizationPolicy Empty = new([], [], null);

    public bool IsDisabled(string id) =>
        DisabledIds.Any(item => string.Equals(item, id, StringComparison.OrdinalIgnoreCase));
}

public sealed record ServerOptimizationInfo(
    string Id,
    string Name,
    string Status,
    string Risk,
    string Category);

public enum ActivationFailure
{
    None,
    Duplicate,
    AlreadyRedeemed,
    Revoked,
    Expired,
    BoundToAnotherUser,
    NotFound,
    ServerError
}

public sealed record LicenseActivationResult(bool Success, ActivationFailure Failure, string Message, LicenseActivation? License)
{
    public static LicenseActivationResult Ok(LicenseActivation license) => new(true, ActivationFailure.None, string.Empty, license);

    public static LicenseActivationResult Fail(ActivationFailure failure, string message) => new(false, failure, message, null);
}

/// <summary>
/// Contrato con la API de licencias del servidor. Los dobles de prueba implementan esta interfaz;
/// <see cref="HttpLicenseApiClient"/> es la implementación real sobre HTTP.
/// </summary>
public interface ILicenseApiClient
{
    bool IsConfigured { get; }

    Task<AuthResponse> RegisterAsync(string userName, string password, string licenseKey, string machineId, CancellationToken cancellationToken);

    Task<AuthResponse> LoginAsync(string userName, string password, string machineId, CancellationToken cancellationToken);

    Task<LicenseActivationResult> ActivateAsync(string? sessionToken, string licenseKey, string machineId, CancellationToken cancellationToken);

    Task<LicenseValidationResult> ValidateAsync(string? sessionToken, string machineId, CancellationToken cancellationToken);

    Task<AuthResponse> LogoutAsync(string? sessionToken, string machineId, CancellationToken cancellationToken);

    /// <summary>Descarga las optimizaciones deshabilitadas y el catálogo activo del servidor.</summary>
    Task<ClientOptimizationPolicy> GetOptimizationsAsync(string? sessionToken, CancellationToken cancellationToken) =>
        Task.FromResult(ClientOptimizationPolicy.Empty);

    /// <summary>Registra el resultado real de aplicar, fallar o revertir una optimización.</summary>
    Task<bool> ReportOptimizationUsageAsync(string? sessionToken, string id, string outcome, CancellationToken cancellationToken) =>
        Task.FromResult(false);
}

public sealed record AuthResponse(bool Success, LicenseSession? Session, string Message, string ErrorCode)
{
    public static AuthResponse Ok(LicenseSession session) => new(true, session, string.Empty, string.Empty);

    public static AuthResponse Fail(string errorCode, string message) => new(false, null, message, errorCode);
}

/// <summary>Normalización de las respuestas del servidor; tolera la forma plana y la anidada.</summary>
public static class LicenseDtos
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        NumberHandling = JsonNumberHandling.AllowReadingFromString | JsonNumberHandling.WriteAsString
    };

    public static AuthResponse ToAuthResponse(LicenseResponseDto dto, string fallbackUser)
    {
        var token = dto.Session?.Token ?? dto.Session?.AccessToken ?? dto.Token;
        var code = dto.Code ?? dto.ErrorCode ?? dto.Error;
        var user = dto.Session?.User ?? dto.User;
        var userName = user?.UserName ?? dto.License?.UserName ?? fallbackUser;

        if (string.IsNullOrWhiteSpace(token))
        {
            return AuthResponse.Fail(code ?? "invalid_response", dto.Message ?? dto.Detail ?? "El servidor no devolvió una sesión válida.");
        }

        var session = new LicenseSession(token, dto.Session?.ExpiresUtc, new LicenseUser(user?.Id ?? userName, userName));
        return AuthResponse.Ok(session);
    }

    public static LicenseActivation ToActivation(LicenseResponseDto dto, string fallbackUser)
    {
        var license = dto.License;
        return new LicenseActivation(
            license?.UserName ?? dto.User?.UserName ?? fallbackUser,
            MapPlan(license?.Plan ?? dto.Plan),
            license?.KeyId ?? license?.Id,
            license?.ActivatedUtc ?? dto.ActivatedUtc ?? DateTimeOffset.UtcNow,
            license?.ExpiresUtc ?? dto.ExpiresUtc,
            license?.Status);
    }

    public static ActivationFailure MapFailure(string? code, string? reason, out string message)
    {
        var effective = (code ?? reason ?? string.Empty).Trim().ToUpperInvariant();
        message = string.Empty;

        return effective switch
        {
            "" => ActivationFailure.None,
            "KEY_DUPLICATE" or "LICENSE_KEY_IN_USE" or "KEY_IN_USE" or "DUPLICATE_KEY" or "KEY_ALREADY_LINKED" =>
                ActivationFailure.Duplicate,
            "KEY_REVOKED" or "LICENSE_REVOKED" or "REVOKED" => ActivationFailure.Revoked,
            "KEY_EXPIRED" or "LICENSE_EXPIRED" or "EXPIRED" => ActivationFailure.Expired,
            "KEY_BOUND_TO_USER" or "LICENSE_BOUND_TO_ANOTHER_USER" or "BOUND_TO_OTHER_USER" or "OTHER_USER" =>
                ActivationFailure.BoundToAnotherUser,
            "KEY_ALREADY_REDEEMED" or "ALREADY_ACTIVATED" or "REDEEMED" => ActivationFailure.AlreadyRedeemed,
            "KEY_NOT_FOUND" or "LICENSE_NOT_FOUND" or "UNKNOWN_KEY" => ActivationFailure.NotFound,
            "VERSION_BLOCKED" => ActivationFailure.None,
            _ => ActivationFailure.ServerError
        };
    }

    public static string DefaultFailureMessage(ActivationFailure failure) => failure switch
    {
        ActivationFailure.Duplicate => "Esta key ya está vinculada a otra cuenta. Cada key solo se puede usar una vez.",
        ActivationFailure.AlreadyRedeemed => "Esta key ya se ha canjeado en otra cuenta o dispositivo.",
        ActivationFailure.Revoked => "El servidor indica que esta key está revocada. Contacta con soporte.",
        ActivationFailure.Expired => "Esta key ha caducado. Introduce una key nueva.",
        ActivationFailure.BoundToAnotherUser => "Esta key está ligada a otro usuario.",
        ActivationFailure.NotFound => "La key no existe en el servidor. Revisa que esté copiada completa.",
        _ => "El servidor rechazó la operación."
    };

    public static ServerLicensePlan MapPlan(string? plan) => (plan ?? string.Empty).Trim().ToUpperInvariant() switch
    {
        "LIFETIME" or "1" or "PERMANENT" or "PERMANENTE" => ServerLicensePlan.Lifetime,
        "WEEKLY" or "2" or "7D" or "WEEK" or "SEMANAL" => ServerLicensePlan.Weekly,
        _ => ServerLicensePlan.Unknown
    };

    public static PolicySnapshot? ToPolicy(LicenseResponseDto dto)
    {
        var policy = dto.Policy ?? dto.VersionPolicy;
        var minimum = policy?.MinimumVersion ?? policy?.MinVersion ?? dto.MinimumVersion;
        var latest = policy?.LatestVersion ?? dto.LatestVersion;
        var required = policy?.UpdateRequired ?? policy?.Required ?? dto.UpdateRequired;
        var message = policy?.Message;

        if (minimum is null && latest is null && required is null && message is null) return null;

        return new PolicySnapshot(minimum, latest, required == true, policy?.BetaAllowed == true, message);
    }

    public static IReadOnlyList<ServerNotification> ToNotifications(LicenseResponseDto dto)
    {
        if (dto.Notifications is not { Count: > 0 } items) return [];

        var result = new List<ServerNotification>(Math.Min(items.Count, 50));
        foreach (var item in items.Take(50))
        {
            if (string.IsNullOrWhiteSpace(item.Id) || string.IsNullOrWhiteSpace(item.Title)) continue;
            result.Add(new ServerNotification(
                item.Id.Trim(),
                item.Title.Trim(),
                (item.Body ?? string.Empty).Trim(),
                string.IsNullOrWhiteSpace(item.Priority) ? "normal" : item.Priority.Trim().ToLowerInvariant(),
                item.PublishUtc,
                item.ExpiresUtc));
        }

        return result;
    }
}
