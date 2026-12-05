using RelayDeck.Core;
using RelayDeck.Infrastructure;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.Integration.Tests;

public sealed class KnownHostsStoreTests
{
    [Fact]
    public async Task MissingStore_ReturnsNullWithoutCreatingFile()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);

        var result = await new KnownHostsStore(paths).GetAsync("SERVER.test.", 22);

        Assert.Null(result);
        Assert.False(File.Exists(paths.KnownHostsFile));
    }

    [Fact]
    public async Task Trust_RoundTripsAndPersistsOnlyPublicIdentity()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var store = new KnownHostsStore(paths);
        var known = Known(Key("server.test", [1, 2, 3]));

        await store.SetAsync(known, null);
        var restored = await new KnownHostsStore(paths).GetAsync("server.TEST.", 22);

        Assert.Equal(known.HostKey, restored!.HostKey);
        Assert.Equal(known.TrustedAtUtc, restored.TrustedAtUtc);
        var json = await File.ReadAllTextAsync(paths.KnownHostsFile);
        Assert.Contains("schemaVersion", json, StringComparison.Ordinal);
        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("privateKey", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DuplicateOrStaleReplacement_IsRejectedWithoutOverwriting()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var store = new KnownHostsStore(paths);
        var original = Known(Key("server.test", [1, 2, 3]));
        await store.SetAsync(original, null);
        var before = await File.ReadAllTextAsync(paths.KnownHostsFile);

        await Assert.ThrowsAsync<InvalidDataException>(() => store.SetAsync(Known(Key("server.test", [4, 5, 6])), null));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.SetAsync(
            Known(Key("server.test", [4, 5, 6])),
            "SHA256:stale-review"));

        Assert.Equal(before, await File.ReadAllTextAsync(paths.KnownHostsFile));
        await store.SetAsync(Known(Key("server.test", [4, 5, 6])), original.HostKey.Fingerprint);
        Assert.Equal(
            SshHostKeyTrustDecision.Trusted,
            SshHostKeyPolicy.Evaluate(Key("server.test", [4, 5, 6]), await store.GetAsync("server.test", 22)));
    }

    [Fact]
    public async Task ConcurrentDifferentEndpoints_AreBothPreserved()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var first = new KnownHostsStore(paths);
        var second = new KnownHostsStore(paths);

        await Task.WhenAll(
            first.SetAsync(Known(Key("one.test", [1])), null),
            second.SetAsync(Known(Key("two.test", [2])), null));

        Assert.NotNull(await first.GetAsync("one.test", 22));
        Assert.NotNull(await second.GetAsync("two.test", 22));
    }

    [Fact]
    public async Task MalformedStore_IsNotSilentlyOverwritten()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        await File.WriteAllTextAsync(paths.KnownHostsFile, "{ malformed");

        await Assert.ThrowsAsync<InvalidDataException>(() => new KnownHostsStore(paths).GetAsync("server.test", 22));
        Assert.Equal("{ malformed", await File.ReadAllTextAsync(paths.KnownHostsFile));
    }

    internal static SshHostKey Key(string host, byte[] bytes, int port = 22) =>
        SshHostKey.Create(host, port, "ssh-ed25519", bytes, 256);

    internal static KnownHostKey Known(SshHostKey key) => new()
    {
        HostKey = key,
        TrustedAtUtc = new DateTimeOffset(2026, 12, 5, 0, 0, 0, TimeSpan.Zero),
    };
}

public sealed class SshHostKeyPolicyTests
{
    [Fact]
    public void UnknownTrustedAndChangedDecisions_AreStrict()
    {
        var presented = KnownHostsStoreTests.Key("server.test", [1, 2, 3]);
        var trusted = KnownHostsStoreTests.Known(presented);

        Assert.Equal(SshHostKeyTrustDecision.Unknown, SshHostKeyPolicy.Evaluate(presented, null));
        Assert.Equal(SshHostKeyTrustDecision.Trusted, SshHostKeyPolicy.Evaluate(presented, trusted));
        Assert.Equal(
            SshHostKeyTrustDecision.Changed,
            SshHostKeyPolicy.Evaluate(KnownHostsStoreTests.Key("server.test", [3, 2, 1]), trusted));
        Assert.Equal(
            SshHostKeyTrustDecision.Changed,
            SshHostKeyPolicy.Evaluate(presented with { Algorithm = "rsa-sha2-256" }, trusted));
    }
}
