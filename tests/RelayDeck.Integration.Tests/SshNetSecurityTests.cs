using Renci.SshNet;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.Integration.Tests;

public sealed class SshNetSecurityTests
{
    [Fact]
    public void SecureDefaults_RemoveLegacyAlgorithmsWithoutNetworkAccess()
    {
        using var authentication = new PasswordAuthenticationMethod("tester", "disposable-test-value");
        var connection = new ConnectionInfo("server.test", 22, "tester", authentication);

        SshNetSecurity.ApplySecureDefaults(connection);

        Assert.Equal(TimeSpan.FromSeconds(30), connection.Timeout);
        Assert.DoesNotContain("3des-cbc", connection.Encryptions.Keys);
        Assert.DoesNotContain(connection.Encryptions.Keys, name => name.EndsWith("-cbc", StringComparison.Ordinal));
        Assert.DoesNotContain(connection.HmacAlgorithms.Keys, name => name.StartsWith("hmac-sha1", StringComparison.Ordinal));
        Assert.DoesNotContain("diffie-hellman-group1-sha1", connection.KeyExchangeAlgorithms.Keys);
        Assert.DoesNotContain("ssh-rsa", connection.HostKeyAlgorithms.Keys);
        Assert.Contains("ssh-ed25519", connection.HostKeyAlgorithms.Keys);
        Assert.True(connection.Encryptions.Count > 0);
        Assert.True(connection.HmacAlgorithms.Count > 0);
        Assert.True(connection.KeyExchangeAlgorithms.Count > 0);
    }
}
