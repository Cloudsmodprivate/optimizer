using System.Text.Json.Serialization;

namespace CloudModz.Licensing;

/// <summary>Asunto tal como lo devuelve el servidor (orden de campos y claves desconocidas tolerados).</summary>
public sealed class LicenseSubjectDto
{
    [JsonPropertyName("keyId")]
    public string? KeyId { get; set; }

    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("plan")]
    public string? Plan { get; set; }

    [JsonPropertyName("activatedUtc")]
    public DateTimeOffset? ActivatedUtc { get; set; }

    [JsonPropertyName("expiresUtc")]
    public DateTimeOffset? ExpiresUtc { get; set; }

    [JsonPropertyName("userName")]
    public string? UserName { get; set; }

    [JsonPropertyName("deviceId")]
    public string? DeviceId { get; set; }

    [JsonPropertyName("status")]
    public string? Status { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

public sealed class LicenseUserDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("userName")]
    public string? UserName { get; set; }

    [JsonPropertyName("email")]
    public string? Email { get; set; }

    [JsonPropertyName("plan")]
    public string? Plan { get; set; }

    [JsonPropertyName("createdUtc")]
    public DateTimeOffset? CreatedUtc { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

public sealed class LicenseSessionDto
{
    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("accessToken")]
    public string? AccessToken { get; set; }

    [JsonPropertyName("refreshToken")]
    public string? RefreshToken { get; set; }

    [JsonPropertyName("expiresUtc")]
    public DateTimeOffset? ExpiresUtc { get; set; }

    [JsonPropertyName("user")]
    public LicenseUserDto? User { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Política de versiones que el servidor entrega con la sesión.</summary>
public sealed class UpdatePolicyDto
{
    [JsonPropertyName("minimumVersion")]
    public string? MinimumVersion { get; set; }

    [JsonPropertyName("minVersion")]
    public string? MinVersion { get; set; }

    [JsonPropertyName("latestVersion")]
    public string? LatestVersion { get; set; }

    [JsonPropertyName("updateRequired")]
    public bool? UpdateRequired { get; set; }

    [JsonPropertyName("required")]
    public bool? Required { get; set; }

    [JsonPropertyName("betaAllowed")]
    public bool? BetaAllowed { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Respuesta común de registro, login, activación y validación.</summary>
public sealed class LicenseResponseDto
{
    [JsonPropertyName("code")]
    public string? Code { get; set; }

    [JsonPropertyName("error")]
    public string? Error { get; set; }

    [JsonPropertyName("errorCode")]
    public string? ErrorCode { get; set; }

    [JsonPropertyName("message")]
    public string? Message { get; set; }

    [JsonPropertyName("detail")]
    public string? Detail { get; set; }

    [JsonPropertyName("session")]
    public LicenseSessionDto? Session { get; set; }

    [JsonPropertyName("token")]
    public string? Token { get; set; }

    [JsonPropertyName("user")]
    public LicenseUserDto? User { get; set; }

    [JsonPropertyName("license")]
    public LicenseSubjectDto? License { get; set; }

    [JsonPropertyName("plan")]
    public string? Plan { get; set; }

    [JsonPropertyName("activatedUtc")]
    public DateTimeOffset? ActivatedUtc { get; set; }

    [JsonPropertyName("expiresUtc")]
    public DateTimeOffset? ExpiresUtc { get; set; }

    [JsonPropertyName("valid")]
    public bool? Valid { get; set; }

    [JsonPropertyName("reason")]
    public string? Reason { get; set; }

    [JsonPropertyName("updateRequired")]
    public bool? UpdateRequired { get; set; }

    [JsonPropertyName("minimumVersion")]
    public string? MinimumVersion { get; set; }

    [JsonPropertyName("latestVersion")]
    public string? LatestVersion { get; set; }

    [JsonPropertyName("policy")]
    public UpdatePolicyDto? Policy { get; set; }

    [JsonPropertyName("versionPolicy")]
    public UpdatePolicyDto? VersionPolicy { get; set; }

    [JsonPropertyName("notifications")]
    public List<ServerNotificationDto>? Notifications { get; set; }

    [JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Extra { get; set; }
}

/// <summary>Notificación activa dirigida al usuario por el panel de administración.</summary>
public sealed class ServerNotificationDto
{
    [JsonPropertyName("id")]
    public string? Id { get; set; }

    [JsonPropertyName("title")]
    public string? Title { get; set; }

    [JsonPropertyName("body")]
    public string? Body { get; set; }

    [JsonPropertyName("priority")]
    public string? Priority { get; set; }

    [JsonPropertyName("publishUtc")]
    public DateTimeOffset? PublishUtc { get; set; }

    [JsonPropertyName("expiresUtc")]
    public DateTimeOffset? ExpiresUtc { get; set; }
}
