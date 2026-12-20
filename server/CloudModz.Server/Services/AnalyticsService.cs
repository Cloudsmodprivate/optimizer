using System.Globalization;
using System.Text;
using CloudModz.Server.Data;
using CloudModz.Server.Hosting;

namespace CloudModz.Server.Services;

public sealed record NameValue(string Name, int Value);

public sealed record AnalyticsPoint(
    string Bucket,
    string Label,
    int UsersCreated,
    int Logins,
    int FailedLogins,
    int ActiveDevices,
    int LicensesIssued,
    int Revocations,
    int Expirations);

public sealed record AnalyticsTotals(
    int Users,
    int Owners,
    int ActiveStaff,
    int UsersNew,
    int UsersBlocked,
    int UsersSuspended,
    int SessionsActive,
    int Devices,
    int RegistrationsInRange,
    int ActivationsInRange,
    int IncidentsOpen);

public sealed record LicenseAnalytics(
    int Total,
    int Active,
    int Suspended,
    int Revoked,
    int Expired,
    int Available,
    double AverageDurationDays,
    double AverageDevicesPerLicense,
    int ActiveBindings);

public sealed record OptimizationStat(string Id, string Name, string Category, string Status, int Usage, int Success, int Rollbacks, int Errors);

public sealed record AnalyticsSecurity(int FailedLoginsInRange, int LockedAccounts, int OpenIncidents, int CriticalIncidents);

public sealed record AnalyticsOverview(
    string GeneratedUtc,
    string Range,
    string BucketKind,
    string FromUtc,
    string ToUtc,
    IReadOnlyList<AnalyticsPoint> Series,
    AnalyticsTotals Totals,
    LicenseAnalytics Licenses,
    IReadOnlyList<NameValue> Versions,
    IReadOnlyList<NameValue> UpdateStatuses,
    IReadOnlyList<OptimizationStat> Optimizations,
    IReadOnlyList<NameValue> Incidents,
    IReadOnlyList<NameValue> TopEvents,
    AnalyticsSecurity Security,
    object Api);

/// <summary>
/// Analítica avanzada sobre los registros reales de la base (usuarios, licencias, versiones, intentos de
/// acceso, incidentes, optimizaciones y métricas HTTP en memoria). Sin datos simulados.
/// </summary>
public sealed class AnalyticsService
{
    private readonly AnalyticsRepository _analytics;
    private readonly MaintenanceRepository _maintenance;
    private readonly ContentRepository _content;
    private readonly MetricsService _metrics;
    private readonly TimeProvider _clock;

    public AnalyticsService(AnalyticsRepository analytics, MaintenanceRepository maintenance, ContentRepository content,
        MetricsService metrics, TimeProvider clock)
    {
        _analytics = analytics;
        _maintenance = maintenance;
        _content = content;
        _metrics = metrics;
        _clock = clock;
    }

