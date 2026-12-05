using System.Text.Json;
using RelayDeck.App;
using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class SshEditorTests
{
    [Fact]
    public void PrivateKeyMode_RequiresKeyAndBuildsSecretFreeProfile()
    {
        var editor = new ServerEditorViewModel(ServerProfile.Create(ConnectionProtocol.Ssh))
        {
            DisplayName = "Linux test",
            HostName = "server.test",
            Username = "tester",
            SshAuthentication = SshAuthenticationKind.PrivateKey,
        };

        Assert.True(editor.UsesPrivateKeyAuthentication);
        Assert.Equal("Private-key passphrase", editor.CredentialLabel);
        Assert.Throws<InvalidDataException>(() => editor.BuildProfile());

        editor.PrivateKeyPath = "C:\\keys\\temporary-test-key.pem";
        var profile = editor.BuildProfile();
        var json = JsonSerializer.Serialize(profile);

        Assert.Equal(SshAuthenticationKind.PrivateKey, profile.SshAuthentication);
        Assert.Equal(editor.PrivateKeyPath, profile.PrivateKeyPath);
        Assert.DoesNotContain("passphrase", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("privateKeyContents", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void PasswordMode_RetainsLegacyPrivateKeyPathWithoutSelectingIt()
    {
        var original = ValidProfile() with
        {
            SshAuthentication = SshAuthenticationKind.Password,
            PrivateKeyPath = "C:\\keys\\legacy-preview-key.pem",
        };

        var editor = new ServerEditorViewModel(original);
        var rebuilt = editor.BuildProfile();

        Assert.False(editor.UsesPrivateKeyAuthentication);
        Assert.Equal(SshAuthenticationKind.Password, rebuilt.SshAuthentication);
        Assert.Equal(original.PrivateKeyPath, rebuilt.PrivateKeyPath);
        Assert.Empty(rebuilt.Validate());
    }

    [Fact]
    public async Task ChangingAuthenticationPurpose_DeletesOldCredentialBeforeSavingNewOne()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var credentialStore = new TrackingCredentialStore();
        var viewModel = new MainViewModel(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            credentialStore,
            new UnusedSessionFactory());
        var original = ValidProfile();
        original = original with { Credential = CredentialReference.ForProfile(original.Id) };
        viewModel.Servers.Add(new ServerProfileItemViewModel(original));
        var editor = viewModel.CreateEditor(original);
        editor.SshAuthentication = SshAuthenticationKind.PrivateKey;
        editor.PrivateKeyPath = "C:\\keys\\temporary-test-key.pem";
        editor.RememberCredential = true;

        Assert.True(editor.CredentialPurposeChanged);
        Assert.True(await viewModel.SaveServerAsync(editor, "temporary-new-passphrase"));

        Assert.Equal(["delete", "save"], credentialStore.Operations);
        Assert.Equal("temporary-new-passphrase", credentialStore.LastSaved);
        var json = await File.ReadAllTextAsync(paths.ServersFile);
        Assert.DoesNotContain("temporary-new-passphrase", json, StringComparison.Ordinal);
        Assert.Equal(SshAuthenticationKind.PrivateKey, viewModel.Servers.Single().Profile.SshAuthentication);
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public async Task ChangingAuthenticationPurposeWithBlankSecret_RemovesOldCredential()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var credentialStore = new TrackingCredentialStore();
        var viewModel = new MainViewModel(
            new ServerProfileStore(paths),
            new WorkspaceStore(paths),
            credentialStore,
            new UnusedSessionFactory());
        var original = ValidProfile();
        original = original with { Credential = CredentialReference.ForProfile(original.Id) };
        viewModel.Servers.Add(new ServerProfileItemViewModel(original));
        var editor = viewModel.CreateEditor(original);
        editor.SshAuthentication = SshAuthenticationKind.PrivateKey;
        editor.PrivateKeyPath = "C:\\keys\\temporary-test-key.pem";
        editor.RememberCredential = true;

        Assert.True(await viewModel.SaveServerAsync(editor, string.Empty));

        Assert.Equal(["delete"], credentialStore.Operations);
        Assert.Null(credentialStore.LastSaved);
        Assert.DoesNotContain("temporary-old-password", await File.ReadAllTextAsync(paths.ServersFile), StringComparison.Ordinal);
        await viewModel.ShutdownAsync();
    }

    private static ServerProfile ValidProfile() => ServerProfile.Create(ConnectionProtocol.Ssh) with
    {
        DisplayName = "Linux test",
        HostName = "server.test",
        Username = "tester",
        OperatingSystem = RemoteOperatingSystem.Linux,
    };

    private sealed class TrackingCredentialStore : ICredentialStore
    {
        internal List<string> Operations { get; } = [];
        internal string? LastSaved { get; private set; } = "temporary-old-password";
        public string? Read(CredentialReference reference) => LastSaved;
        public void Save(CredentialReference reference, string secret)
        {
            Operations.Add("save");
            LastSaved = secret;
        }
        public void Delete(CredentialReference reference)
        {
            Operations.Add("delete");
            LastSaved = null;
        }
    }

    private sealed class UnusedSessionFactory : ISessionFactory
    {
        public IRemoteSession Create(ServerProfile profile, Guid sessionId) =>
            throw new InvalidOperationException("This editor test does not create sessions.");
    }
}
