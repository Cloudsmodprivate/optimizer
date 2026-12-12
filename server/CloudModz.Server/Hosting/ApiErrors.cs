using System.Globalization;
using System.Text.Json;
using Microsoft.AspNetCore.RateLimiting;

namespace CloudModz.Server.Hosting;

/// <summary>Utilidades compartidas por los endpoints: errores ProblemDetails, IPs y validaciones comunes.</summary>
public static class ApiErrors
{
    public static IResult Problem(HttpContext context, int status, string code, string detail, string title) =>
        Results.Json(new
        {
            type = $"https://cloudmodz.local/errors/{code.ToLowerInvariant().Replace('_', '-')}",
            title,
            status,
            detail,
            code,
            traceId = context.TraceIdentifier
        }, statusCode: status, contentType: "application/problem+json");

    public static IResult BadRequest(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status400BadRequest, code, detail, "Solicitud no válida");

    public static IResult Unauthorized(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status401Unauthorized, code, detail, "No autorizado");

    public static IResult Forbidden(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status403Forbidden, code, detail, "Prohibido");

    public static IResult NotFound(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status404NotFound, code, detail, "No encontrado");

    public static IResult Conflict(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status409Conflict, code, detail, "Conflicto");

    public static IResult Gone(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status410Gone, code, detail, "Recurso no disponible");

    public static IResult ServiceUnavailable(HttpContext context, string code, string detail) =>
        Problem(context, StatusCodes.Status503ServiceUnavailable, code, detail, "Servicio no disponible");
}

/// <summary>Resultado tipado de una operación de servicio, independiente de HTTP.</summary>
public readonly record struct ServiceResult<T>(bool Ok, int Status, string Code, string Detail, T? Value)
{
    public static ServiceResult<T> Success(T value) => new(true, StatusCodes.Status200OK, string.Empty, string.Empty, value);

    public static ServiceResult<T> Fail(int status, string code, string detail) => new(false, status, code, detail, default);

    public static ServiceResult<T> BadRequest(string code, string detail) => Fail(StatusCodes.Status400BadRequest, code, detail);

    public static ServiceResult<T> Unauthorized(string code, string detail) => Fail(StatusCodes.Status401Unauthorized, code, detail);

    public static ServiceResult<T> Forbidden(string code, string detail) => Fail(StatusCodes.Status403Forbidden, code, detail);

    public static ServiceResult<T> NotFound(string code, string detail) => Fail(StatusCodes.Status404NotFound, code, detail);

    public static ServiceResult<T> Conflict(string code, string detail) => Fail(StatusCodes.Status409Conflict, code, detail);

    public static ServiceResult<T> Gone(string code, string detail) => Fail(StatusCodes.Status410Gone, code, detail);

    /// <summary>Convierte el resultado en una respuesta HTTP, usando ProblemDetails cuando falla.</summary>
    public IResult ToHttpResult(HttpContext context) => Ok
        ? Results.Json(Value, contentType: "application/json")
        : ApiErrors.Problem(context, Status, Code, Detail, TitleFor(Status));

    private static string TitleFor(int status) => status switch
    {
        400 => "Solicitud no válida",
        401 => "No autorizado",
        402 => "Pago requerido",
        403 => "Prohibido",
        404 => "No encontrado",
        409 => "Conflicto",
        410 => "Recurso no disponible",
        422 => "Datos no válidos",
        429 => "Demasiados intentos",
        502 => "Error del servicio externo",
        503 => "Servicio no disponible",
        _ => "Error"
    };
}

/// <summary>Formato único de fechas en la base de datos y en las respuestas: ISO-8601 UTC.</summary>
public static class TimeText
{
    public const string Format = "yyyy-MM-dd'T'HH:mm:ss'Z'";

    public static string FormatUtc(DateTimeOffset value) =>
        value.ToUniversalTime().ToString(Format, CultureInfo.InvariantCulture);

    public static string? FormatUtc(DateTimeOffset? value) => value is null ? null : FormatUtc(value.Value);

    public static DateTimeOffset? Parse(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        return DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : null;
    }
}

/// <summary>Normalización de usuarios, IPs y demás entradas de texto.</summary>
public static class TextRules
{
    public const int MinUserNameLength = 3;
    public const int MaxUserNameLength = 24;
    public const int MinPasswordLength = 8;
    public const int MaxPasswordLength = 128;

    /// <summary>Clave de búsqueda sin distinguir mayúsculas ni acentos (misma forma que <c>username_norm</c>).</summary>
    public static string NormalizeUserName(string userName)
    {
        var trimmed = (userName ?? string.Empty).Trim().Normalize(System.Text.NormalizationForm.FormKC);
        return trimmed.ToUpperInvariant();
    }

    public static string? ValidateUserName(string? userName)
    {
        var trimmed = (userName ?? string.Empty).Trim();
        if (trimmed.Length is < MinUserNameLength or > MaxUserNameLength)
            return $"El usuario debe tener entre {MinUserNameLength} y {MaxUserNameLength} caracteres.";
        if (trimmed.Any(c => !char.IsLetterOrDigit(c) && c is not '.' and not '_' and not '-'))
            return "El usuario solo puede contener letras, números, punto, guion o guion bajo.";
        return null;
    }

    public static string? ValidatePassword(string? password)
    {
        if (string.IsNullOrEmpty(password)) return "Escribe una contraseña.";
        if (password.Length < MinPasswordLength) return $"La contraseña debe tener al menos {MinPasswordLength} caracteres.";
        if (password.Length > MaxPasswordLength) return $"La contraseña no puede superar {MaxPasswordLength} caracteres.";
        return null;
    }

    /// <summary>
    /// IP de origen de la conexión. Nunca se lee <c>X-Forwarded-For</c> aquí: una cabecera falsificada
    /// permitiría saltarse el rate limit. Detrás de un proxy se configura <c>CLOUDMODZ_TRUSTED_PROXIES</c> y
    /// <c>ForwardedHeadersMiddleware</c> reescribe <see cref="HttpContext.Connection"/> solo cuando el salto
    /// anterior está en esa lista (ver <c>RateLimiting.ClientIpAsync</c>).
    /// </summary>
    public static string? ClientIp(HttpContext context) => context.Connection.RemoteIpAddress?.ToString();

    public static string MaskIp(string? ip)
    {
        if (string.IsNullOrWhiteSpace(ip)) return "sin-ip";
        var parts = ip.Split('.');
        return parts.Length == 4 ? $"{parts[0]}.{parts[1]}.{parts[2]}.0" : ip;
    }

    public static string? Truncate(this string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null : (value.Length <= max ? value.Trim() : value.Trim()[..max]);

    /// <summary>Fecha actual en ISO-8601 UTC con la misma forma que la base de datos.</summary>
    public static string UtcNow() => TimeText.FormatUtc(DateTimeOffset.UtcNow);

    /// <summary>Hora actual del proceso (para respuestas del cliente: el reloj del servidor es la referencia).</summary>
    public static DateTimeOffset Now => DateTimeOffset.UtcNow;

    public static JsonElement? ParseJsonOrNull(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            return document.RootElement.Clone();
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
