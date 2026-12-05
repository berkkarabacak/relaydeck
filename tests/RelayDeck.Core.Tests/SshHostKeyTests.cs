using System.Text.Json;
using RelayDeck.Core;

namespace RelayDeck.Core.Tests;

public sealed class SshHostKeyTests
{
    [Fact]
    public void Create_NormalizesEndpointAndComputesStandardSha256Fingerprint()
    {
        var key = SshHostKey.Create("Example.TEST.", 22, "ssh-ed25519", [1, 2, 3, 4], 256);

        Assert.Equal("example.test", key.HostName);
        Assert.StartsWith("SHA256:", key.Fingerprint);
        Assert.Equal(SshHostKey.ComputeFingerprint([1, 2, 3, 4]), key.Fingerprint);
        Assert.Empty(key.Validate());
        Assert.True(key.HasFingerprint(key.Fingerprint));
    }

    [Fact]
    public void Validation_RejectsTamperedFingerprintAndInvalidKey()
    {
        var key = SshHostKey.Create("server.test", 22, "ssh-ed25519", [1, 2, 3], 256);
        var tampered = key with { Fingerprint = "SHA256:AAAA" };
        var invalid = key with { PublicKey = "not base64" };

        Assert.Contains(tampered.Validate(), error => error.Contains("fingerprint", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(invalid.Validate(), error => error.Contains("base64", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void KnownHostSerialization_ContainsNoCredentialFields()
    {
        var known = new KnownHostKey
        {
            HostKey = SshHostKey.Create("server.test", 22, "ssh-ed25519", [1, 2, 3], 256),
            TrustedAtUtc = DateTimeOffset.UtcNow,
        };

        var json = JsonSerializer.Serialize(known);

        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("passphrase", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("privateKey", json, StringComparison.OrdinalIgnoreCase);
    }
}
