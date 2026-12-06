using System.Windows.Threading;
using RelayDeck.Core;
using RelayDeck.Protocols.Rdp;

namespace RelayDeck.Integration.Tests;

public sealed class RdpSessionTests
{
    private static readonly TimeSpan OperationTimeout = TimeSpan.FromSeconds(10);

    [Fact]
    public Task DismissedCredentialPrompt_ReturnsToDisconnectedAndAllowsRetries() =>
        RunOnStaThreadAsync(async () =>
        {
            var credentials = new CancelledCredentialProvider();
            await using var session = CreateSession(credentials);
            var host = Assert.IsType<RdpClientHost>(session.View.Child);

            for (var attempt = 0; attempt < 2; attempt++)
            {
                await AssertCancelledAsync(() => session.ConnectAsync());
                AssertDisconnectedBeforeActivation(session, host);
            }

            await session.DisconnectAsync().WaitAsync(OperationTimeout);
            await AssertCancelledAsync(() => session.ReconnectAsync());

            Assert.Equal(3, credentials.RequestCount);
            AssertDisconnectedBeforeActivation(session, host);
        });

    [Fact]
    public Task CancelledCredentialWait_ReleasesLifecycleGateForDisconnect() =>
        RunOnStaThreadAsync(async () =>
        {
            var credentials = new PendingCredentialProvider();
            await using var session = CreateSession(credentials);
            var host = Assert.IsType<RdpClientHost>(session.View.Child);
            using var cancellation = new CancellationTokenSource();

            var connect = session.ConnectAsync(cancellation.Token);
            await credentials.Requested.Task.WaitAsync(OperationTimeout);
            await cancellation.CancelAsync();

            await AssertCancelledAsync(() => connect);
            AssertDisconnectedBeforeActivation(session, host);

            await session.DisconnectAsync().WaitAsync(OperationTimeout);
            AssertDisconnectedBeforeActivation(session, host);
        });

    [Fact]
    public Task ConcurrentCancelledOperations_AreSerializedAndRemainDisconnected() =>
        RunOnStaThreadAsync(async () =>
        {
            var credentials = new QueuedCancelledCredentialProvider();
            await using var session = CreateSession(credentials);
            var host = Assert.IsType<RdpClientHost>(session.View.Child);

            var connect = session.ConnectAsync();
            await credentials.FirstRequestStarted.Task.WaitAsync(OperationTimeout);
            var duplicateConnect = session.ConnectAsync();
            var reconnect = session.ReconnectAsync();
            credentials.ReleaseFirstRequest.TrySetResult();

            await AssertCancelledAsync(() => connect);
            await AssertCancelledAsync(() => duplicateConnect);
            await AssertCancelledAsync(() => reconnect);
            await session.DisconnectAsync().WaitAsync(OperationTimeout);

            Assert.Equal(3, credentials.RequestCount);
            AssertDisconnectedBeforeActivation(session, host);
        });

    [Fact]
    public Task DisposeAfterCancellation_IsRepeatableWithoutActivatingClient() =>
        RunOnStaThreadAsync(async () =>
        {
            var session = CreateSession(new CancelledCredentialProvider());
            var host = Assert.IsType<RdpClientHost>(session.View.Child);
            await AssertCancelledAsync(() => session.ConnectAsync());

            await session.DisposeAsync().AsTask().WaitAsync(OperationTimeout);
            await session.DisposeAsync().AsTask().WaitAsync(OperationTimeout);

            Assert.True(host.IsDisposed);
            Assert.False(host.IsHandleCreated);
            Assert.Null(session.View.Child);
            Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
            await Assert.ThrowsAsync<ObjectDisposedException>(() => session.ConnectAsync());
        });

    [Fact]
    public Task DisposeDuringCredentialWait_CancelsConnectAndCompletesCleanup() =>
        RunOnStaThreadAsync(async () =>
        {
            var credentials = new DismissablePendingCredentialProvider();
            var session = CreateSession(credentials);
            var host = Assert.IsType<RdpClientHost>(session.View.Child);
            var connect = session.ConnectAsync();
            await credentials.Requested.Task.WaitAsync(OperationTimeout);

            var dispose = session.DisposeAsync().AsTask();
            try
            {
                await AssertCancelledAsync(() => connect);
                await dispose.WaitAsync(OperationTimeout);
                Assert.True(host.IsDisposed);
                AssertDisconnectedBeforeActivation(session, host);
            }
            finally
            {
                credentials.DismissPrompt.TrySetResult();
                await dispose.WaitAsync(OperationTimeout);
            }
        });

