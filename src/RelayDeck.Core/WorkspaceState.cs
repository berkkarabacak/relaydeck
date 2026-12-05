namespace RelayDeck.Core;

public sealed record WorkspaceState
{
    public static WorkspaceState Empty { get; } = new();

    public IReadOnlyList<Guid> SessionOrder { get; init; } = Array.Empty<Guid>();
    public IReadOnlyDictionary<Guid, Guid> SessionProfiles { get; init; } = new Dictionary<Guid, Guid>();
    public IReadOnlyDictionary<Guid, int> TileAssignments { get; init; } = new Dictionary<Guid, int>();
    public Guid? ActiveSessionId { get; init; }
    public Guid? MaximizedSessionId { get; init; }
    public WorkspaceLayout Layout { get; init; } = WorkspaceLayout.OneByOne;

    public WorkspaceState AddSession(Guid sessionId) => AddSessionCore(sessionId, null);

    public WorkspaceState AddSession(Guid sessionId, Guid profileId)
    {
        RequireSessionId(profileId);
        return AddSessionCore(sessionId, profileId);
    }

    private WorkspaceState AddSessionCore(Guid sessionId, Guid? profileId)
    {
        RequireSessionId(sessionId);
        if (SessionOrder.Contains(sessionId))
        {
            if (profileId.HasValue
                && (!SessionProfiles.TryGetValue(sessionId, out var existingProfile) || existingProfile != profileId))
            {
                throw new InvalidOperationException("The session is already associated with a different profile.");
            }

            return this;
        }

        var order = SessionOrder.Concat([sessionId]).ToArray();
        var assignments = new Dictionary<Guid, int>(TileAssignments);
        var profiles = new Dictionary<Guid, Guid>(SessionProfiles);
        if (profileId.HasValue)
        {
            profiles[sessionId] = profileId.Value;
        }

        var usedTiles = assignments.Values.ToHashSet();
        var capacity = Layout.Dimensions().Capacity;

        for (var tile = 0; tile < capacity; tile++)
        {
            if (usedTiles.Add(tile))
            {
                assignments[sessionId] = tile;
                break;
            }
        }

        return this with
        {
            SessionOrder = order,
            SessionProfiles = profiles,
            TileAssignments = assignments,
            ActiveSessionId = ActiveSessionId ?? sessionId,
        };
    }

    public WorkspaceState RemoveSession(Guid sessionId)
    {
        if (!SessionOrder.Contains(sessionId))
        {
            return this;
        }

        var oldIndex = SessionOrder.ToList().IndexOf(sessionId);
        var order = SessionOrder.Where(id => id != sessionId).ToArray();
        var assignments = new Dictionary<Guid, int>(TileAssignments);
        var profiles = new Dictionary<Guid, Guid>(SessionProfiles);
        assignments.Remove(sessionId);
        profiles.Remove(sessionId);

        Guid? active = ActiveSessionId;
        if (active == sessionId)
        {
            active = order.Length == 0 ? null : order[Math.Min(oldIndex, order.Length - 1)];
        }

        return this with
        {
            SessionOrder = order,
            SessionProfiles = profiles,
            TileAssignments = assignments,
            ActiveSessionId = active,
            MaximizedSessionId = MaximizedSessionId == sessionId ? null : MaximizedSessionId,
        };
    }

    public WorkspaceState Activate(Guid sessionId)
    {
        RequireMembership(sessionId);
        return this with { ActiveSessionId = sessionId };
    }

    public WorkspaceState MoveSession(Guid sessionId, int newIndex)
    {
        RequireMembership(sessionId);
        if (newIndex < 0 || newIndex >= SessionOrder.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(newIndex));
        }

        var order = SessionOrder.ToList();
        order.Remove(sessionId);
        order.Insert(newIndex, sessionId);
        return this with { SessionOrder = order };
    }

    public WorkspaceState ChangeLayout(WorkspaceLayout layout)
    {
        var capacity = layout.Dimensions().Capacity;
        var assignments = TileAssignments
            .Where(pair => pair.Value < capacity && SessionOrder.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);

        return this with
        {
            Layout = layout,
            TileAssignments = assignments,
            MaximizedSessionId = null,
        };
    }

    public WorkspaceState AssignTile(Guid sessionId, int tile)
    {
        RequireMembership(sessionId);
        if (tile < 0 || tile >= Layout.Dimensions().Capacity)
        {
            throw new ArgumentOutOfRangeException(nameof(tile));
        }

        var assignments = new Dictionary<Guid, int>(TileAssignments);
        var occupant = assignments.FirstOrDefault(pair => pair.Value == tile && pair.Key != sessionId).Key;
        var oldTile = assignments.TryGetValue(sessionId, out var current) ? current : (int?)null;

        if (occupant != Guid.Empty)
        {
            assignments.Remove(occupant);
            if (oldTile.HasValue)
            {
                assignments[occupant] = oldTile.Value;
            }
        }

        assignments[sessionId] = tile;
        return this with { TileAssignments = assignments, MaximizedSessionId = null };
    }

    public WorkspaceState Maximize(Guid sessionId)
    {
        RequireMembership(sessionId);
        return this with { MaximizedSessionId = sessionId, ActiveSessionId = sessionId };
    }

    public WorkspaceState RestoreLayout() => this with { MaximizedSessionId = null };

    private void RequireMembership(Guid sessionId)
    {
        RequireSessionId(sessionId);
        if (!SessionOrder.Contains(sessionId))
        {
            throw new InvalidOperationException("The session is not part of this workspace.");
        }
    }

    private static void RequireSessionId(Guid sessionId)
    {
        if (sessionId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty session ID is required.", nameof(sessionId));
        }
    }
}
