using System.Reflection;
using System.Text.Json;

namespace RelayDeck.Core.Tests;

public sealed class ServerProfileTests
{
    [Theory]
    [InlineData(ConnectionProtocol.Rdp, ServerProfile.RdpDefaultPort)]
    [InlineData(ConnectionProtocol.Ssh, ServerProfile.SshDefaultPort)]
    public void Create_UsesProtocolDefaultPort(ConnectionProtocol protocol, int expectedPort)
    {
        var profile = ServerProfile.Create(protocol);

        Assert.Equal(expectedPort, profile.Port);
        Assert.NotEqual(Guid.Empty, profile.Id);
    }

    [Theory]
    [InlineData(ConnectionProtocol.Rdp, RemoteOperatingSystem.Linux)]
    [InlineData(ConnectionProtocol.Ssh, RemoteOperatingSystem.Windows)]
    public void ProtocolAndOperatingSystem_AreIndependent(ConnectionProtocol protocol, RemoteOperatingSystem os)
    {
        var profile = ValidProfile(protocol) with { OperatingSystem = os };

        Assert.Empty(profile.Validate());
    }

    [Fact]
    public void Validate_RejectsInvalidRequiredFieldsAndProtocolOptions()
    {
        var profile = ValidProfile() with
        {
            Id = Guid.Empty,
            DisplayName = " ",
            HostName = "bad host",
            Protocol = (ConnectionProtocol)999,
            Port = 0,
            Username = "",
            OperatingSystem = (RemoteOperatingSystem)999,
            PrivateKeyPath = "key.pem",
            RedirectDrives = true,
        };

        var errors = profile.Validate();

        Assert.Contains(errors, error => error.Contains("profile ID", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Display name", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Hostname", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("protocol", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Port", StringComparison.Ordinal));
        Assert.Contains(errors, error => error.Contains("Username", StringComparison.Ordinal));
    }

    [Fact]
    public void CredentialReference_ContainsOnlyPrefixAndProfileId()
    {
        var profileId = Guid.NewGuid();
        var reference = CredentialReference.ForProfile(profileId);

        Assert.Equal($"RelayDeck:server:{profileId:N}", reference.Value);
        Assert.Throws<ArgumentException>(() => new CredentialReference("not-a-reference"));
        Assert.Throws<ArgumentException>(() => new CredentialReference($"RelayDeck:server:{Guid.NewGuid():N}:extra"));
    }

    [Fact]
    public void CredentialReference_MustBelongToProfile()
    {
        var profile = ValidProfile() with
        {
            Credential = CredentialReference.ForProfile(Guid.NewGuid()),
        };

        Assert.Contains(profile.Validate(), error => error.Contains("does not belong", StringComparison.Ordinal));
    }

    [Fact]
    public void ProfileModel_HasNoSecretPayloadProperties()
    {
        var forbiddenNames = new[] { "Password", "Passphrase", "Secret", "Token", "PrivateKeyContents" };
        var properties = typeof(ServerProfile).GetProperties(BindingFlags.Public | BindingFlags.Instance);

        foreach (var forbidden in forbiddenNames)
        {
            Assert.DoesNotContain(properties, property => property.Name.Equals(forbidden, StringComparison.OrdinalIgnoreCase));
        }

        var profile = ValidProfile();
        profile = profile with { Credential = CredentialReference.ForProfile(profile.Id) };
        var json = JsonSerializer.Serialize(profile);

        Assert.DoesNotContain("Password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Passphrase", json, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(profile.Credential.Value, json, StringComparison.Ordinal);
    }

    [Fact]
    public void Duplicate_CreatesDistinctProfileWithoutSharingCredentials()
    {
        var original = ValidProfile();
        original = original with { Credential = CredentialReference.ForProfile(original.Id) };

        var duplicate = original.Duplicate();

        Assert.NotEqual(original.Id, duplicate.Id);
        Assert.Equal($"{original.DisplayName} (Copy)", duplicate.DisplayName);
        Assert.Null(duplicate.Credential);
        Assert.Empty(duplicate.Validate());
    }

    [Fact]
    public void SshAuthentication_DefaultsToPasswordAndValidatesKeySelection()
    {
        var passwordProfile = ValidProfile(ConnectionProtocol.Ssh) with
        {
            PrivateKeyPath = "C:\\keys\\retained-from-older-preview.pem",
        };

        Assert.Equal(SshAuthenticationKind.Password, passwordProfile.SshAuthentication);
        Assert.Empty(passwordProfile.Validate());
        var missingKey = ValidProfile(ConnectionProtocol.Ssh) with
        {
            SshAuthentication = SshAuthenticationKind.PrivateKey,
        };
        Assert.Contains(missingKey.Validate(), error => error.Contains("Choose a private key", StringComparison.Ordinal));

        var keyProfile = missingKey with { PrivateKeyPath = "C:\\keys\\test.pem" };
        Assert.Empty(keyProfile.Validate());
        Assert.Contains(
            (keyProfile with { Protocol = ConnectionProtocol.Rdp }).Validate(),
            error => error.Contains("only for SSH", StringComparison.Ordinal));
        Assert.Contains(
            (keyProfile with { SshAuthentication = (SshAuthenticationKind)999 }).Validate(),
            error => error.Contains("authentication method", StringComparison.Ordinal));
    }

    private static ServerProfile ValidProfile(ConnectionProtocol protocol = ConnectionProtocol.Rdp) =>
        ServerProfile.Create(protocol) with
        {
            DisplayName = "Test server",
            HostName = "server.test",
            Username = "tester",
            OperatingSystem = RemoteOperatingSystem.Windows,
        };
}
