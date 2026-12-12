using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace CloudModz.Server.Hosting;

/// <summary>Nombres de partición y políticas del rate limiter.</summary>
public static class RateLimitPartitions
{
    public const string PerIpMinute = "auth-ip-minute";
    public const string PerIpHour = "auth-ip-hour";
    public const string AuthUser = "auth-user:";
    public const string Owner = "owner";
}

public static class RateLimitPolicies
{
    /// <summary>Política de autenticación estándar: IP (minuto y hora) + cuenta (minuto).</summary>
    public const string Auth = "auth";

    /// <summary>Límite genérico para el resto de la API pública.</summary>
    public const string Api = "api";

    /// <summary>Límite del panel del owner (por IP).</summary>
    public const string Owner = "owner";
}

/// <summary>
/// Saltos de proxy en los que se confía para leer <c>X-Forwarded-For</c> (redes en notación CIDR, p. ej.
/// <c>10.0.0.0/8</c>). Vacío por defecto: la IP del cliente es la de la conexión y la cabecera se ignora.
/// </summary>
public sealed class TrustedProxies
{
    private readonly List<(System.Net.IPAddress Network, int Prefix)> _ranges = [];

    public TrustedProxies(IEnumerable<string> cidrs)
    {
        foreach (var cidr in cidrs)
        {
            if (!TryParse(cidr, out var network, out var prefix))
                throw new InvalidOperationException($"Proxy de confianza no válido: '{cidr}'. Usa CIDR, por ejemplo 10.0.0.0/8.");

            _ranges.Add((network, prefix));
        }

        IsEnabled = _ranges.Count > 0;
    }

    public bool IsEnabled { get; }

    public IReadOnlyList<string> Ranges => _ranges.Select(range => $"{range.Network}/{range.Prefix}").ToArray();

    public bool Contains(System.Net.IPAddress address)
    {
        var candidate = Normalize(address);
        if (candidate is null) return false;

        foreach (var (network, prefix) in _ranges)
        {
            if (network.AddressFamily != candidate.AddressFamily) continue;
            var networkBytes = network.GetAddressBytes();
            var candidateBytes = candidate.GetAddressBytes();
            var remaining = prefix;
            var matches = true;
            for (var index = 0; index < networkBytes.Length && remaining > 0; index++)
            {
                var bits = Math.Min(8, remaining);
                var mask = (byte)(0xFF << (8 - bits));
                if ((networkBytes[index] & mask) != (candidateBytes[index] & mask))
                {
                    matches = false;
                    break;
                }

                remaining -= bits;
            }

            if (matches) return true;
        }

        return false;
    }

    /// <summary>IPv4 mapeada en IPv6 (<c>::ffff:a.b.c.d</c>) se reduce a IPv4 para comparar con los rangos.</summary>
    private static System.Net.IPAddress? Normalize(System.Net.IPAddress address) =>
        address.IsIPv4MappedToIPv6 ? address.MapToIPv4() : address;

    private static bool TryParse(string? value, out System.Net.IPAddress network, out int prefix)
    {
        network = System.Net.IPAddress.None;
        prefix = 0;
        if (string.IsNullOrWhiteSpace(value)) return false;

        var parts = value.Trim().Split('/', 2);
        if (!System.Net.IPAddress.TryParse(parts[0], out var parsed)) return false;

        var address = Normalize(parsed);
        if (address is null) return false;

        var maxPrefix = address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? 128 : 32;
        prefix = maxPrefix;
        if (parts.Length == 2 && (!int.TryParse(parts[1], out prefix) || prefix < 0 || prefix > maxPrefix)) return false;

        network = address;
        return true;
    }
}

/// <summary>
/// Limitador de <c>/auth/*</c>: ventana fija por IP por minuto, ventana fija por IP por hora y ventana por
/// cuenta. Para <c>register</c>, <c>login</c> y <c>activate</c> lee el cuerpo (cacheado) y limita también por
/// nombre de usuario normalizado; el cuerpo se rebobina para que el endpoint lo lea después.
/// </summary>
public sealed class AuthRateLimiter
{
    /// <summary>Rutas de credenciales: se limitan también por nombre de usuario.</summary>
    private static readonly HashSet<string> CredentialPaths = new(StringComparer.OrdinalIgnoreCase)
    {
        "/auth/register", "/auth/login", "/auth/activate"
    };