    public async Task<ServiceResult<AnalyticsOverview>> GetAsync(string? range, DateTimeOffset? from, DateTimeOffset? to, CancellationToken ct = default)
    {
        var now = _clock.GetUtcNow();
        var key = (range ?? "7d").Trim().ToLowerInvariant();
        DateTimeOffset fromUtc;
        DateTimeOffset toUtc = to ?? now;
        switch (key)
        {
            case "24h": fromUtc = now.AddHours(-24); break;
            case "7d": fromUtc = now.AddDays(-7); break;
            case "30d": fromUtc = now.AddDays(-30); break;
            case "90d": fromUtc = now.AddDays(-90); break;
            case "12m": fromUtc = now.AddDays(-365); break;
            case "custom":
                if (from is null || to is null)
                    return ServiceResult<AnalyticsOverview>.BadRequest("INVALID_RANGE", "Indica from y to para el intervalo personalizado.");
                fromUtc = from.Value;
                toUtc = to.Value;
                if (toUtc <= fromUtc)
                    return ServiceResult<AnalyticsOverview>.BadRequest("INVALID_RANGE", "La fecha final debe ser posterior a la inicial.");
                if (toUtc - fromUtc > TimeSpan.FromDays(400))
                    return ServiceResult<AnalyticsOverview>.BadRequest("INVALID_RANGE", "El intervalo personalizado no puede superar 400 días.");
                break;
            default:
                return ServiceResult<AnalyticsOverview>.BadRequest("INVALID_RANGE", "range debe ser 24h, 7d, 30d, 90d, 12m o custom.");
        }

        if (toUtc > now.AddMinutes(5)) toUtc = now;
        var span = toUtc - fromUtc;
        var hourly = span <= TimeSpan.FromHours(48);
        var bucketChars = hourly ? 13 : 10;
        var bucketKind = hourly ? "hour" : "day";

        var usersCreated = await _analytics.UsersCreatedAsync(fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var logins = await _analytics.LoginsAsync(fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var failed = await _analytics.FailedLoginsAsync(fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var activeDevices = await _analytics.ActiveDevicesAsync(fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var issued = await _analytics.LicensesIssuedAsync(fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var revoked = await _analytics.EventsByActionAsync(AuditActions.LicenseRevoked, fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var expired = await _analytics.EventsByActionAsync(AuditActions.LicenseExpired, fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);

        var points = new List<AnalyticsPoint>();
        if (hourly)
        {
            var cursor = new DateTimeOffset(fromUtc.UtcDateTime.AddMinutes(-fromUtc.Minute).AddSeconds(-fromUtc.Second), TimeSpan.Zero);
            while (cursor <= toUtc)
            {
                var bucket = cursor.ToString("yyyy-MM-dd'T'HH", CultureInfo.InvariantCulture);
                points.Add(new AnalyticsPoint(bucket, cursor.ToString("dd/MM HH:00", CultureInfo.InvariantCulture),
                    Get(usersCreated, bucket), Get(logins, bucket), Get(failed, bucket), Get(activeDevices, bucket),
                    Get(issued, bucket), Get(revoked, bucket), Get(expired, bucket)));
                cursor = cursor.AddHours(1);
            }
        }
        else
        {
            var cursor = fromUtc.UtcDateTime.Date;
            var last = toUtc.UtcDateTime.Date;
            while (cursor <= last)
            {
                var bucket = cursor.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                points.Add(new AnalyticsPoint(bucket, cursor.ToString("dd/MM", CultureInfo.InvariantCulture),
                    Get(usersCreated, bucket), Get(logins, bucket), Get(failed, bucket), Get(activeDevices, bucket),
                    Get(issued, bucket), Get(revoked, bucket), Get(expired, bucket)));
                cursor = cursor.AddDays(1);
            }
        }

        var stats = await _maintenance.GetStatsAsync(ct).ConfigureAwait(false);
        var counters = await _analytics.RangeCountersAsync(fromUtc, toUtc, ct).ConfigureAwait(false);
        var activeStaff = await _analytics.ActiveStaffAsync(ct).ConfigureAwait(false);
        var available = await _analytics.AvailableLicensesAsync(ct).ConfigureAwait(false);
        var avgDuration = await _analytics.AverageLicenseDurationDaysAsync(ct).ConfigureAwait(false);
        var avgDevices = await _analytics.AverageDevicesPerLicenseAsync(ct).ConfigureAwait(false);
        var locked = await _analytics.LockedAccountsAsync(ct).ConfigureAwait(false);
        var openIncidents = await _content.CountIncidentsAsync("open", ct).ConfigureAwait(false);
        var incidents = await _analytics.IncidentSeverityCountsAsync(ct).ConfigureAwait(false);
        var versions = await _analytics.VersionDistributionAsync(ct).ConfigureAwait(false);
        var updateStatuses = await _analytics.UpdateStatusCountsAsync(fromUtc, toUtc, ct).ConfigureAwait(false);
        var topActions = await _analytics.TopActionsAsync(fromUtc, toUtc, ct).ConfigureAwait(false);

        var (optimizations, _) = await _content.ListOptimizationsAsync(null, null, null, null, 1, 2000, ct).ConfigureAwait(false);
        var optimizationStats = optimizations
            .OrderByDescending(item => item.UsageCount)
            .ThenBy(item => item.Name)
            .Take(400)
            .Select(item => new OptimizationStat(item.Id, item.Name, item.Category, item.Status,
                item.UsageCount, item.SuccessCount, item.RollbackCount, item.ErrorCount))
            .ToList();

        var failedInRange = await _analytics.FailedLoginsAsync(fromUtc, toUtc, bucketChars, ct).ConfigureAwait(false);
        var critical = incidents.Where(item => item.Name == "critical").Sum(item => item.Value);
        var totals = new AnalyticsTotals(stats.Users, stats.Owners, activeStaff, counters.NewUsers, stats.BlockedUsers,
            stats.SuspendedUsers, stats.ActiveSessions, stats.Devices, counters.Registrations,
            counters.KeysActivated, openIncidents);
        var licenseStats = new LicenseAnalytics(stats.Licenses, stats.LicensesActive, stats.LicensesSuspended, stats.LicensesRevoked,
            stats.LicensesExpired, available, Math.Round(avgDuration, 1), Math.Round(avgDevices, 2), stats.ActiveBindings);
        var security = new AnalyticsSecurity(failedInRange.Values.Sum(), locked, openIncidents, critical);

        var overview = new AnalyticsOverview(
            TimeText.FormatUtc(now), key, bucketKind, TimeText.FormatUtc(fromUtc), TimeText.FormatUtc(toUtc),
            points, totals, licenseStats,
            versions.Select(item => new NameValue(item.Name, item.Value)).ToList(),
            updateStatuses.Select(item => new NameValue(item.Key, item.Value)).ToList(),
            optimizationStats,
            incidents.Select(item => new NameValue(item.Name, item.Value)).ToList(),
            topActions.Select(item => new NameValue(item.Action, item.Count)).ToList(),
            security,
            _metrics.Snapshot());
        return ServiceResult<AnalyticsOverview>.Success(overview);
    }

    private static int Get(Dictionary<string, int> map, string key) => map.TryGetValue(key, out var value) ? value : 0;

    public string ToCsv(AnalyticsOverview overview)
    {
        var builder = new StringBuilder();
        void Row(params object?[] values) => builder.AppendLine(string.Join(",", values.Select(EscapeCsv)));
        Row("seccion", "clave", "valor");
        Row("meta", "generado_utc", overview.GeneratedUtc);
        Row("meta", "rango", overview.Range);
        Row("meta", "desde_utc", overview.FromUtc);
        Row("meta", "hasta_utc", overview.ToUtc);

        Row("totales", "usuarios", overview.Totals.Users);
        Row("totales", "owners", overview.Totals.Owners);
        Row("totales", "staff_activo", overview.Totals.ActiveStaff);
        Row("totales", "usuarios_nuevos_rango", overview.Totals.UsersNew);
        Row("totales", "usuarios_bloqueados", overview.Totals.UsersBlocked);
        Row("totales", "usuarios_suspendidos", overview.Totals.UsersSuspended);
        Row("totales", "sesiones_activas", overview.Totals.SessionsActive);
        Row("totales", "dispositivos", overview.Totals.Devices);
        Row("totales", "registros_rango", overview.Totals.RegistrationsInRange);
        Row("totales", "activaciones_rango", overview.Totals.ActivationsInRange);
        Row("totales", "incidentes_abiertos", overview.Totals.IncidentsOpen);

        Row("licencias", "total", overview.Licenses.Total);
        Row("licencias", "activas", overview.Licenses.Active);
        Row("licencias", "suspendidas", overview.Licenses.Suspended);
        Row("licencias", "revocadas", overview.Licenses.Revoked);
        Row("licencias", "expiradas", overview.Licenses.Expired);
        Row("licencias", "disponibles", overview.Licenses.Available);
        Row("licencias", "duracion_media_dias", overview.Licenses.AverageDurationDays.ToString(CultureInfo.InvariantCulture));
        Row("licencias", "dispositivos_por_licencia", overview.Licenses.AverageDevicesPerLicense.ToString(CultureInfo.InvariantCulture));

        Row("serie", "bucket", "etiqueta", "usuarios_nuevos", "logins", "logins_fallidos", "dispositivos_activos",
            "licencias_emitidas", "revocaciones", "expiraciones");
        foreach (var point in overview.Series)
            Row("serie", point.Bucket, point.Label, point.UsersCreated, point.Logins, point.FailedLogins,
                point.ActiveDevices, point.LicensesIssued, point.Revocations, point.Expirations);

        Row("versiones", "version", "dispositivos");
        foreach (var item in overview.Versions) Row("versiones", item.Name, item.Value);
        Row("actualizaciones", "estado", "cantidad");
        foreach (var item in overview.UpdateStatuses) Row("actualizaciones", item.Name, item.Value);
        Row("optimizaciones", "id", "nombre", "categoria", "estado", "usos", "exitos", "reversiones", "errores");
        foreach (var item in overview.Optimizations)
            Row("optimizaciones", item.Id, item.Name, item.Category, item.Status, item.Usage, item.Success, item.Rollbacks, item.Errors);
        Row("incidentes", "severidad", "cantidad");
        foreach (var item in overview.Incidents) Row("incidentes", item.Name, item.Value);
        Row("seguridad", "logins_fallidos_rango", overview.Security.FailedLoginsInRange);
        Row("seguridad", "cuentas_bloqueadas", overview.Security.LockedAccounts);
        Row("seguridad", "incidentes_abiertos", overview.Security.OpenIncidents);
        Row("seguridad", "incidentes_criticos", overview.Security.CriticalIncidents);
        return builder.ToString();
    }

    private static string EscapeCsv(object? value)
    {
        var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
        return text.Contains(',') || text.Contains('"') || text.Contains('\n')
            ? "\"" + text.Replace("\"", "\"\"").Replace("\r", " ") + "\""
            : text;
    }
}
