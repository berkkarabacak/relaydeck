using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class TransientIoRetryTests
{
    [Fact]
    public async Task TransientFailures_AreRetriedUntilSuccess()
    {
        var attempts = 0;

        await VersionedJsonFile.RetryTransientIoAsync(
            _ =>
            {
                attempts++;
                if (attempts < 3)
                {
                    throw new IOException("Simulated transient lock.");
                }

                return Task.CompletedTask;
            },
            CancellationToken.None);

        Assert.Equal(3, attempts);
    }

    [Fact]
    public async Task PersistentFailure_IsNotRetriedIndefinitely()
    {
        var attempts = 0;

        await Assert.ThrowsAsync<IOException>(() => VersionedJsonFile.RetryTransientIoAsync(
            _ =>
            {
                attempts++;
                throw new IOException("Simulated persistent lock.");
            },
            CancellationToken.None));

        Assert.Equal(5, attempts);
    }

    [Fact]
    public async Task Cancellation_StopsRetryDelay()
    {
        using var cancellation = new CancellationTokenSource();
        var attempts = 0;

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => VersionedJsonFile.RetryTransientIoAsync(
            _ =>
            {
                attempts++;
                cancellation.Cancel();
                throw new IOException("Simulated lock while cancellation is requested.");
            },
            cancellation.Token));

        Assert.Equal(1, attempts);
    }
}
