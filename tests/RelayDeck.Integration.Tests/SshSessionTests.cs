using System.Text;
using Renci.SshNet.Common;
using RelayDeck.Core;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.Integration.Tests;

public sealed class SshSessionTests
{
    [Fact]
    public async Task TrustedConnection_SupportsIsolatedOutputInputResizeAndDisconnect()
    {
        var key = KnownHostsStoreTests.Key("server.test", [1, 2, 3]);
        var store = new MemoryKnownHostStore();
        await store.SetAsync(KnownHostsStoreTests.Known(key), null);
        var factory = new FakeTransportFactory { PresentedKey = key };
        var credentials = new PasswordProvider("disposable-test-value");
        await using var session = CreateSession(factory, store, credentials);
        SshOutputEventArgs? received = null;
        session.OutputReceived += (_, args) => received = args;

        await session.ConnectAsync();
        var transport = factory.Transports.Single();
        transport.EmitOutput([0x1b, 0x5b, 0x33, 0x32, 0x6d, 0x41]);
        await session.WriteAsync(Encoding.UTF8.GetBytes("echo test\n"));
        await session.ResizeAsync(120, 40, 960, 640);

        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        Assert.Equal(session.Descriptor.SessionId, received!.SessionId);
        Assert.Equal(new byte[] { 0x1b, 0x5b, 0x33, 0x32, 0x6d, 0x41 }, received.Data.ToArray());
        Assert.Equal("echo test\n", Encoding.UTF8.GetString(transport.Written.Single()));
        Assert.Equal((120u, 40u, 960u, 640u), transport.LastResize);

        await session.DisconnectAsync();
        Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
        Assert.Equal(1, transport.DisconnectCount);
        Assert.True(transport.Disposed);
    }

    [Fact]
    public async Task UnknownKey_BlocksThenRequiresExplicitTrustBeforeReconnect()
    {
        var key = KnownHostsStoreTests.Key("server.test", [1, 2, 3]);
        var factory = new FakeTransportFactory { PresentedKey = key };
        var store = new MemoryKnownHostStore();
        var credentials = new PasswordProvider("disposable-test-value");
        await using var session = CreateSession(factory, store, credentials);

        await session.ConnectAsync();

        Assert.Equal(SessionState.Faulted, session.Descriptor.State);
        Assert.Equal(SshHostKeyTrustDecision.Unknown, session.PendingHostKeyDecision);
        Assert.Equal(key, session.PendingHostKey);
        Assert.True(factory.Transports.Single().Disposed);
        Assert.Contains("explicitly trust", session.Descriptor.Diagnostic, StringComparison.Ordinal);

        await session.TrustUnknownHostKeyAsync();
        Assert.Null(session.PendingHostKey);
        await session.ReconnectAsync();

        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        Assert.Equal(2, factory.Transports.Count);
        Assert.Equal(2, credentials.RequestCount);
    }

    [Fact]
    public async Task ChangedKey_BlocksAndReplacementRequiresReviewedOldFingerprint()
    {
        var oldKey = KnownHostsStoreTests.Key("server.test", [1, 2, 3]);
        var newKey = KnownHostsStoreTests.Key("server.test", [9, 8, 7]);
        var store = new MemoryKnownHostStore();
        await store.SetAsync(KnownHostsStoreTests.Known(oldKey), null);
        var factory = new FakeTransportFactory { PresentedKey = newKey };
        await using var session = CreateSession(factory, store, new PasswordProvider("disposable-test-value"));

        await session.ConnectAsync();

        Assert.Equal(SshHostKeyTrustDecision.Changed, session.PendingHostKeyDecision);
        Assert.Equal(oldKey, session.PendingTrustedHostKey!.HostKey);
        Assert.Contains("has changed", session.Descriptor.Diagnostic, StringComparison.Ordinal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => session.TrustChangedHostKeyAsync("SHA256:wrong-review"));

        await session.TrustChangedHostKeyAsync(oldKey.Fingerprint);
        await session.ReconnectAsync();

        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        Assert.Equal(newKey, (await store.GetAsync("server.test", 22))!.HostKey);
    }

    [Fact]
    public async Task AuthenticationFailure_UsesSanitizedActionableDiagnostic()
    {
        var factory = new FakeTransportFactory
        {
            ConnectHandler = _ => throw new SshAuthenticationException("raw server authentication detail"),
        };
        await using var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider("disposable-test-value"));

