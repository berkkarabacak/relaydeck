using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class WindowsCredentialStoreTests
{
    [WindowsFact]
    public void SaveReadUpdateDelete_UsesDisposableDummyCredential()
    {
        var store = new WindowsCredentialStore();
        var reference = CredentialReference.ForProfile(Guid.NewGuid());
        var first = "RelayDeck-test-" + Guid.NewGuid().ToString("N");
        var second = "RelayDeck-test-updated-" + Guid.NewGuid().ToString("N");

        try
        {
            store.Delete(reference);
            Assert.Null(store.Read(reference));

            store.Save(reference, first);
            Assert.Equal(first, store.Read(reference));

            store.Save(reference, second);
            Assert.Equal(second, store.Read(reference));
        }
        finally
        {
            store.Delete(reference);
        }

        Assert.Null(store.Read(reference));
    }

    [Fact]
    public void EmptyAndOversizedSecrets_AreRejectedBeforeNativeWrite()
    {
        var store = new WindowsCredentialStore();
        var reference = CredentialReference.ForProfile(Guid.NewGuid());

        Assert.Throws<ArgumentException>(() => store.Save(reference, ""));
        Assert.Throws<ArgumentException>(() => store.Save(reference, new string('x', 2000)));
        Assert.Throws<ArgumentException>(() => CredentialReference.ForProfile(Guid.Empty));
        Assert.Null(store.Read(reference));
    }

    [Fact]
    public void DuplicateProfile_DoesNotShareCredentialReference()
    {
        var profile = ServerProfile.Create(ConnectionProtocol.Rdp) with
        {
            DisplayName = "Test",
            HostName = "server.test",
            Username = "tester",
        };
        profile = profile with { Credential = CredentialReference.ForProfile(profile.Id) };

        var duplicate = profile.Duplicate();

        Assert.NotEqual(profile.Id, duplicate.Id);
        Assert.Null(duplicate.Credential);
        Assert.Empty(duplicate.Validate());
    }

    private sealed class WindowsFactAttribute : FactAttribute
    {
        public WindowsFactAttribute()
        {
            if (!OperatingSystem.IsWindows())
            {
                Skip = "Windows Credential Manager is available only on Windows.";
            }
        }
    }
}