    /// <summary>Todas las rutas de autenticación bajo <c>/api/v1</c> (incluye validate, logout y release-device).</summary>
    public static bool IsRateLimitedPath(PathString path)
    {
        var value = path.Value;
        return value is not null && value.StartsWith("/api/v1/auth/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Ruta relativa a <c>/api/v1</c> para comparar con <see cref="CredentialPaths"/>.</summary>
    internal static string? RelativePath(PathString path)
    {
        var value = path.Value;
        if (value is null) return null;
        return value.StartsWith("/api/v1", StringComparison.OrdinalIgnoreCase) ? value["/api/v1".Length..] : value;
    }

    private static readonly TimeSpan IdleEvictionAge = TimeSpan.FromHours(2);

    // Memoria acotada: si un atacante rota IPs se purgan entradas inactivas en vez de crecer sin límite.
    private const int EvictionThreshold = 20_000;

    private readonly TimeProvider _clock;
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);

    // Una sola cerradura para el diccionario completo: la sección crítica es O(número de ventanas).
    private readonly object _gate = new();

    public AuthRateLimiter(ServerOptions options) : this(options.TimeProvider, options.RateLimit)
    {
    }

    public AuthRateLimiter(TimeProvider clock, RateLimitOptions limits)
    {
        _clock = clock;
        Limits = limits;
    }

    public RateLimitOptions Limits { get; }

    /// <summary>
    /// Todas las ventanas que la petición puede consumir, de forma atómica. Se comprueban las tres antes de
    /// descontar en ninguna: una petición rechazada no gasta cupo de la siguiente ventana cuando las demás
    /// ya están agotadas. Si se rechaza, devuelve el mayor intervalo de espera pendiente.
    /// </summary>
    public async ValueTask<TimeSpan?> AcquireAsync(HttpContext context)
    {
        var ip = await ClientIpAsync(context).ConfigureAwait(false);
        var now = _clock.GetUtcNow();
        if (_windows.Count > EvictionThreshold) EvictIdle(now);

        var windows = new List<(string Key, int PermitLimit, TimeSpan Length)>
        {
            (RateLimitPartitions.PerIpMinute + "|" + ip, Limits.AuthPerIpPerMinute, TimeSpan.FromMinutes(1)),
            (RateLimitPartitions.PerIpHour + "|" + ip, Limits.AuthPerIpPerHour, TimeSpan.FromHours(1))
        };
        if (await TryReadUserNameAsync(context).ConfigureAwait(false) is { } user)
            windows.Add((RateLimitPartitions.AuthUser + user, Limits.AuthPerUserLimit, TimeSpan.FromMinutes(1)));


        return TryAcquireAll(windows, now);
    }

    /// <summary>Comprobación y descuento atómicos sobre todas las ventanas de la petición.</summary>
    private TimeSpan? TryAcquireAll(List<(string Key, int PermitLimit, TimeSpan Length)> windows, DateTimeOffset now)
    {
        // Cerradura única y corta para todas las ventanas: el trabajo dentro es O(3), así que el
        // rendimiento no se resiente y no hay riesgo de abrazos mortales entre peticiones.
        lock (_gate)
        {
            var slots = new Window[windows.Count];
            for (var index = 0; index < slots.Length; index++) slots[index] = _windows.GetOrAdd(windows[index].Key, _ => new Window());

            TimeSpan? blockedFor = null;
            for (var index = 0; index < slots.Length; index++)
            {
                var (_, permitLimit, length) = windows[index];
                var slot = slots[index];
                RollIfExpired(slot, now, length);
                if (slot.Count >= permitLimit)
                {
                    var remaining = length - (now - slot.WindowStart!.Value);
                    if (remaining < TimeSpan.FromSeconds(1)) remaining = TimeSpan.FromSeconds(1);
                    if (blockedFor is null || remaining > blockedFor) blockedFor = remaining;
                }
            }

            if (blockedFor is not null) return blockedFor;
            foreach (var slot in slots)
            {
                slot.Count++;
                slot.LastSeen = now;
                // Guarda de diagnóstico: quién descontó y qué quedó en cada ventana.

            }

            return null;
        }
    }

    private static void RollIfExpired(Window slot, DateTimeOffset now, TimeSpan length)
    {
        if (slot.WindowStart is null || now - slot.WindowStart.Value >= length || slot.WindowLength != length)
        {
            slot.WindowStart = now;
            slot.Count = 0;
            slot.WindowLength = length;
        }
    }

    public async ValueTask<TimeSpan?> AcquireUnusedAsync(HttpContext context)
    {
        var ip = await ClientIpAsync(context).ConfigureAwait(false);
        var now = _clock.GetUtcNow();

        if (_windows.Count > EvictionThreshold) EvictIdle(now);

        if (TryAcquire(RateLimitPartitions.PerIpMinute + "|" + ip, Limits.AuthPerIpPerMinute, TimeSpan.FromMinutes(1), now) is { } retryMinute)
            return retryMinute;

        if (TryAcquire(RateLimitPartitions.PerIpHour + "|" + ip, Limits.AuthPerIpPerHour, TimeSpan.FromHours(1), now) is { } retryHour)
            return retryHour;

        var userName = await TryReadUserNameAsync(context).ConfigureAwait(false);
        return userName is null
            ? null
            : TryAcquire(RateLimitPartitions.AuthUser + userName, Limits.AuthPerUserLimit, TimeSpan.FromMinutes(1), now);
    }

    private TimeSpan? TryAcquire(string key, int permitLimit, TimeSpan window, DateTimeOffset now)
    {
        var slot = _windows.GetOrAdd(key, _ => new Window());

        lock (_gate)
        {
            RollIfExpired(slot, now, window);
            slot.LastSeen = now;
            if (slot.Count < permitLimit)
            {
                slot.Count++;
                return null;
            }

            var remaining = window - (now - slot.WindowStart!.Value);
            return remaining < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : remaining;
        }
    }

    private void EvictIdle(DateTimeOffset now)
    {
        foreach (var entry in _windows)
        {
            if (now - entry.Value.LastSeen > IdleEvictionAge) _windows.TryRemove(entry.Key, out _);
        }
    }

    /// <summary>
    /// IP de origen efectiva. Con un proxy de confianza configurado, la IP del cliente viaja en el prefijo de
    /// <c>X-Forwarded-For</c> que añade el proxy de borde (Render) y el valor firmado/no falsificable es el
    /// último que escribió un salto de confianza. Se usa el más a la derecha que no sea de confianza: los
    /// valores a su izquierda los controla el cliente y leerlos permitiría fabricarse una IP nueva por intento
    /// y saltarse el límite. Sin proxy configurado se usa la IP de la conexión, como siempre.
    /// </summary>
    internal static ValueTask<string> ClientIpAsync(HttpContext context)
    {
        var connection = context.Connection.RemoteIpAddress;
        var direct = connection?.ToString() ?? "sin-ip";
        var trust = context.RequestServices?.GetService<TrustedProxies>();
        if (trust is null || !trust.IsEnabled || connection is null) return ValueTask.FromResult(direct);

        var forwarded = context.Request.Headers["X-Forwarded-For"].ToString();
        if (string.IsNullOrWhiteSpace(forwarded)) return ValueTask.FromResult(direct);

        var chain = forwarded.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        for (var index = chain.Length - 1; index >= 0; index--)
        {
            if (!System.Net.IPAddress.TryParse(chain[index], out var address)) break;
            if (!trust.Contains(address)) return ValueTask.FromResult(address.ToString());
        }

        return ValueTask.FromResult(direct);
    }

    /// <summary>
    /// Lee el nombre de usuario del cuerpo sin consumirlo: buffering con rebobinado y lectura asíncrona
    /// (el servidor de prueba, y Kestrel por defecto en producción, prohíben E/S síncrona).
    /// </summary>
    internal static async ValueTask<string?> TryReadUserNameAsync(HttpContext httpContext)
    {
        if (!HttpMethods.IsPost(httpContext.Request.Method) || RelativePath(httpContext.Request.Path) is not { } relative || !CredentialPaths.Contains(relative))
            return null;

        if (httpContext.Request.ContentLength == 0) return null;

        httpContext.Request.EnableBuffering();
        try
        {
            // Un cuerpo mayor que la ventana se ignora: el userName de credenciales es corto (≤24).
            var buffer = new byte[4096];
            var read = await httpContext.Request.Body.ReadAsync(buffer, httpContext.RequestAborted).ConfigureAwait(false);
            return ExtractUserName(System.Text.Encoding.UTF8.GetString(buffer, 0, read));
        }
        catch (IOException)
        {
            return null;
        }
        finally
        {
            if (httpContext.Request.Body.CanSeek) httpContext.Request.Body.Position = 0;
        }
    }

    /// <summary>Buscación tolerante (sin distinguir mayúsculas) de <c>userName</c> en un JSON de credenciales.</summary>
    internal static string? ExtractUserName(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return null;
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Equals("userName", StringComparison.OrdinalIgnoreCase)
                    && property.Value.ValueKind == JsonValueKind.String)
                {
                    var value = property.Value.GetString();
                    return string.IsNullOrWhiteSpace(value) ? null : value.Trim().ToUpperInvariant();
                }
            }
        }
        catch (JsonException)
        {
            return null;
        }

        return null;
    }

    private sealed class Window
    {
        public DateTimeOffset? WindowStart;
        public TimeSpan WindowLength;
        public int Count;
        public DateTimeOffset LastSeen;
    }
}

