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
