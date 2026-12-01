using System.Text.Json;

namespace RelayDeck.Core.Tests;

public sealed class WorkspaceStateTests
{
    [Theory]
    [InlineData(WorkspaceLayout.OneByOne, 1, 1)]
    [InlineData(WorkspaceLayout.OneByTwo, 1, 2)]
    [InlineData(WorkspaceLayout.TwoByOne, 2, 1)]
    [InlineData(WorkspaceLayout.TwoByTwo, 2, 2)]
    [InlineData(WorkspaceLayout.TwoByThree, 2, 3)]
    [InlineData(WorkspaceLayout.ThreeByThree, 3, 3)]
    public void LayoutDimensions_MatchSupportedLayouts(WorkspaceLayout layout, int rows, int columns)
    {
        var dimensions = layout.Dimensions();

        Assert.Equal(rows, dimensions.Rows);
        Assert.Equal(columns, dimensions.Columns);
        Assert.Equal(rows * columns, dimensions.Capacity);
    }

    [Fact]
    public void AddSession_AssignsStableIdAndFirstAvailableTile()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();

        var state = WorkspaceState.Empty.ChangeLayout(WorkspaceLayout.TwoByTwo)
            .AddSession(first)
            .AddSession(second);

        Assert.Equal([first, second], state.SessionOrder);
        Assert.Equal(first, state.ActiveSessionId);
        Assert.Equal(0, state.TileAssignments[first]);
        Assert.Equal(1, state.TileAssignments[second]);
        Assert.Same(state, state.AddSession(second));
    }

    [Fact]
    public void RemoveSession_UpdatesActiveTileAndMaximizeState()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var state = WorkspaceState.Empty.ChangeLayout(WorkspaceLayout.TwoByTwo)
            .AddSession(first)
            .AddSession(second)
            .Maximize(first);

        state = state.RemoveSession(first);

        Assert.Equal([second], state.SessionOrder);
        Assert.Equal(second, state.ActiveSessionId);
        Assert.Null(state.MaximizedSessionId);
        Assert.False(state.TileAssignments.ContainsKey(first));
    }

    [Fact]
    public void MoveSession_ReordersWithoutChangingMembership()
    {
        var ids = Enumerable.Range(0, 3).Select(_ => Guid.NewGuid()).ToArray();
        var state = ids.Aggregate(WorkspaceState.Empty, (current, id) => current.AddSession(id));

        state = state.MoveSession(ids[0], 2);

        Assert.Equal([ids[1], ids[2], ids[0]], state.SessionOrder);
        Assert.Equal(ids[0], state.ActiveSessionId);
    }

    [Fact]
    public void ChangeLayout_PreservesSessionsAndDropsOnlyOverflowTiles()
    {
        var ids = Enumerable.Range(0, 4).Select(_ => Guid.NewGuid()).ToArray();
        var state = ids.Aggregate(
            WorkspaceState.Empty.ChangeLayout(WorkspaceLayout.TwoByTwo),
            (current, id) => current.AddSession(id));

        state = state.ChangeLayout(WorkspaceLayout.OneByTwo);

        Assert.Equal(ids, state.SessionOrder);
        Assert.Equal(2, state.TileAssignments.Count);
        Assert.All(state.TileAssignments.Values, tile => Assert.InRange(tile, 0, 1));
    }

    [Fact]
    public void AssignTile_SwapsOccupants()
    {
        var first = Guid.NewGuid();
        var second = Guid.NewGuid();
        var state = WorkspaceState.Empty.ChangeLayout(WorkspaceLayout.OneByTwo)
            .AddSession(first)
            .AddSession(second);

        state = state.AssignTile(second, 0);

        Assert.Equal(1, state.TileAssignments[first]);
        Assert.Equal(0, state.TileAssignments[second]);
    }

    [Fact]
    public void WorkspaceState_RoundTripsThroughJson()
    {
        var id = Guid.NewGuid();
        var state = WorkspaceState.Empty.ChangeLayout(WorkspaceLayout.TwoByTwo)
            .AddSession(id)
            .Maximize(id);

        var restored = JsonSerializer.Deserialize<WorkspaceState>(JsonSerializer.Serialize(state));

        Assert.NotNull(restored);
        Assert.Equal([id], restored.SessionOrder);
        Assert.Equal(id, restored.ActiveSessionId);
        Assert.Equal(id, restored.MaximizedSessionId);
        Assert.Equal(state.Layout, restored.Layout);
        Assert.Equal(0, restored.TileAssignments[id]);
    }

    [Fact]
    public void InvalidMembershipAndTileOperations_AreRejected()
    {
        var id = Guid.NewGuid();
        var state = WorkspaceState.Empty;

        Assert.Throws<ArgumentException>(() => state.AddSession(Guid.Empty));
        Assert.Throws<InvalidOperationException>(() => state.Activate(id));
        Assert.Throws<ArgumentOutOfRangeException>(() => state.AddSession(id).AssignTile(id, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => ((WorkspaceLayout)999).Dimensions());
    }
}