/// <summary>Responde 429 con <c>Retry-After</c> y ProblemDetails, sin revelar datos de la cuenta.</summary>
public sealed class RateLimitRejectionMiddleware
{
    private readonly RequestDelegate _next;

    public RateLimitRejectionMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context, AuthRateLimiter limiter)
    {
        // Ruta según el propio Request.Path: en el host de prueba GetEndpoint() puede venir vacío y el
        // limitador no debe depender del enrutado para decidir si protege /auth/*.
        if (!AuthRateLimiter.IsRateLimitedPath(context.Request.Path))
        {
            await _next(context).ConfigureAwait(false);
            return;
        }

        if (await limiter.AcquireAsync(context).ConfigureAwait(false) is { } retryAfter)
        {
            var seconds = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds));
            var response = context.Response;
            response.StatusCode = StatusCodes.Status429TooManyRequests;
            response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
            await response.WriteAsJsonAsync(new
            {
                type = "https://cloudmodz.local/errors/rate-limited",
                title = "Demasiados intentos",
                status = StatusCodes.Status429TooManyRequests,
                detail = "Demasiados intentos. Espera antes de volver a intentarlo.",
                code = "RATE_LIMITED",
                retryAfterSeconds = seconds,
                traceId = context.TraceIdentifier
            }).ConfigureAwait(false);
            return;
        }

        await _next(context).ConfigureAwait(false);
    }
}

