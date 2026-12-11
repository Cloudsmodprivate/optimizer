using Microsoft.Win32;

namespace CloudModz.Infrastructure.Registry;

/// <summary>Lectura defensiva del registro: nunca lanza por una clave ausente o denegada.</summary>
public static class RegistryReader
{
    public static object? GetValue(RegistryHive hive, string subKey, string? valueName, object? fallback = null,
        RegistryView view = RegistryView.Registry64)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            return key?.GetValue(valueName ?? string.Empty, fallback, RegistryValueOptions.DoNotExpandEnvironmentNames);
        }
        catch
        {
            return fallback;
        }
    }

    public static int? GetInt(RegistryHive hive, string subKey, string? valueName, RegistryView view = RegistryView.Registry64)
    {
        var raw = GetValue(hive, subKey, valueName, null, view);
        return raw switch
        {
            int i => i,
            long l => unchecked((int)l),
            string s when int.TryParse(s, out var parsed) => parsed,
            _ => null
        };
    }

    public static string? GetString(RegistryHive hive, string subKey, string? valueName, RegistryView view = RegistryView.Registry64)
        => GetValue(hive, subKey, valueName, null, view) as string;

    public static bool KeyExists(RegistryHive hive, string subKey, RegistryView view = RegistryView.Registry64)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            return key is not null;
        }
        catch
        {
            return false;
        }
    }

    public static IReadOnlyList<string> GetSubKeyNames(RegistryHive hive, string subKey, RegistryView view = RegistryView.Registry64)
    {
        try
        {
            using var baseKey = RegistryKey.OpenBaseKey(hive, view);
            using var key = baseKey.OpenSubKey(subKey, writable: false);
            return key?.GetSubKeyNames() ?? [];
        }
        catch
        {
            return [];
        }
    }
}
