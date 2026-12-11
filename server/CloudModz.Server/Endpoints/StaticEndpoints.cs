using System.Collections.Concurrent;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;

namespace CloudModz.Server.Endpoints;

/// <summary>
/// Sirve el panel del owner desde <c>wwwroot/admin</c>. El HTML y el CSS se emiten con un nonce CSP por
/// petición (marcador <c>__NONCE__</c>), de modo que la política <c>script-src 'nonce-…'</c> no necesita
/// <c>'unsafe-inline'</c>. Los estáticos no-HTML los sirve <c>UseStaticFiles</c>.
/// </summary>
public static class StaticEndpoints
{
    private static readonly ConcurrentDictionary<string, (string Body, long Length)> TemplateCache = new(StringComparer.Ordinal);

    public static void MapStaticEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/", (HttpContext context) =>
        {
            context.Response.Headers.Location = "/admin/";
            return Results.Redirect("/admin/");
        }).AllowAnonymous().RequireRateLimiting(RateLimitPolicies.Api);

        // `/admin/` cubre también `/admin`: no se declaran ambas rutas o el enrutador las considera
        // ambiguas para la misma petición.
        app.MapGet("/admin/", (HttpContext context, IWebHostEnvironment env) =>
            ServeTemplate(context, env, "admin/index.html", "text/html; charset=utf-8"));

        app.MapGet("/admin/styles.css", (HttpContext context, IWebHostEnvironment env) =>
            ServeTemplate(context, env, "admin/styles.css", "text/css; charset=utf-8"));

        app.MapGet("/admin/app.js", (HttpContext context, IWebHostEnvironment env) =>
            ServeTemplate(context, env, "admin/app.js", "text/javascript; charset=utf-8"));

        app.MapGet("/api/v1/health", (HttpContext context, ServerOptions options) => Results.Json(new
        {
            ok = true,
            version = ServerOptions.ServerVersion,
            serverTimeUtc = TimeText.FormatUtc(options.TimeProvider.GetUtcNow()),
            database = "sqlite",
            environment = options.EnvironmentName
        }));

        // Alias sin prefijo para clientes antiguos y para el panel.
        app.MapGet("/health", (HttpContext context, ServerOptions options) => Results.Json(new
        {
            ok = true,
            version = ServerOptions.ServerVersion,
            serverTimeUtc = TimeText.FormatUtc(options.TimeProvider.GetUtcNow())
        }));
    }

    private static IResult Redirect(string target) => Results.Redirect(target);

    private static IResult ServeTemplate(HttpContext context, IWebHostEnvironment environment, string relativePath, string contentType)
    {
        var path = Path.Combine(environment.ContentRootPath, "wwwroot", relativePath.Replace('/', Path.DirectorySeparatorChar));
        if (!File.Exists(path)) return Results.NotFound();

        var stamp = File.GetLastWriteTimeUtc(path).Ticks;
        var entry = TemplateCache.GetOrAdd(path + "@" + stamp, _ => (File.ReadAllText(path), stamp));
        var nonce = context.Items[SecurityHeadersMiddleware.NonceItemKey] as string ?? string.Empty;
        var body = SecurityHeadersMiddleware.ApplyNonce(entry.Body, nonce);

        context.Response.Headers.CacheControl = "no-store";
        return Results.Content(body, contentType);
    }
}