/// <summary>Ejecuta el siguiente middleware y añade cabeceras de seguridad a la respuesta.</summary>
public sealed class SecurityHeadersMiddleware
{
    public const string NonceItemKey = "cloudmodz.csp-nonce";

    private readonly RequestDelegate _next;

    public SecurityHeadersMiddleware(RequestDelegate next) => _next = next;

    public async Task InvokeAsync(HttpContext context)
    {
        var nonce = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(16));
        context.Items[NonceItemKey] = nonce;

        var path = context.Request.Path.Value ?? string.Empty;
        var isAdmin = path.StartsWith("/admin", StringComparison.OrdinalIgnoreCase);
        var isApi = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);

        context.Response.OnStarting(() =>
        {
            var headers = context.Response.Headers;
            headers["X-Content-Type-Options"] = "nosniff";
            headers["X-Frame-Options"] = "DENY";
            headers["Referrer-Policy"] = "no-referrer";
            headers["X-Permitted-Cross-Domain-Policies"] = "none";
            headers["Cross-Origin-Opener-Policy"] = "same-origin";
            headers["Cross-Origin-Resource-Policy"] = "same-origin";
            headers["Permissions-Policy"] = "accelerometer=(), camera=(), geolocation=(), gyroscope=(), microphone=(), payment=(), usb=()";

            if (isAdmin)
            {
                headers["Content-Security-Policy"] =
                    "default-src 'none'; " +
                    $"script-src 'nonce-{nonce}'; " +
                    $"style-src 'nonce-{nonce}'; " +
                    "img-src 'self' data:; " +
                    "connect-src 'self'; " +
                    "form-action 'none'; base-uri 'none'; frame-ancestors 'none'";
            }
            else if (isApi)
            {
                headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
                headers["Cache-Control"] = "no-store";
            }
            else
            {
                headers["Content-Security-Policy"] = "default-src 'none'; frame-ancestors 'none'";
            }

            return Task.CompletedTask;
        });

        await _next(context).ConfigureAwait(false);
    }

    /// <summary>Inyecta el nonce de la petición en los marcadores <c>__NONCE__</c> de las plantillas.</summary>
    public static string ApplyNonce(string content, string nonce) => content.Replace("__NONCE__", nonce, StringComparison.Ordinal);
}

/// <summary>Mapea excepciones no controladas a ProblemDetails sin filtrar detalles internos.</summary>
public sealed class ProblemExceptionHandler : Microsoft.AspNetCore.Diagnostics.IExceptionHandler
{
    private readonly ILogger<ProblemExceptionHandler> _logger;

    public ProblemExceptionHandler(ILogger<ProblemExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        _logger.LogError(exception, "Error no controlado en {Method} {Path} (traza {TraceId}).",
            httpContext.Request.Method, httpContext.Request.Path, httpContext.TraceIdentifier);

        if (httpContext.Response.HasStarted) return false;

        httpContext.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await httpContext.Response.WriteAsJsonAsync(new
        {
            type = "https://cloudmodz.local/errors/internal",
            title = "Error interno",
            status = StatusCodes.Status500InternalServerError,
            detail = "El servidor no pudo completar la operación. Inténtalo de nuevo más tarde.",
            code = "INTERNAL_ERROR",
            traceId = httpContext.TraceIdentifier
        }, cancellationToken).ConfigureAwait(false);

        return true;
    }
}

/// <summary>Fuente de actividad propia para correlacionar trazas sin imprimir datos sensibles.</summary>
public static class ServerDiagnostics
{
    public static ActivitySource Source { get; } = new("CloudModz.Server");
}
