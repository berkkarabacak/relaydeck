using System.Text.Json.Nodes;
using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class ConfigurationTransferTests
{
    private const string DiagnosticCanary = "rd-021-transfer-canary-not-a-secret";

    [Fact]
    public async Task RoundTrip_PreservesAllowlistedProfileData_AndDropsCredentialReferences()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var transfer = new ConfigurationTransferService(paths);
        var rdp = ValidProfile() with
        {
            Group = "Production",
            RedirectDrives = true,
            Credential = null,
        };
        var ssh = ServerProfile.Create(ConnectionProtocol.Ssh) with
        {
            DisplayName = "Linux build",
            HostName = "linux.test",
            Username = "deploy",
            OperatingSystem = RemoteOperatingSystem.Linux,
            Group = "Lab",
            SshAuthentication = SshAuthenticationKind.PrivateKey,
            PrivateKeyPath = "C:\\keys\\disposable-test-key.pem",
        };
        ssh = ssh with { Credential = CredentialReference.ForProfile(ssh.Id) };
        rdp = rdp with { Credential = CredentialReference.ForProfile(rdp.Id) };
        var export = Path.Combine(directory.Root, "backup.relaydeck.json");

        await transfer.ExportAsync(export, [rdp, ssh]);
        var json = await File.ReadAllTextAsync(export);
        var imported = await transfer.ImportAsync(export);

        Assert.Equal(2, imported.Count);
        Assert.All(imported, profile => Assert.Null(profile.Credential));
        Assert.Equal(rdp with { Credential = null }, imported.Single(profile => profile.Id == rdp.Id));
        Assert.Equal(ssh with { Credential = null }, imported.Single(profile => profile.Id == ssh.Id));
        Assert.Contains("\"schemaVersion\": 1", json, StringComparison.Ordinal);
        Assert.DoesNotContain("credential", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"password\":", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("\"passphrase\":", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("secret", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("token", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("RelayDeck:server:", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{")]
    [InlineData("[]")]
    [InlineData("{}")]
    [InlineData("{\"schemaVersion\":2,\"data\":{\"profiles\":[]}}")]
    [InlineData("{\"schemaVersion\":\"1\",\"data\":{\"profiles\":[]}}")]
    [InlineData("{\"schemaVersion\":1,\"data\":null}")]
    [InlineData("{\"schemaVersion\":1,\"data\":{\"profiles\":null}}")]
    [InlineData("{\"schemaVersion\":1,\"data\":[],\"extra\":true}")]
    [InlineData("{\"schemaVersion\":1,\"schemaVersion\":1,\"data\":{\"profiles\":[]}}")]
    public async Task MalformedUnsupportedOrWronglyShapedFiles_AreRejected(string json)
    {
        using var directory = new TemporaryDirectory();
        var file = Path.Combine(directory.Root, "invalid.json");
        await File.WriteAllTextAsync(file, json);

        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(file));
    }

    [Fact]
    public async Task UnknownSecretFields_AreRejectedWithoutEchoingTheirValues()
    {
        using var directory = new TemporaryDirectory();
        var profile = ValidProfileObject();
        profile["password"] = DiagnosticCanary;
        var file = await WriteDocumentAsync(directory, new JsonObject
        {
            ["schemaVersion"] = 1,
            ["data"] = new JsonObject { ["profiles"] = new JsonArray(profile) },
        });

        var exception = await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(file));

        Assert.DoesNotContain(DiagnosticCanary, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(DiagnosticCanary, exception.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"credential\":{\"value\":\"RelayDeck:server:00000000000000000000000000000000\"}")]
    [InlineData("\"privateKey\":\"not-a-real-key\"")]
    [InlineData("\"DisplayName\":\"Wrong casing\"")]
    [InlineData("\"displayName\":\"Duplicate\",\"displayName\":\"Duplicate\"")]
    public async Task UnknownDuplicateOrCaseChangedProfileFields_AreRejected(string extraField)
    {
        using var directory = new TemporaryDirectory();
        var json = "{\"schemaVersion\":1,\"data\":{\"profiles\":[{\""
            + ValidProfileJsonWithoutClosingBrace() + "," + extraField + "}]}}";
        var file = Path.Combine(directory.Root, "invalid-profile.json");
        await File.WriteAllTextAsync(file, json);

        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(file));
    }

    [Theory]
    [InlineData("\"port\":22", "\"port\":0")]
    [InlineData("\"protocol\":\"Rdp\"", "\"protocol\":\"Vnc\"")]
    [InlineData("\"hostName\":\"server.test\"", "\"hostName\":\"bad host\"")]
    [InlineData("\"redirectDrives\":false", "\"redirectDrives\":\"false\"")]
    [InlineData("\"id\":\"11111111111111111111111111111111\"", "\"id\":\"not-a-guid\"")]
    [InlineData("\"sshAuthentication\":\"Password\"", "\"sshAuthentication\":\"PrivateKey\"")]
    public async Task SemanticallyInvalidProfiles_AreRejected(string original, string replacement)
    {
        using var directory = new TemporaryDirectory();
        var json = ValidDocumentJson().Replace(original, replacement, StringComparison.Ordinal);
        var file = Path.Combine(directory.Root, "invalid-value.json");
        await File.WriteAllTextAsync(file, json);

        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(file));
    }

    [Fact]
    public async Task DuplicateIdsAndExcessiveCounts_AreRejected()
    {
        using var directory = new TemporaryDirectory();
        var profile = ValidProfileObject();
        var duplicateFile = await WriteDocumentAsync(directory, Document(new JsonArray(profile, profile.DeepClone())), "duplicate.json");
        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(duplicateFile));

        var profiles = new JsonArray();
        for (var index = 0; index <= ConfigurationTransferService.MaximumProfiles; index++)
        {
            var item = ValidProfileObject();
            item["id"] = Guid.NewGuid();
            item["displayName"] = $"Server {index}";
            profiles.Add(item);
        }

        var excessiveFile = await WriteDocumentAsync(directory, Document(profiles), "excessive.json");
        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(excessiveFile));
    }

    [Fact]
    public async Task EmptyAndOversizedFiles_AreRejectedBeforeParsing()
    {
        using var directory = new TemporaryDirectory();
        var file = Path.Combine(directory.Root, "size.json");
        await File.WriteAllTextAsync(file, string.Empty);
        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(file));

        await using (var stream = new FileStream(file, FileMode.Create, FileAccess.Write))
        {
            stream.SetLength((1024 * 1024) + 1);
        }

        await Assert.ThrowsAsync<InvalidDataException>(() => Transfer(directory).ImportAsync(file));
    }

    [Fact]
    public async Task Export_RejectsEmptySetsAndCannotOverwriteActiveConfiguration()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var transfer = new ConfigurationTransferService(paths);
        await File.WriteAllTextAsync(paths.ServersFile, "last-known-good");

        await Assert.ThrowsAsync<InvalidDataException>(() => transfer.ExportAsync(
            Path.Combine(directory.Root, "empty.json"), []));
        await Assert.ThrowsAsync<InvalidDataException>(() => transfer.ExportAsync(paths.ServersFile, [ValidProfile()]));

        Assert.Equal("last-known-good", await File.ReadAllTextAsync(paths.ServersFile));
        Assert.False(File.Exists(Path.Combine(directory.Root, "empty.json")));
    }

    private static ConfigurationTransferService Transfer(TemporaryDirectory directory) =>
        new(new RelayDeckDataPaths(directory.Root));

    private static ServerProfile ValidProfile() => ServerProfile.Create(ConnectionProtocol.Rdp) with
    {
        Id = Guid.Parse("11111111-1111-1111-1111-111111111111"),
        DisplayName = "Test server",
        HostName = "server.test",
        Username = "tester",
        OperatingSystem = RemoteOperatingSystem.Windows,
    };

    private static string ValidProfileJsonWithoutClosingBrace() => """
        "id":"11111111111111111111111111111111","displayName":"Test server","hostName":"server.test",
        "protocol":"Rdp","port":22,"username":"tester","operatingSystem":"Windows","group":null,
        "sshAuthentication":"Password","privateKeyPath":null,"redirectDrives":false
        """;

    private static string ValidDocumentJson() =>
        Document(new JsonArray(ValidProfileObject())).ToJsonString();

    private static JsonObject ValidProfileObject() => new()
    {
        ["id"] = "11111111111111111111111111111111",
        ["displayName"] = "Test server",
        ["hostName"] = "server.test",
        ["protocol"] = "Rdp",
        ["port"] = 22,
        ["username"] = "tester",
        ["operatingSystem"] = "Windows",
        ["group"] = null,
        ["sshAuthentication"] = "Password",
        ["privateKeyPath"] = null,
        ["redirectDrives"] = false,
    };

    private static JsonObject Document(JsonArray profiles) => new()
    {
        ["schemaVersion"] = 1,
        ["data"] = new JsonObject { ["profiles"] = profiles },
    };

    private static async Task<string> WriteDocumentAsync(
        TemporaryDirectory directory,
        JsonObject document,
        string name = "configuration.json")
    {
        var path = Path.Combine(directory.Root, name);
        await File.WriteAllTextAsync(path, document.ToJsonString());
        return path;
    }
}
