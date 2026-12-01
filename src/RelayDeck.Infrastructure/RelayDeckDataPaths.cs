namespace RelayDeck.Infrastructure;

public sealed class RelayDeckDataPaths
{
    public RelayDeckDataPaths(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
        {
            throw new ArgumentException("A data directory is required.", nameof(rootDirectory));
        }

        RootDirectory = Path.GetFullPath(rootDirectory);
    }

    public string RootDirectory { get; }
    public string ServersFile => Path.Combine(RootDirectory, "servers.json");
    public string WorkspaceFile => Path.Combine(RootDirectory, "workspace.json");
    public string SettingsFile => Path.Combine(RootDirectory, "settings.json");
    public string KnownHostsFile => Path.Combine(RootDirectory, "known_hosts.json");
    public string LogsDirectory => Path.Combine(RootDirectory, "logs");

    public static RelayDeckDataPaths ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RelayDeck"));
}
