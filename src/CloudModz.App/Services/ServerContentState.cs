using System.IO;
using System.Net.Http;
using CloudModz.Licensing;

namespace CloudModz.App.Services;

/// <summary>
/// Estado en memoria del contenido que dicta el servidor: notificaciones activas, optimizaciones
/// deshabilitadas y el canal para reportar el uso real de cada ajuste. No guarda nada en disco.
/// </summary>
public static class ServerContentState
{
    private static readonly object Gate = new();
    private static IReadOnlyList<ServerNotification> _notifications = [];
    private static HashSet<string> _disabled = new(StringComparer.OrdinalIgnoreCase);
    private static Func<string, string, Task<bool>>? _reporter;

    public static event Action? Changed;

    public static IReadOnlyList<ServerNotification> Notifications
    {
        get { lock (Gate) return _notifications; }
    }

    public static IReadOnlySet<string> DisabledOptimizationIds
    {
        get { lock (Gate) return _disabled; }
    }

    public static void SetNotifications(IEnumerable<ServerNotification>? notifications)
    {
        var next = (notifications ?? []).Take(50).ToList();
        lock (Gate)
        {
            if (_notifications.Count == next.Count && _notifications.Zip(next).All(pair =>
                    pair.First.Id == pair.Second.Id && pair.First.Title == pair.Second.Title &&
                    pair.First.Body == pair.Second.Body && pair.First.Priority == pair.Second.Priority))
            {
                return;
            }

            _notifications = next;
        }

        Changed?.Invoke();
    }

    public static void SetDisabledOptimizationIds(IEnumerable<string>? ids)
    {
        var next = new HashSet<string>(
            (ids ?? []).Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim()),
            StringComparer.OrdinalIgnoreCase);
        lock (Gate)
        {
            if (_disabled.SetEquals(next)) return;
            _disabled = next;
        }

        Changed?.Invoke();
    }

    public static bool IsDisabled(string id)
    {
        if (string.IsNullOrWhiteSpace(id)) return false;
        lock (Gate) return _disabled.Contains(id.Trim());
    }

    public static void SetReporter(Func<string, string, Task<bool>>? reporter)
    {
        lock (Gate) _reporter = reporter;
    }

    public static async Task<bool> ReportAsync(string id, string outcome)
    {
        Func<string, string, Task<bool>>? reporter;
        lock (Gate) reporter = _reporter;
        if (reporter is null || string.IsNullOrWhiteSpace(id)) return false;

        try
        {
            return await reporter(id, outcome).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or InvalidOperationException or IOException)
        {
            return false;
        }
    }
}
