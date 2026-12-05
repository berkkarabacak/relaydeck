using System.Security.Cryptography;
using Renci.SshNet;
using RelayDeck.Core;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.Integration.Tests;

public sealed class SshNetAuthenticationTests
{
    [Fact]
    public void PasswordMode_CreatesPasswordAuthentication()
    {
        var profile = ValidProfile(null) with { SshAuthentication = SshAuthenticationKind.Password };

        var methods = SshNetAuthentication.Create(profile, "disposable-test-value");

        Assert.IsType<PasswordAuthenticationMethod>(Assert.Single(methods));
        SshNetAuthentication.Dispose(methods);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task GeneratedRsaKey_LoadsWithMatchingPassphrase(bool encrypted)
    {
        using var directory = new TemporaryDirectory();
        const string passphrase = "temporary-generated-key-passphrase";
        var path = Path.Combine(directory.Root, encrypted ? "encrypted.pem" : "unencrypted.pem");
        using (var rsa = RSA.Create(2048))
        {
            var pem = encrypted
                ? rsa.ExportEncryptedPkcs8PrivateKeyPem(
                    passphrase,
                    new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 20_000))
                : rsa.ExportPkcs8PrivateKeyPem();
            await File.WriteAllTextAsync(path, pem);
        }

        var methods = SshNetAuthentication.Create(
            ValidProfile(path),
            encrypted ? passphrase : string.Empty);

        Assert.IsType<PrivateKeyAuthenticationMethod>(Assert.Single(methods));
        SshNetAuthentication.Dispose(methods);
    }

    [Fact]
    public async Task GeneratedEncryptedKey_RejectsWrongPassphraseWithoutEchoingIt()
    {
        using var directory = new TemporaryDirectory();
        const string correctPassphrase = "temporary-correct-passphrase";
        const string wrongPassphrase = "temporary-wrong-passphrase";
        var path = Path.Combine(directory.Root, "encrypted.pem");
        using (var rsa = RSA.Create(2048))
        {
            await File.WriteAllTextAsync(
                path,
                rsa.ExportEncryptedPkcs8PrivateKeyPem(
                    correctPassphrase,
                    new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 20_000)));
        }

        var exception = Assert.Throws<SshPrivateKeyException>(() =>
            SshNetAuthentication.Create(ValidProfile(path), wrongPassphrase));

        Assert.Equal(SshPrivateKeyFailure.Invalid, exception.Failure);
        Assert.DoesNotContain(wrongPassphrase, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(correctPassphrase, exception.Message, StringComparison.Ordinal);
        Assert.Contains("key format and passphrase", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task MalformedKey_ReturnsSanitizedInvalidKeyFailure()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Root, "malformed.pem");
        await File.WriteAllTextAsync(path, "-----BEGIN PRIVATE KEY-----\nnot-a-key\n-----END PRIVATE KEY-----");

        var exception = Assert.Throws<SshPrivateKeyException>(() =>
            SshNetAuthentication.Create(ValidProfile(path), string.Empty));

        Assert.Equal(SshPrivateKeyFailure.Invalid, exception.Failure);
        Assert.Equal(
            "The SSH private key could not be loaded. Check the key format and passphrase, then retry.",
            exception.Message);
    }

    [Fact]
    public void MissingKey_ReturnsSpecificFailure()
    {
        using var directory = new TemporaryDirectory();
        var path = Path.Combine(directory.Root, "missing.pem");

        var exception = Assert.Throws<SshPrivateKeyException>(() =>
            SshNetAuthentication.Create(ValidProfile(path), string.Empty));

        Assert.Equal(SshPrivateKeyFailure.Missing, exception.Failure);
        Assert.DoesNotContain(path, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void DirectoryInsteadOfKey_ReturnsAccessFailure()
    {
        using var directory = new TemporaryDirectory();

        var exception = Assert.Throws<SshPrivateKeyException>(() =>
            SshNetAuthentication.Create(ValidProfile(directory.Root), string.Empty));

        Assert.Equal(SshPrivateKeyFailure.Inaccessible, exception.Failure);
        Assert.DoesNotContain(directory.Root, exception.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Dispose_ReleasesEveryAuthenticationMethod()
    {
        var first = new TrackingDisposable();
        var second = new TrackingDisposable();

        SshNetAuthentication.Dispose([first, second]);

        Assert.Equal(1, first.DisposeCount);
        Assert.Equal(1, second.DisposeCount);
    }

    private static ServerProfile ValidProfile(string? keyPath) => ServerProfile.Create(ConnectionProtocol.Ssh) with
    {
        DisplayName = "SSH key test",
        HostName = "server.test",
        Username = "tester",
        PrivateKeyPath = keyPath,
        SshAuthentication = keyPath is null ? SshAuthenticationKind.Password : SshAuthenticationKind.PrivateKey,
    };

    private sealed class TrackingDisposable : IDisposable
    {
        internal int DisposeCount { get; private set; }
        public void Dispose() => DisposeCount++;
    }
}
