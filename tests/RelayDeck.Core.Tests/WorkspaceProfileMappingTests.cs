using System.Text.Json;

namespace RelayDeck.Core.Tests;

public sealed class WorkspaceProfileMappingTests
{
    [Fact]
    public void ProfileMapping_SurvivesJsonAndIsRemovedWithSession()
    {
        var sessionId = Guid.NewGuid();
        var profileId = Guid.NewGuid();
        var state = WorkspaceState.Empty.AddSession(sessionId, profileId);
        var restored = JsonSerializer.Deserialize<WorkspaceState>(JsonSerializer.Serialize(state));

        Assert.NotNull(restored);
        Assert.Equal(profileId, restored.SessionProfiles[sessionId]);
        Assert.Empty(restored.RemoveSession(sessionId).SessionProfiles);
    }

    [Fact]
    public void ExistingSession_CannotBeReassignedToAnotherProfile()
    {
        var sessionId = Guid.NewGuid();
        var state = WorkspaceState.Empty.AddSession(sessionId, Guid.NewGuid());
        Assert.Throws<InvalidOperationException>(() => state.AddSession(sessionId, Guid.NewGuid()));
    }
}
