using System.Management;

namespace CloudModz.Hardware;

/// <summary>Consultas WMI tolerantes a fallos: nunca lanzan, devuelven lista vacía.</summary>
internal static class Wmi
{
    public static IReadOnlyList<ManagementObject> Query(string wql, string? scope = null)
    {
        var results = new List<ManagementObject>();
        try
        {
            using var searcher = scope is null
                ? new ManagementObjectSearcher(new ObjectQuery(wql))
                : new ManagementObjectSearcher(new ManagementScope(scope), new ObjectQuery(wql));
            searcher.Options.Timeout = TimeSpan.FromSeconds(10);
            foreach (ManagementBaseObject item in searcher.Get())
            {
                if (item is ManagementObject mo) results.Add(mo);
            }
        }
        catch
        {
            // WMI puede estar dañado o bloqueado; el llamador trata la lista vacía como "no disponible".
        }
        return results;
    }

    public static string? Str(ManagementObject mo, string property)
    {
        try
        {
            var value = mo[property];
            return value?.ToString();
        }
        catch { return null; }
    }

    public static long? Num(ManagementObject mo, string property)
    {
        try
        {
            var value = mo[property];
            if (value is null) return null;
            return Convert.ToInt64(value);
        }
        catch { return null; }
    }

    public static bool? Bool(ManagementObject mo, string property)
    {
        try
        {
            var value = mo[property];
            return value is null ? null : Convert.ToBoolean(value);
        }
        catch { return null; }
    }
}