using System.Text;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class LocalDiagnosticLogTests
{
    private const string PasswordCanary = "rd-021-password-canary-not-a-secret";
    private const string TokenCanary = "rd-021-token-canary-not-a-secret";
    private const string PathCanary = "rd-021-path-canary-not-a-secret";

    [Fact]
    public async Task Log_RedactsSecretAssignmentsAuthorizationAndSensitivePaths()
    {
        using var directory = new TemporaryDirectory();
        var log = new LocalDiagnosticLog(new RelayDeckDataPaths(directory.Root));
        var detail = $"password = \"{PasswordCanary}\" token={TokenCanary} Bearer abc.def.ghi " +
            $"\"password\":\"{PasswordCanary}\" \"C:\\Users\\{PathCanary} With Spaces\\key.pem\" " +
            $"C:\\Users\\{PathCanary}\\key.pem \\\\server\\{PathCanary}\\share /home/{PathCanary}/key.pem";

        await log.WriteAsync("configuration.test", detail);
        var text = await File.ReadAllTextAsync(Path.Combine(directory.Root, "logs", "relaydeck.log"));

        Assert.Contains("configuration.test", text, StringComparison.Ordinal);
        Assert.Contains("<redacted>", text, StringComparison.Ordinal);
        Assert.Contains("<authorization-redacted>", text, StringComparison.Ordinal);
        Assert.Contains("<path>", text, StringComparison.Ordinal);
        Assert.DoesNotContain(PasswordCanary, text, StringComparison.Ordinal);
        Assert.DoesNotContain(TokenCanary, text, StringComparison.Ordinal);
        Assert.DoesNotContain(PathCanary, text, StringComparison.Ordinal);
    }

    [Fact]
    public void Redaction_RemovesMultilineKeyMaterialAndBoundsDetails()
    {
        const string fakeKeyMaterial = "-----BEGIN OPENSSH PRIVATE KEY-----\nrd-021-fake-key-material-not-a-secret\n-----END OPENSSH PRIVATE KEY-----";
        var detail = fakeKeyMaterial + "\npassphrase: 'rd-021-passphrase-canary-not-a-secret'\n" + new string('x', 4000);

        var redacted = LocalDiagnosticLog.Redact(detail);

        Assert.DoesNotContain("PRIVATE KEY", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("rd-021-fake-key-material", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain("rd-021-passphrase-canary", redacted, StringComparison.Ordinal);
        Assert.DoesNotContain('\n', redacted);
        Assert.EndsWith("<truncated>", redacted, StringComparison.Ordinal);
        Assert.True(redacted.Length <= 2100);
    }

    [Fact]
    public async Task LogFiles_AreBoundedAndConcurrentWritesRemainReadable()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var log = new LocalDiagnosticLog(paths);
        await Task.WhenAll(Enumerable.Range(0, 20).Select(index =>
            log.WriteAsync("concurrent.test", $"Disposable event {index}")));

        var logPath = Path.Combine(paths.LogsDirectory, "relaydeck.log");
        var lines = (await File.ReadAllLinesAsync(logPath)).Where(line => line.Length > 0).ToArray();
        Assert.Equal(20, lines.Length);
        Assert.All(lines, line => Assert.Contains("concurrent.test", line, StringComparison.Ordinal));

        for (var index = 0; index < 500; index++)
        {
            await log.WriteAsync("rotation.test", new string('r', 1200));
        }

        var currentLength = new FileInfo(logPath).Length;
        var previousPath = Path.Combine(paths.LogsDirectory, "relaydeck.previous.log");
        var previousLength = new FileInfo(previousPath).Length;
        Assert.True(currentLength <= LocalDiagnosticLog.MaximumLogBytes);
        Assert.True(previousLength <= LocalDiagnosticLog.MaximumLogBytes);
        Assert.True(currentLength + previousLength <= 2 * LocalDiagnosticLog.MaximumLogBytes);
        Assert.DoesNotContain("\0", await File.ReadAllTextAsync(logPath), StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoggingFailure_IsBestEffortAndDoesNotInterruptTheCaller()
    {
        using var directory = new TemporaryDirectory();
        var blockingFile = Path.Combine(directory.Root, "logs");
        await File.WriteAllTextAsync(blockingFile, "not a directory");
        var log = new LocalDiagnosticLog(new RelayDeckDataPaths(directory.Root));

        await log.WriteAsync("best-effort.test", PasswordCanary);

        Assert.Equal("not a directory", await File.ReadAllTextAsync(blockingFile, Encoding.UTF8));
    }
}