        await session.ConnectAsync();

        Assert.Equal(SessionState.Faulted, session.Descriptor.State);
        Assert.Equal("SSH authentication failed. Check the username and password, then retry.", session.Descriptor.Diagnostic);
        Assert.DoesNotContain("raw server", session.Descriptor.Diagnostic, StringComparison.Ordinal);
        Assert.DoesNotContain("disposable-test-value", session.Descriptor.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task CancelledCredentialPrompt_DoesNotCreateTransport()
    {
        var factory = new FakeTransportFactory();
        await using var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider(null));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => session.ConnectAsync());

        Assert.Empty(factory.Transports);
        Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
    }

    [Fact]
    public async Task CancelledConnection_DisposesAttemptAndReturnsToDisconnected()
    {
        var factory = new FakeTransportFactory
        {
            ConnectHandler = async transport =>
            {
                transport.ConnectStarted.TrySetResult();
                await Task.Delay(Timeout.InfiniteTimeSpan, transport.ConnectToken);
            },
        };
        await using var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider("disposable-test-value"));
        using var cancellation = new CancellationTokenSource();

        var connect = session.ConnectAsync(cancellation.Token);
        await factory.Transports.Single().ConnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => connect);

        Assert.True(factory.Transports.Single().Disposed);
        Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
    }

    [Fact]
    public async Task RemoteDisconnectAndTransportError_AreFaultedWithoutRawExceptionDetails()
    {
        var factory = new FakeTransportFactory();
        await using var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider("disposable-test-value"));
        await session.ConnectAsync();

        factory.Transports.Single().RemoteDisconnect();
        Assert.Equal(SessionState.Faulted, session.Descriptor.State);
        Assert.Contains("remote SSH host closed", session.Descriptor.Diagnostic, StringComparison.Ordinal);

        await session.ReconnectAsync();
        factory.Transports.Last().TransportFailure();
        Assert.Equal(SessionState.Faulted, session.Descriptor.State);
        Assert.Contains("transport reported an error", session.Descriptor.Diagnostic, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaleTransportOutput_CannotLeakIntoReconnectedSession()
    {
        var factory = new FakeTransportFactory();
        await using var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider("disposable-test-value"));
        var outputs = new List<byte[]>();
        session.OutputReceived += (_, args) => outputs.Add(args.Data.ToArray());
        await session.ConnectAsync();
        var stale = factory.Transports.Single();
        await session.ReconnectAsync();

        stale.EmitOutput([1]);
        factory.Transports.Last().EmitOutput([2]);

        Assert.Single(outputs);
        Assert.Equal([2], outputs.Single());
    }

    [Fact]
    public async Task ConcurrentConnects_CreateOnlyOneAttempt()
    {
        var factory = new FakeTransportFactory
        {
            ConnectHandler = async transport =>
            {
                transport.ConnectStarted.TrySetResult();
                await transport.ConnectGate.Task;
            },
        };
        await using var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider("disposable-test-value"));

        var first = session.ConnectAsync();
        await factory.Transports.Single().ConnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var second = session.ConnectAsync();
        factory.Transports.Single().ConnectGate.TrySetResult();
        await Task.WhenAll(first, second);

        Assert.Single(factory.Transports);
        Assert.Equal(SessionState.Connected, session.Descriptor.State);
    }

    [Fact]
    public async Task ConcurrentDispose_AwaitsTheSameCleanup()
    {
        var factory = new FakeTransportFactory();
        var session = CreateSession(factory, new MemoryKnownHostStore(), new PasswordProvider("disposable-test-value"));
        await session.ConnectAsync();
        var transport = factory.Transports.Single();
        transport.UseDisconnectGate = true;

        var first = session.DisposeAsync().AsTask();
        var second = session.DisposeAsync().AsTask();
        await transport.DisconnectStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Same(first, second);
        Assert.False(first.IsCompleted);
        Assert.False(transport.Disposed);
        transport.DisconnectGate.TrySetResult();
        await Task.WhenAll(first, second);

        Assert.True(transport.Disposed);
        Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
    }

    private static SshSession CreateSession(
        FakeTransportFactory factory,
        IKnownHostStore store,
        PasswordProvider credentials) => new(ValidProfile(), credentials, store, factory);

    private static ServerProfile ValidProfile() => ServerProfile.Create(ConnectionProtocol.Ssh) with
    {
        DisplayName = "SSH test",
        HostName = "server.test",
        Username = "tester",
    };

    private sealed class PasswordProvider(string? password) : ISessionCredentialProvider
    {
        public int RequestCount { get; private set; }

        public Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult(password);
        }
    }

    private sealed class MemoryKnownHostStore : IKnownHostStore
    {
        private readonly Dictionary<(string Host, int Port), KnownHostKey> _keys = new();

        public Task<KnownHostKey?> GetAsync(string hostName, int port, CancellationToken cancellationToken = default)
        {
            _keys.TryGetValue((SshHostKey.NormalizeHostName(hostName), port), out var key);
            return Task.FromResult(key);
        }

        public Task SetAsync(KnownHostKey trustedKey, string? expectedCurrentFingerprint, CancellationToken cancellationToken = default)
        {
            var endpoint = (trustedKey.HostKey.HostName, trustedKey.HostKey.Port);
            _keys.TryGetValue(endpoint, out var current);
            if (expectedCurrentFingerprint is null && current is not null)
            {
                throw new InvalidDataException("Existing key requires changed-key review.");
            }

            if (expectedCurrentFingerprint is not null
                && (current is null || !current.HostKey.HasFingerprint(expectedCurrentFingerprint)))
            {
                throw new InvalidDataException("The reviewed key no longer matches.");
            }

            _keys[endpoint] = trustedKey;
            return Task.CompletedTask;
        }
    }

    private sealed class FakeTransportFactory : ISshTransportFactory
    {
        public List<FakeTransport> Transports { get; } = [];
        public SshHostKey? PresentedKey { get; init; }
        public Func<FakeTransport, Task>? ConnectHandler { get; init; }

        public ISshTransport Create()
        {
            var transport = new FakeTransport(this);
            Transports.Add(transport);
            return transport;
        }
    }

    private sealed class FakeTransport(FakeTransportFactory factory) : ISshTransport
    {
        private Func<SshHostKey, bool>? _authorize;
        private bool _connected;

        public event EventHandler<byte[]>? OutputReceived;
        public event EventHandler? Disconnected;
        public event EventHandler? TransportError;

        public TaskCompletionSource ConnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ConnectGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DisconnectStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DisconnectGate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public CancellationToken ConnectToken { get; private set; }
        public List<byte[]> Written { get; } = [];
        public (uint Columns, uint Rows, uint Width, uint Height) LastResize { get; private set; }
        public int DisconnectCount { get; private set; }
        public bool Disposed { get; private set; }
        public bool UseDisconnectGate { get; set; }

        public async Task ConnectAsync(
            ServerProfile profile,
            string password,
            Func<SshHostKey, bool> authorizeHostKey,
            CancellationToken cancellationToken)
        {
            _authorize = authorizeHostKey;
            ConnectToken = cancellationToken;
            if (factory.PresentedKey is not null && !_authorize(factory.PresentedKey))
            {
                throw new SshConnectionException("host key rejected");
            }

            if (factory.ConnectHandler is not null)
            {
                await factory.ConnectHandler(this);
            }

            cancellationToken.ThrowIfCancellationRequested();
            _connected = true;
        }

        public async Task DisconnectAsync(CancellationToken cancellationToken)
        {
            DisconnectCount++;
            DisconnectStarted.TrySetResult();
            if (UseDisconnectGate)
            {
                await DisconnectGate.Task;
            }

            _connected = false;
        }

        public Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
        {
            if (!_connected)
            {
                throw new InvalidOperationException("Not connected.");
            }

            Written.Add(data.ToArray());
            return Task.CompletedTask;
        }

        public Task ResizeAsync(uint columns, uint rows, uint width, uint height, CancellationToken cancellationToken)
        {
            LastResize = (columns, rows, width, height);
            return Task.CompletedTask;
        }

        public ValueTask DisposeAsync()
        {
            Disposed = true;
            _connected = false;
            return ValueTask.CompletedTask;
        }

        public void EmitOutput(byte[] data) => OutputReceived?.Invoke(this, data);
        public void RemoteDisconnect() => Disconnected?.Invoke(this, EventArgs.Empty);
        public void TransportFailure() => TransportError?.Invoke(this, EventArgs.Empty);
    }
}