    [Fact]
    public Task ConcurrentDisposeDuringCredentialWait_SharesTheSameCleanup() =>
        RunOnStaThreadAsync(async () =>
        {
            var credentials = new DismissablePendingCredentialProvider();
            var session = CreateSession(credentials);
            var host = Assert.IsType<RdpClientHost>(session.View.Child);
            var connect = session.ConnectAsync();
            await credentials.Requested.Task.WaitAsync(OperationTimeout);

            var firstDispose = session.DisposeAsync().AsTask();
            var secondDispose = session.DisposeAsync().AsTask();
            try
            {
                Assert.Same(firstDispose, secondDispose);
                await AssertCancelledAsync(() => connect);
                await Task.WhenAll(firstDispose, secondDispose).WaitAsync(OperationTimeout);
                Assert.True(host.IsDisposed);
                AssertDisconnectedBeforeActivation(session, host);
            }
            finally
            {
                credentials.DismissPrompt.TrySetResult();
                await firstDispose.WaitAsync(OperationTimeout);
            }
        });

    private static async Task AssertCancelledAsync(Func<Task> operation) =>
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => operation().WaitAsync(OperationTimeout));

    private static void AssertDisconnectedBeforeActivation(RdpSession session, RdpClientHost host)
    {
        Assert.Equal(SessionState.Disconnected, session.Descriptor.State);
        Assert.False(host.IsHandleCreated, "A cancelled credential prompt must not activate the RDP ActiveX control.");
    }

    private static RdpSession CreateSession(ISessionCredentialProvider credentials) => new(
        ServerProfile.Create(ConnectionProtocol.Rdp) with
        {
            DisplayName = "RDP lifecycle test",
            HostName = "rdp-lifecycle.invalid",
            Username = "tester",
        },
        credentials);

    private static Task RunOnStaThreadAsync(Func<Task> test)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            _ = dispatcher.InvokeAsync(async () =>
            {
                try
                {
                    await test().ConfigureAwait(true);
                    completion.TrySetResult();
                }
                catch (Exception exception)
                {
                    completion.TrySetException(exception);
                }
                finally
                {
                    dispatcher.InvokeShutdown();
                }
            });

            try
            {
                Dispatcher.Run();
            }
            catch (Exception exception)
            {
                completion.TrySetException(exception);
            }
        })
        {
            IsBackground = true,
            Name = "RelayDeck RDP lifecycle test STA",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task.WaitAsync(OperationTimeout);
    }

    private sealed class CancelledCredentialProvider : ISessionCredentialProvider
    {
        public int RequestCount { get; private set; }

        public Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
        {
            RequestCount++;
            return Task.FromResult<string?>(null);
        }
    }

    private sealed class PendingCredentialProvider : ISessionCredentialProvider
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
        {
            Requested.TrySetResult();
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return null;
        }
    }

    private sealed class DismissablePendingCredentialProvider : ISessionCredentialProvider
    {
        public TaskCompletionSource Requested { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource DismissPrompt { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
        {
            using var registration = cancellationToken.Register(() => DismissPrompt.TrySetCanceled(cancellationToken));
            Requested.TrySetResult();
            await DismissPrompt.Task;
            return null;
        }
    }

    private sealed class QueuedCancelledCredentialProvider : ISessionCredentialProvider
    {
        private int _requestCount;

        public TaskCompletionSource FirstRequestStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource ReleaseFirstRequest { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int RequestCount => _requestCount;

        public async Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
        {
            var request = Interlocked.Increment(ref _requestCount);
            if (request == 1)
            {
                FirstRequestStarted.TrySetResult();
                await ReleaseFirstRequest.Task.WaitAsync(cancellationToken);
            }

            return null;
        }
    }
}
