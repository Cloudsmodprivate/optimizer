using System.Globalization;
using System.Threading.RateLimiting;
using CloudModz.Server.Data;
using CloudModz.Server.Endpoints;
using CloudModz.Server.Hosting;
using CloudModz.Server.Services;
using Microsoft.AspNetCore.RateLimiting;

namespace CloudModz.Server;

/// <summary>Arranque de la API: configuración, servicios, base de datos, middleware y endpoints.</summary>
public sealed class Startup
{
    private readonly IConfiguration _configuration;

    public Startup(IConfiguration configuration) => _configuration = configuration;

    public void ConfigureServices(IServiceCollection services)
    {
        var options = ServerOptions.Load(_configuration);
        services.AddSingleton(options);
        services.AddSingleton(options.TimeProvider);

        // Proxy de borde (Render y similares): solo estas redes pueden reescribir la IP de origen. Sin la
        // lista activa, X-Forwarded-For se ignora y se usa la IP de la conexión.
        if (options.TrustedProxies.Count > 0)
        {
            var proxies = new TrustedProxies(options.TrustedProxies);
            services.Configure<Microsoft.AspNetCore.Builder.ForwardedHeadersOptions>(forwarded =>
            {
                forwarded.ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                                             | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto;
                forwarded.KnownProxies.Clear();
                forwarded.KnownIPNetworks.Clear();
                foreach (var cidr in options.TrustedProxies)
                {
                    var parts = cidr.Split('/', 2);
                    var network = System.Net.IPAddress.Parse(parts[0]);
                    var prefix = int.Parse(parts[1], System.Globalization.CultureInfo.InvariantCulture);
                    forwarded.KnownIPNetworks.Add(new System.Net.IPNetwork(network, prefix));
                }

                // Un solo salto: el proxy de borde añade la IP real al final; no se aceptan cadenas previas.
                forwarded.ForwardLimit = 1;
            });
        }

        services.AddSingleton(new SqliteConnectionFactory(options.DatabasePath));
        services.AddSingleton<LicenseStore>();

        services.AddSingleton<LicenseRepository>();
        services.AddSingleton<UserRepository>();
        services.AddSingleton<AuditRepository>();
        services.AddSingleton<DeviceRepository>();
        services.AddSingleton<UpdateRepository>();
        services.AddSingleton<MaintenanceRepository>();
        services.AddSingleton<ControlCenterRepository>();
        services.AddSingleton<ContentRepository>();
        services.AddSingleton<AnalyticsRepository>();

        services.AddSingleton<KeyFormatService>();
        services.AddSingleton<PasswordHasher>();
        services.AddSingleton<LoginThrottle>();
        services.AddSingleton<IssuedKeyCache>();
        services.AddSingleton<SessionService>();
        services.AddSingleton<LicenseService>();
        services.AddSingleton<UserService>();
        services.AddSingleton<UpdatePolicyService>();
        services.AddSingleton<OwnerAuthService>();
        services.AddSingleton<GitHubService>();
        services.AddSingleton<TotpService>();
        services.AddSingleton<SystemStateService>();
        services.AddSingleton<AdminAccessService>();
        services.AddSingleton<MetricsService>();
        services.AddSingleton<AnalyticsService>();
        services.AddSingleton<SeedService>();
        services.AddSingleton<BackupService>();
        services.AddSingleton<ClientApi>();
        services.AddSingleton<DownloadTokenService>();
        services.AddSingleton(new AuthRateLimiter(options));
        services.AddSingleton(new TrustedProxies(options.TrustedProxies));

        services.AddExceptionHandler<ProblemExceptionHandler>();
        services.AddProblemDetails();

        services.ConfigureHttpJsonOptions(json =>
        {
            json.SerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
            json.SerializerOptions.PropertyNameCaseInsensitive = true;
        });

        services.AddRateLimiter(rateLimiter =>
        {
            var limits = options.RateLimit;
            rateLimiter.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            rateLimiter.OnRejected = (context, _) =>
            {
                var retryAfter = context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var value) ? value : TimeSpan.FromMinutes(1);
                context.HttpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    .ToString(CultureInfo.InvariantCulture);
                return ValueTask.CompletedTask;
            };

            // /auth/* no declara politica global en este limitador: AuthRateLimiter (RateLimitRejectionMiddleware)
            // aplica las ventanas por IP (minuto y hora) y por cuenta, y es el unico que responde 429 con RATE_LIMITED.
            rateLimiter.AddPolicy<string>(RateLimitPolicies.Auth, _ => RateLimitPartition.GetNoLimiter(RateLimitPolicies.Auth));

            rateLimiter.AddPolicy<string>(RateLimitPolicies.Api, _ =>
                RateLimitPartition.GetFixedWindowLimiter("api", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.ApiPerIpPerMinute,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));

            rateLimiter.AddPolicy<string>(RateLimitPolicies.Owner, _ =>
                RateLimitPartition.GetFixedWindowLimiter("owner", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limits.OwnerLimit,
                    Window = TimeSpan.FromMinutes(1),
                    QueueLimit = 0,
                    AutoReplenishment = true
                }));
        });
    }

    public void Configure(IApplicationBuilder app, IWebHostEnvironment environment, ServerOptions options)
    {
        using (var scope = app.ApplicationServices.CreateScope())
        {
            var store = scope.ServiceProvider.GetRequiredService<LicenseStore>();
            store.InitializeAsync().GetAwaiter().GetResult();
            scope.ServiceProvider.GetRequiredService<SeedService>().EnsureOwnerAsync(environment).GetAwaiter().GetResult();
        }

        // Debe ir antes que cualquier middleware que lea la IP o el esquema: reescribe Connection.RemoteIpAddress
        // y Request.Scheme solo cuando el salto anterior está en CLOUDMODZ_TRUSTED_PROXIES.
        if (options.TrustedProxies.Count > 0)
            app.UseForwardedHeaders();

        if (options.HttpsRedirection)
            app.UseHttpsRedirection();

        app.UseExceptionHandler();
        app.UseMiddleware<RequestMetricsMiddleware>();
        app.UseMiddleware<SecurityHeadersMiddleware>();
        // Ventana por IP (minuto y hora) y por cuenta de /api/v1/auth/*, con 429, Retry-After y code = RATE_LIMITED.
        app.UseMiddleware<RateLimitRejectionMiddleware>();
        app.UseRateLimiter();

        // CORS cerrado a propósito: no se llama a UseCors. El panel se sirve desde el mismo origen.
        app.UseStaticFiles(new StaticFileOptions
        {
            OnPrepareResponse = context =>
            {
                context.Context.Response.Headers["X-Content-Type-Options"] = "nosniff";
            }
        });

        app.UseRouting();
        app.UseEndpoints(endpoints =>
        {
            endpoints.MapStaticEndpoints();
            endpoints.MapClientEndpoints();
            endpoints.MapLicenseEndpoints();
            endpoints.MapOwnerEndpoints();
            endpoints.MapControlCenterEndpoints();
        });
    }
}
