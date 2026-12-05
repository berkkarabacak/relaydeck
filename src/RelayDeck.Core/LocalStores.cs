namespace RelayDeck.Core;

public interface IServerProfileStore
{
    Task<IReadOnlyList<ServerProfile>> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(IReadOnlyList<ServerProfile> profiles, CancellationToken cancellationToken = default);
}

public interface IWorkspaceStore
{
    Task<WorkspaceState> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(WorkspaceState workspace, CancellationToken cancellationToken = default);
}

public interface ISettingsStore
{
    Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default);
    Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default);
}

public interface IConfigurationTransferService
{
    Task ExportAsync(string destinationPath, IReadOnlyList<ServerProfile> profiles, CancellationToken cancellationToken = default);
    Task<IReadOnlyList<ServerProfile>> ImportAsync(string sourcePath, CancellationToken cancellationToken = default);
}

public interface ILocalDiagnostics
{
    Task WriteAsync(string eventName, string detail, CancellationToken cancellationToken = default);
}
