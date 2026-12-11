namespace CloudModz.Licensing;

/// <summary>Servidor de licencias configurado o ausencia del mismo.</summary>
public sealed record LicenseServerOptions(string? BaseUrl, TimeSpan GracePeriod, TimeSpan RequestTimeout)
{
    /// <summary>En desarrollo el servidor escucha en este puerto; en producción se sustituye al publicar.</summary>
    public const string DefaultBaseUrl = "http://localhost:5080";

    public static LicenseServerOptions Default { get; } = new(DefaultBaseUrl, TimeSpan.FromHours(72), TimeSpan.FromSeconds(8));

    public static LicenseServerOptions Disabled(TimeSpan? grace = null)
        => new(null, grace ?? TimeSpan.FromHours(72), TimeSpan.FromSeconds(8));

    public bool IsConfigured => IsValidBaseUrl(BaseUrl);

    public Uri? Base => IsConfigured ? new Uri(BaseUrl!.Trim().TrimEnd('/') + "/") : null;

    public static bool IsValidBaseUrl(string? value)
        => Uri.TryCreate((value ?? string.Empty).Trim(), UriKind.Absolute, out var uri)
           && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp);
}

/// <summary>
/// Resultado tipado de una llamada a la API de licencias. <see cref="Unreachable"/> es el único
/// código que habilita el modo sin conexión; el resto son decisiones del servidor.
/// </summary>
public sealed record LicenseApiResult<T>(
    bool Success,
    T? Value,
    string ErrorCode,
    string Message,
    int? StatusCode = null,
    IReadOnlyDictionary<string, string>? Fields = null)
{
    public const string Unreachable = "server_unreachable";

    public static LicenseApiResult<T> Ok(T value) => new(true, value, string.Empty, string.Empty);

    public static LicenseApiResult<T> Fail(string code, string message, int? statusCode = null, IReadOnlyDictionary<string, string>? fields = null)
        => new(false, default, code, message, statusCode, fields);

    public bool IsUnreachable => !Success && ErrorCode == Unreachable;
}
