using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

public sealed class WorkspaceStore : IWorkspaceStore
{
    private readonly VersionedJsonFile _file;

    public WorkspaceStore(RelayDeckDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _file = new VersionedJsonFile(paths.WorkspaceFile);
    }

    public async Task<WorkspaceState> LoadAsync(CancellationToken cancellationToken = default)
    {
        var workspace = await _file.LoadAsync<WorkspaceState>(cancellationToken).ConfigureAwait(false)
            ?? WorkspaceState.Empty;
        Validate(workspace);
        return workspace;
    }

    public async Task SaveAsync(WorkspaceState workspace, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(workspace);
        Validate(workspace);

        var normalized = workspace with
        {
            SessionOrder = workspace.SessionOrder.ToArray(),
            SessionProfiles = new SortedDictionary<Guid, Guid>(
                workspace.SessionProfiles.ToDictionary(pair => pair.Key, pair => pair.Value)),
            TileAssignments = new SortedDictionary<Guid, int>(
                workspace.TileAssignments.ToDictionary(pair => pair.Key, pair => pair.Value)),
        };

        await _file.SaveAsync(normalized, cancellationToken).ConfigureAwait(false);
    }

    private static void Validate(WorkspaceState workspace)
    {
        _ = workspace.Layout.Dimensions();

        if (workspace.SessionOrder.Any(id => id == Guid.Empty)
            || workspace.SessionOrder.Distinct().Count() != workspace.SessionOrder.Count)
        {
            throw new InvalidDataException("Workspace session IDs must be non-empty and unique.");
        }

        if (workspace.SessionProfiles.Any(pair =>
            pair.Key == Guid.Empty || pair.Value == Guid.Empty || !workspace.SessionOrder.Contains(pair.Key)))
        {
            throw new InvalidDataException("Workspace profile references must belong to existing sessions.");
        }

        if (workspace.ActiveSessionId.HasValue && !workspace.SessionOrder.Contains(workspace.ActiveSessionId.Value)
            || workspace.MaximizedSessionId.HasValue && !workspace.SessionOrder.Contains(workspace.MaximizedSessionId.Value))
        {
            throw new InvalidDataException("Workspace active and maximized sessions must exist in the session order.");
        }

        var capacity = workspace.Layout.Dimensions().Capacity;
        if (workspace.TileAssignments.Count > capacity
            || workspace.TileAssignments.Values.Distinct().Count() != workspace.TileAssignments.Count
            || workspace.TileAssignments.Any(pair =>
                !workspace.SessionOrder.Contains(pair.Key) || pair.Value < 0 || pair.Value >= capacity))
        {
            throw new InvalidDataException("Workspace tile assignments are invalid for the selected layout.");
        }
    }
}
