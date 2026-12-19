namespace CloudModz.Licensing;

/// <summary>Servidor de licencias configurado o ausencia del mismo.</summary>
public sealed record LicenseServerOptions(string? BaseUrl, TimeSpan GracePeriod, TimeSpan RequestTimeout)
{
    /// <summary>Servidor de producción: el que trae el ejecutable publicado.</summary>
    public const string ProductionBaseUrl = "https://cloudmodz-server.onrender.com";

    /// <summary>Servidor local del proyecto: solo cuando la app se ejecuta desde el SDK.</summary>
    public const string DevelopmentBaseUrl = "http://localhost:5080";

    /// <summary>
    /// Servidor por defecto según cómo se ejecutó el binario. Publicado (un solo archivo, sin
    /// <c>.deps.json</c> junto al ejecutable) usa producción; desde el SDK usa el servidor local.
    /// </summary>
    public static string DefaultBaseUrl { get; } = IsPublished ? ProductionBaseUrl : DevelopmentBaseUrl;

    /// <summary>Verdadero si el ensamblado se ejecuta desde un ejecutable publicado y no desde bin/.</summary>
    public static bool IsPublished { get; } = ResolveIsPublished();

    public static LicenseServerOptions Default { get; } = new(DefaultBaseUrl, TimeSpan.FromHours(72), TimeSpan.FromSeconds(8));

    private static bool ResolveIsPublished()
    {
        try
        {
            var location = typeof(LicenseServerOptions).Assembly.Location;
            if (string.IsNullOrEmpty(location))
                return true; // incrustado en un ensamblado único: es una publicación.

            var directory = System.IO.Path.GetDirectoryName(location);
            var assemblyName = System.IO.Path.GetFileNameWithoutExtension(location);
            return directory is not null && !System.IO.File.Exists(System.IO.Path.Combine(directory, assemblyName + ".deps.json"));
        }
        catch (Exception)
        {
            return true;
        }
    }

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
