using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class ServerProfileStoreTests
{
    [Fact]
    public async Task MissingFile_ReturnsEmptyCollection()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);

        var profiles = await store.LoadAsync();

        Assert.Empty(profiles);
    }

    [Fact]
    public async Task RoundTrip_PreservesNonSecretProfileAndStableIds()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);
        var profile = ValidProfile(ConnectionProtocol.Ssh) with
        {
            OperatingSystem = RemoteOperatingSystem.Linux,
            Group = "Lab",
            SshAuthentication = SshAuthenticationKind.PrivateKey,
            PrivateKeyPath = "C:\\keys\\test-key.pem",
        };
        profile = profile with { Credential = CredentialReference.ForProfile(profile.Id) };

        await store.SaveAsync([profile]);
        var restored = Assert.Single(await store.LoadAsync());

        Assert.Equal(profile, restored);
        Assert.Equal(profile.Id, restored.Id);
        Assert.Equal(profile.Credential, restored.Credential);
    }

    [Fact]
    public async Task LegacyJsonWithoutAuthentication_DefaultsToPasswordAndRetainsKeyPath()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var id = Guid.NewGuid();
        await File.WriteAllTextAsync(paths.ServersFile, $$"""
            {
              "schemaVersion": 1,
              "data": [
                {
                  "id": "{{id}}",
                  "displayName": "Legacy SSH",
                  "hostName": "server.test",
                  "protocol": "Ssh",
                  "port": 22,
                  "username": "tester",
                  "operatingSystem": "Linux",
                  "group": null,
                  "credential": null,
                  "privateKeyPath": "C:\\keys\\legacy.pem",
                  "redirectDrives": false
                }
              ]
            }
            """);

        var restored = Assert.Single(await new ServerProfileStore(paths).LoadAsync());

        Assert.Equal(SshAuthenticationKind.Password, restored.SshAuthentication);
        Assert.Equal("C:\\keys\\legacy.pem", restored.PrivateKeyPath);
    }

    [Fact]
    public async Task SavedJson_ContainsNoSecretPayloadFields()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var store = new ServerProfileStore(paths);
        var profile = ValidProfile();
        profile = profile with { Credential = CredentialReference.ForProfile(profile.Id) };

        await store.SaveAsync([profile]);
        var json = await File.ReadAllTextAsync(paths.ServersFile);

        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passphrase", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task MalformedFile_ThrowsAndIsNotOverwritten()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        await File.WriteAllTextAsync(paths.ServersFile, "{not-json");

        await Assert.ThrowsAsync<InvalidDataException>(() => new ServerProfileStore(paths).LoadAsync());

        Assert.Equal("{not-json", await File.ReadAllTextAsync(paths.ServersFile));
    }

    [Fact]
    public async Task FutureSchemaVersion_ThrowsAndIsNotOverwritten()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        const string json = "{\"schemaVersion\":999,\"data\":[]}";
        await File.WriteAllTextAsync(paths.ServersFile, json);

        await Assert.ThrowsAsync<InvalidDataException>(() => new ServerProfileStore(paths).LoadAsync());

        Assert.Equal(json, await File.ReadAllTextAsync(paths.ServersFile));
    }

    [Fact]
    public async Task InvalidSave_DoesNotReplaceLastGoodFile()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var store = new ServerProfileStore(paths);
        await store.SaveAsync([ValidProfile()]);
        var original = await File.ReadAllTextAsync(paths.ServersFile);

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            store.SaveAsync([ValidProfile() with { DisplayName = "" }]));

        Assert.Equal(original, await File.ReadAllTextAsync(paths.ServersFile));
    }

    [Fact]
    public async Task FailedReplacement_PreservesLastGoodFileAndCleansTemporaryFile()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var store = new ServerProfileStore(paths);
        var originalProfile = ValidProfile();
        await store.SaveAsync([originalProfile]);

        var originalJson = await File.ReadAllTextAsync(paths.ServersFile);
        await using (var lockStream = new FileStream(paths.ServersFile, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await Assert.ThrowsAnyAsync<IOException>(() =>
                store.SaveAsync([originalProfile with { DisplayName = "Changed" }]));
        }

        Assert.Equal(originalJson, await File.ReadAllTextAsync(paths.ServersFile));
        Assert.Empty(Directory.GetFiles(directory.Root, "*.tmp"));
        Assert.Equal(originalProfile, Assert.Single(await store.LoadAsync()));
    }

    [Fact]
    public async Task ConcurrentSaves_FromMultipleStoreInstances_LeaveValidJson()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);

        var saves = Enumerable.Range(0, 12).Select(index =>
            new ServerProfileStore(paths).SaveAsync([ValidProfile() with { DisplayName = $"Server {index}" }]));
        await Task.WhenAll(saves);

        var restored = Assert.Single(await new ServerProfileStore(paths).LoadAsync());
        Assert.StartsWith("Server ", restored.DisplayName, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(directory.Root, "*.tmp"));
    }

    [Fact]
    public async Task DuplicateProfileIds_AreRejected()
    {
        using var directory = new TemporaryDirectory();
        var store = CreateStore(directory);
        var profile = ValidProfile();

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SaveAsync([profile, profile with { }]));
    }

    private static ServerProfileStore CreateStore(TemporaryDirectory directory) =>
        new(new RelayDeckDataPaths(directory.Root));

    private static ServerProfile ValidProfile(ConnectionProtocol protocol = ConnectionProtocol.Rdp) =>
        ServerProfile.Create(protocol) with
        {
            DisplayName = "Test server",
            HostName = "server.test",
            Username = "tester",
        };
}
