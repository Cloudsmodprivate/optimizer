namespace CloudModz.Updater;

/// <summary>Rutas de datos del updater, siempre bajo LOCALAPPDATA (o el temporal si no existe).</summary>
internal sealed class UpdatePaths
{
    private UpdatePaths(string localAppData)
    {
        LocalAppData = localAppData;
    }

    public string LocalAppData { get; }

    public string Root => Path.Combine(LocalAppData, "CloudModz", "Optimizer");

    public string UpdatesDirectory => Path.Combine(Root, "updates");

    public string LogsDirectory => Path.Combine(Root, "logs");

    public string LastUpdateFile => Path.Combine(UpdatesDirectory, "last-update.json");

    public static UpdatePaths Discover()
    {
        var localAppData = Environment.GetEnvironmentVariable("LOCALAPPDATA");
        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        }

        if (string.IsNullOrWhiteSpace(localAppData))
        {
            localAppData = Path.GetTempPath();
        }

        try
        {
            return new UpdatePaths(Path.GetFullPath(localAppData));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or IOException)
        {
            return new UpdatePaths(Path.GetTempPath());
        }
    }

    public string StartupSentinel(string version)
    {
        var safe = new string(version
            .Select(character => Path.GetInvalidFileNameChars().Contains(character) ? '_' : character)
            .ToArray());
        return Path.Combine(UpdatesDirectory, $"startup-ok-{safe}.json");
    }
}
