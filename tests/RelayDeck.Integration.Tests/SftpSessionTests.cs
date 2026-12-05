using System.IO;
using System.Text;
using Renci.SshNet.Common;
using RelayDeck.App;
using RelayDeck.Core;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.Integration.Tests;

public sealed class SftpRemotePathTests
{
    [Theory]
    [InlineData("/", "/")]
    [InlineData("/home//tester/", "/home/tester")]
    [InlineData("/home/./tester/../tester/files", "/home/tester/files")]
    [InlineData("/../../etc/./passwd", "/etc/passwd")]
    [InlineData("/a/b/..", "/a")]
    public void Normalize_CollapsesSegmentsWithoutEscapingRoot(string input, string expected) =>
        Assert.Equal(expected, SftpRemotePath.Normalize(input));

    [Theory]
    [InlineData("relative/path")]
    [InlineData("C:\\temp\\file.txt")]
    [InlineData("/home\\tester")]
    [InlineData("")]
    [InlineData("   ")]
    public void Normalize_RejectsNonPosixOrEmptyPaths(string input) =>
        Assert.Throws<ArgumentException>(() => SftpRemotePath.Normalize(input));

    [Fact]
    public void Normalize_RejectsNulAndCombineRejectsTraversalNames()
    {
        Assert.Throws<ArgumentException>(() => SftpRemotePath.Normalize("/tmp/\0bad"));
        Assert.Throws<ArgumentException>(() => SftpRemotePath.Combine("/tmp", ".."));
        Assert.Throws<ArgumentException>(() => SftpRemotePath.Combine("/tmp", "child/file"));
        Assert.Throws<ArgumentException>(() => SftpRemotePath.Combine("/tmp", "C:\\file"));
        Assert.Equal("/tmp/file.txt", SftpRemotePath.Combine("/tmp/", "file.txt"));
    }

    [Fact]
    public void Parent_StaysAtRoot() =>
        Assert.Equal("/", SftpRemotePath.GetParent(SftpRemotePath.GetParent("/home")));
}

public sealed class SftpSessionTests
{
    [Fact]
    public async Task UnknownHostKey_BlocksUntilExplicitTrustAndUsesIndependentTransport()
    {
        var key = KnownHostsStoreTests.Key("server.test", [1, 2, 3]);
        var factory = new FakeSftpTransportFactory { PresentedKey = key };
        var store = new SftpMemoryKnownHostStore();
        await using var session = CreateSession(factory, store);

        await session.ConnectAsync();

        Assert.Equal(SessionState.Faulted, session.Descriptor.State);
        Assert.Equal(SshHostKeyTrustDecision.Unknown, session.PendingHostKeyDecision);
        Assert.True(factory.Transports.Single().Disposed);
        Assert.Contains("explicitly trust", session.Descriptor.Diagnostic, StringComparison.Ordinal);

        await session.TrustUnknownHostKeyAsync();
        await session.ConnectAsync();

        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        Assert.Equal(2, factory.Transports.Count);
        Assert.Equal(2, factory.Transports.Count(transport => transport.Credential == "disposable-test-value"));
    }

    [Fact]
    public async Task ChangedHostKey_RequiresReviewedOldFingerprintBeforeReplacement()
    {
        var oldKey = KnownHostsStoreTests.Key("server.test", [1, 2, 3]);
        var newKey = KnownHostsStoreTests.Key("server.test", [9, 8, 7]);
        var store = new SftpMemoryKnownHostStore();
        await store.SetAsync(KnownHostsStoreTests.Known(oldKey), null);
        var factory = new FakeSftpTransportFactory { PresentedKey = newKey };
        await using var session = CreateSession(factory, store);

        await session.ConnectAsync();
        Assert.Equal(SshHostKeyTrustDecision.Changed, session.PendingHostKeyDecision);
        await Assert.ThrowsAnyAsync<InvalidOperationException>(() => session.TrustChangedHostKeyAsync("SHA256:wrong-review"));

        await session.TrustChangedHostKeyAsync(oldKey.Fingerprint);
        await session.ConnectAsync();

        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        Assert.Equal(newKey, (await store.GetAsync("server.test", 22))!.HostKey);
    }

    [Fact]
    public async Task PrivateKeyMode_RequestsOnlyPassphraseAndAllowsEmptyValue()
    {
        var factory = new FakeSftpTransportFactory();
        var credentials = new SftpCredentialProvider("not-selected") { Passphrase = string.Empty };
        var profile = ValidProfile() with
        {
            SshAuthentication = SshAuthenticationKind.PrivateKey,
            PrivateKeyPath = "C:\\keys\\not-read-by-fake.pem",
        };
        await using var session = CreateSession(factory, new SftpMemoryKnownHostStore(), credentials, profile);

        await session.ConnectAsync();

        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        Assert.Equal(0, credentials.PasswordRequests);
        Assert.Equal(1, credentials.PassphraseRequests);
        Assert.Equal(string.Empty, factory.Transports.Single().Credential);
    }

    [Fact]
    public async Task Listing_NormalizesRemotePathAndPreservesSessionState()
    {
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "content"u8.ToArray());
        await using var session = CreateSession(factory, new SftpMemoryKnownHostStore());
        await session.ConnectAsync();

        var entries = await session.ListDirectoryAsync("/home/./tester/../tester");

        Assert.Equal("/home/tester", factory.Transports.Single().ListCalls.Single());
        Assert.Equal("file.txt", Assert.Single(entries).Name);
        Assert.Equal(SessionState.Connected, session.Descriptor.State);
    }

    [Fact]
    public async Task Upload_DefaultRejectsExistingRemoteFileWithoutChangingBytes()
    {
        using var directory = new TemporaryDirectory();
        var local = await CreateLocalFileAsync(directory, "new.txt", "replacement");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "original"u8.ToArray());
        await using var session = await ConnectedSession(factory);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            session.UploadAsync(local, "/home/tester/file.txt"));

        Assert.Contains("Confirm overwrite", exception.Message, StringComparison.Ordinal);
        Assert.Equal("original", Encoding.UTF8.GetString(factory.Files["/home/tester/file.txt"]));
        Assert.Empty(factory.Transports.Single().UploadCalls);
    }

    [Fact]
    public async Task Upload_OverwriteReportsProgressAndRefreshesBytes()
    {
        using var directory = new TemporaryDirectory();
        var local = await CreateLocalFileAsync(directory, "new.txt", "replacement");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "old"u8.ToArray());
        await using var session = await ConnectedSession(factory);
        var progress = new List<SftpTransferProgress>();

        await session.UploadAsync(
            local,
            "/home/tester/file.txt",
            overwrite: true,
            progress: new InlineProgress<SftpTransferProgress>(progress.Add));

        Assert.Equal("replacement", Encoding.UTF8.GetString(factory.Files["/home/tester/file.txt"]));
        var upload = Assert.Single(factory.Transports.Single().UploadCalls);
        Assert.Equal("/home/tester/file.txt", upload.RemotePath);
        Assert.True(upload.Overwrite);
        Assert.Equal(0, progress.First().TransferredBytes);
        Assert.Equal(11, progress.Last().TransferredBytes);
        Assert.Equal(11, progress.Last().TotalBytes);
    }

    [Fact]
    public async Task Download_DefaultRejectsExistingLocalFileWithoutChangingBytes()
    {
        using var directory = new TemporaryDirectory();
        var local = await CreateLocalFileAsync(directory, "existing.txt", "original");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "replacement"u8.ToArray());
        await using var session = await ConnectedSession(factory);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            session.DownloadAsync("/home/tester/file.txt", local));

        Assert.Contains("Confirm overwrite", exception.Message, StringComparison.Ordinal);
        Assert.Equal("original", await File.ReadAllTextAsync(local));
        Assert.Empty(factory.Transports.Single().DownloadCalls);
    }

    [Fact]
    public async Task Download_CompletionUsesTemporaryFileThenReplacesConfirmedDestination()
    {
        using var directory = new TemporaryDirectory();
        var local = await CreateLocalFileAsync(directory, "existing.txt", "original");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "complete remote content"u8.ToArray());
        await using var session = await ConnectedSession(factory);
        var progress = new List<SftpTransferProgress>();

        await session.DownloadAsync(
            "/home/tester/file.txt",
            local,
            overwrite: true,
            progress: new InlineProgress<SftpTransferProgress>(progress.Add));

        Assert.Equal("complete remote content", await File.ReadAllTextAsync(local));
        Assert.Equal(factory.Files["/home/tester/file.txt"].LongLength, progress.Last().TransferredBytes);
        Assert.Empty(Directory.GetFiles(directory.Root, "*.relaydeck-download"));
    }

    [Fact]
    public async Task CancelledDownload_RemovesTemporaryDataAndPreservesExistingDestination()
    {
        using var directory = new TemporaryDirectory();
        var local = await CreateLocalFileAsync(directory, "existing.txt", "original");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "replacement"u8.ToArray());
        factory.DownloadHandler = async (_, _, output, progress, token) =>
        {
            await output.WriteAsync(new byte[] { 9, 9, 9 }, token);
            progress?.Report(3);
            await Task.Delay(Timeout.InfiniteTimeSpan, token);
        };
        await using var session = await ConnectedSession(factory);

        var download = session.DownloadAsync("/home/tester/file.txt", local, overwrite: true);
        await factory.Transports.Single().DownloadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        session.CancelActiveTransfer();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => download);

        Assert.Equal("original", await File.ReadAllTextAsync(local));
        Assert.Empty(Directory.GetFiles(directory.Root, "*.relaydeck-download"));
    }

    [Fact]
    public async Task CancelledUpload_IsObservableAndLeavesOtherSessionConnected()
    {
        using var directory = new TemporaryDirectory();
        var local = await CreateLocalFileAsync(directory, "upload.bin", "partial-data");
        var firstFactory = new FakeSftpTransportFactory
        {
            UploadHandler = async (transport, input, remotePath, _, progress, token) =>
            {
                var buffer = new byte[4];
                var read = await input.ReadAsync(buffer, token);
                transport.Factory.Files[remotePath] = buffer[..read];
                progress?.Report(read);
                await Task.Delay(Timeout.InfiniteTimeSpan, token);
            },
        };
        var secondFactory = new FakeSftpTransportFactory();
        await using var first = await ConnectedSession(firstFactory);
        await using var second = await ConnectedSession(secondFactory);

        var upload = first.UploadAsync(local, "/home/tester/upload.bin");
        await firstFactory.Transports.Single().UploadStarted.Task.WaitAsync(TimeSpan.FromSeconds(5));
        var overlapping = Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            first.UploadAsync(local, "/home/tester/other.bin"));
        first.CancelActiveTransfer();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => upload);
        await overlapping;
        Assert.Equal(4, firstFactory.Files["/home/tester/upload.bin"].Length);
        Assert.Equal(SessionState.Connected, second.Descriptor.State);
        Assert.Empty(secondFactory.Transports.Single().UploadCalls);
    }

    [Fact]
    public async Task OperationFailure_IsActionableAndDoesNotLeakRawDetails()
    {
        const string canary = "raw-user raw-host /private/path disposable-test-value";
        var factory = new FakeSftpTransportFactory
        {
            ListHandler = (_, _) => throw new SftpPermissionDeniedException(canary),
        };
        await using var session = await ConnectedSession(factory);

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() => session.ListDirectoryAsync("/home/tester"));

        Assert.Contains("denied permission", exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(canary, exception.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("disposable-test-value", exception.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DisposeOneSession_DoesNotDisconnectAnother()
    {
        var firstFactory = new FakeSftpTransportFactory();
        var secondFactory = new FakeSftpTransportFactory();
        var first = await ConnectedSession(firstFactory);
        await using var second = await ConnectedSession(secondFactory);

        await first.DisposeAsync();

        Assert.True(firstFactory.Transports.Single().Disposed);
        Assert.Equal(1, firstFactory.Transports.Single().DisconnectCount);
        Assert.False(secondFactory.Transports.Single().Disposed);
        Assert.Equal(0, secondFactory.Transports.Single().DisconnectCount);
        Assert.Equal(SessionState.Connected, second.Descriptor.State);
        await second.ListDirectoryAsync("/");
    }

    private static SftpSession CreateSession(
        FakeSftpTransportFactory factory,
        IKnownHostStore store,
        SftpCredentialProvider? credentials = null,
        ServerProfile? profile = null) => new(
        profile ?? ValidProfile(),
        credentials ?? new SftpCredentialProvider("disposable-test-value"),
        store,
        factory);

    private static async Task<SftpSession> ConnectedSession(FakeSftpTransportFactory factory)
    {
        var session = CreateSession(factory, new SftpMemoryKnownHostStore());
        await session.ConnectAsync();
        Assert.Equal(SessionState.Connected, session.Descriptor.State);
        return session;
    }

    private static async Task<string> CreateLocalFileAsync(TemporaryDirectory directory, string name, string content)
    {
        var path = Path.Combine(directory.Root, name);
        await File.WriteAllTextAsync(path, content);
        return path;
    }

    internal static ServerProfile ValidProfile() => ServerProfile.Create(ConnectionProtocol.Ssh) with
    {
        DisplayName = "SFTP test",
        HostName = "server.test",
        Username = "tester",
    };
}

public sealed class SftpBrowserViewModelTests
{
    [Fact]
    public async Task Navigation_SortsDirectoriesFirstAndSupportsOpenAndUp()
    {
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/zeta.txt", [1]);
        factory.SeedFile("/home/tester/alpha/child.txt", [2]);
        factory.SeedFile("/home/tester/beta/file.txt", [3]);
        await using var session = new SftpSession(
            SftpSessionTests.ValidProfile(),
            new SftpCredentialProvider("disposable-test-value"),
            new SftpMemoryKnownHostStore(),
            factory);
        await using var viewModel = new SftpBrowserViewModel(session) { RemotePath = "/home/tester" };

        await viewModel.ConnectAsync();

        Assert.Equal(new[] { "alpha", "beta", "zeta.txt" }, viewModel.Entries.Select(entry => entry.Name));
        viewModel.SelectedEntry = viewModel.Entries.First(entry => entry.Name == "alpha");
        await viewModel.OpenSelectedAsync();
        Assert.Equal("/home/tester/alpha", viewModel.RemotePath);
        Assert.Equal("child.txt", Assert.Single(viewModel.Entries).Name);

        await viewModel.UpAsync();
        Assert.Equal("/home/tester", viewModel.RemotePath);
        Assert.Equal(3, viewModel.Entries.Count);
    }

    [Fact]
    public async Task Upload_ExistingRemoteFileRequiresUiConfirmation()
    {
        using var directory = new TemporaryDirectory();
        var local = Path.Combine(directory.Root, "file.txt");
        await File.WriteAllTextAsync(local, "replacement");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "original"u8.ToArray());
        await using var session = new SftpSession(
            SftpSessionTests.ValidProfile(),
            new SftpCredentialProvider("disposable-test-value"),
            new SftpMemoryKnownHostStore(),
            factory);
        await using var viewModel = new SftpBrowserViewModel(session) { RemotePath = "/home/tester" };
        await viewModel.ConnectAsync();
        var confirmations = 0;

        await viewModel.UploadAsync(local, () => { confirmations++; return false; });
        Assert.Equal("original", Encoding.UTF8.GetString(factory.Files["/home/tester/file.txt"]));
        Assert.Contains("not changed", viewModel.StatusMessage, StringComparison.Ordinal);

        await viewModel.UploadAsync(local, () => { confirmations++; return true; });
        Assert.Equal("replacement", Encoding.UTF8.GetString(factory.Files["/home/tester/file.txt"]));
        Assert.Equal(2, confirmations);
        Assert.True(viewModel.IsProgressVisible);
        Assert.Equal(100, viewModel.ProgressPercent);
        Assert.False(viewModel.IsTransferInProgress);
    }

    [Fact]
    public async Task Download_RequiresConfirmationAndReportsCompletion()
    {
        using var directory = new TemporaryDirectory();
        var local = Path.Combine(directory.Root, "local.txt");
        await File.WriteAllTextAsync(local, "original");
        var factory = new FakeSftpTransportFactory();
        factory.SeedFile("/home/tester/file.txt", "remote"u8.ToArray());
        await using var session = new SftpSession(
            SftpSessionTests.ValidProfile(),
            new SftpCredentialProvider("disposable-test-value"),
            new SftpMemoryKnownHostStore(),
            factory);
        await using var viewModel = new SftpBrowserViewModel(session) { RemotePath = "/home/tester" };
        await viewModel.ConnectAsync();
        viewModel.SelectedEntry = Assert.Single(viewModel.Entries);

        await viewModel.DownloadAsync(local, () => false);
        Assert.Equal("original", await File.ReadAllTextAsync(local));
        Assert.True(viewModel.CanDownload);

        await viewModel.DownloadAsync(local, () => true);
        Assert.Equal("remote", await File.ReadAllTextAsync(local));
        Assert.Contains("temporary file", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Equal(100, viewModel.ProgressPercent);
    }

    [Fact]
    public async Task FailureStatusAndDiagnostics_ContainNoRawPathsOrCredentials()
    {
        const string canary = "raw-server-error /home/private disposable-test-value";
        var factory = new FakeSftpTransportFactory
        {
            ListHandler = (_, _) => throw new SshException(canary),
        };
        var diagnostics = new RecordingDiagnostics();
        await using var session = new SftpSession(
            SftpSessionTests.ValidProfile(),
            new SftpCredentialProvider("disposable-test-value"),
            new SftpMemoryKnownHostStore(),
            factory);
        await using var viewModel = new SftpBrowserViewModel(session, diagnostics) { RemotePath = "/home/tester" };

        await viewModel.ConnectAsync();

        Assert.DoesNotContain(canary, viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.DoesNotContain("disposable-test-value", viewModel.StatusMessage, StringComparison.Ordinal);
        var record = Assert.Single(diagnostics.Records);
        Assert.Equal("sftp.operation.failed", record.EventName);
        Assert.DoesNotContain(canary, record.Detail, StringComparison.Ordinal);
        Assert.DoesNotContain("/home/tester", record.Detail, StringComparison.Ordinal);
    }

    private sealed class RecordingDiagnostics : ILocalDiagnostics
    {
        public List<(string EventName, string Detail)> Records { get; } = [];
        public Task WriteAsync(string eventName, string detail, CancellationToken cancellationToken = default)
        {
            Records.Add((eventName, detail));
            return Task.CompletedTask;
        }
    }
}

internal sealed class SftpCredentialProvider(string? password) : ISessionCredentialProvider
{
    public string? Passphrase { get; init; }
    public int PasswordRequests { get; private set; }
    public int PassphraseRequests { get; private set; }

    public Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
    {
        PasswordRequests++;
        return Task.FromResult(password);
    }

    public Task<string?> GetPrivateKeyPassphraseAsync(ServerProfile profile, CancellationToken cancellationToken)
    {
        PassphraseRequests++;
        return Task.FromResult(Passphrase);
    }
}

internal sealed class SftpMemoryKnownHostStore : IKnownHostStore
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

internal sealed class FakeSftpTransportFactory : ISftpTransportFactory
{
    public List<FakeSftpTransport> Transports { get; } = [];
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Directories { get; } = new(StringComparer.Ordinal) { "/" };
    public SshHostKey? PresentedKey { get; init; }
    public Func<FakeSftpTransport, Task>? ConnectHandler { get; init; }
    public Func<string, CancellationToken, Task<IReadOnlyList<SftpEntry>>>? ListHandler { get; init; }
    public Func<FakeSftpTransport, Stream, string, bool, IProgress<long>?, CancellationToken, Task>? UploadHandler { get; init; }
    public Func<FakeSftpTransport, string, Stream, IProgress<long>?, CancellationToken, Task>? DownloadHandler { get; set; }

    public ISftpTransport Create()
    {
        var transport = new FakeSftpTransport(this);
        Transports.Add(transport);
        return transport;
    }

    public void SeedFile(string path, byte[] content)
    {
        var normalized = SftpRemotePath.Normalize(path);
        Files[normalized] = content;
        var parent = SftpRemotePath.GetParent(normalized);
        while (true)
        {
            Directories.Add(parent);
            if (parent == "/")
            {
                break;
            }

            parent = SftpRemotePath.GetParent(parent);
        }
    }
}

internal sealed class FakeSftpTransport(FakeSftpTransportFactory factory) : ISftpTransport
{
    private bool _connected;

    public event EventHandler? TransportError;
    public FakeSftpTransportFactory Factory => factory;
    public bool IsConnected => _connected;
    public TaskCompletionSource UploadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public TaskCompletionSource DownloadStarted { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public string? Credential { get; private set; }
    public List<string> ListCalls { get; } = [];
    public List<(string RemotePath, bool Overwrite)> UploadCalls { get; } = [];
    public List<string> DownloadCalls { get; } = [];
    public int DisconnectCount { get; private set; }
    public bool Disposed { get; private set; }

    public async Task ConnectAsync(
        ServerProfile profile,
        string credential,
        Func<SshHostKey, bool> authorizeHostKey,
        CancellationToken cancellationToken)
    {
        Credential = credential;
        if (factory.PresentedKey is not null && !authorizeHostKey(factory.PresentedKey))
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

    public Task DisconnectAsync(CancellationToken cancellationToken)
    {
        DisconnectCount++;
        _connected = false;
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<SftpEntry>> ListDirectoryAsync(string path, CancellationToken cancellationToken)
    {
        ListCalls.Add(path);
        if (factory.ListHandler is not null)
        {
            return factory.ListHandler(path, cancellationToken);
        }

        if (!factory.Directories.Contains(path))
        {
            throw new SftpPathNotFoundException("raw missing directory details");
        }

        var entries = factory.Directories
            .Where(directory => directory != "/" && SftpRemotePath.GetParent(directory) == path)
            .Select(directory => new SftpEntry(directory[(directory.LastIndexOf('/') + 1)..], directory, true, 0))
            .Concat(factory.Files.Keys
                .Where(file => SftpRemotePath.GetParent(file) == path)
                .Select(file => new SftpEntry(file[(file.LastIndexOf('/') + 1)..], file, false, factory.Files[file].LongLength)))
            .ToArray();
        return Task.FromResult<IReadOnlyList<SftpEntry>>(entries);
    }

    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult(factory.Files.ContainsKey(path) || factory.Directories.Contains(path));

    public Task<long> GetFileSizeAsync(string path, CancellationToken cancellationToken) =>
        factory.Files.TryGetValue(path, out var bytes)
            ? Task.FromResult(bytes.LongLength)
            : throw new SftpPathNotFoundException("raw missing file details");

    public async Task UploadAsync(
        Stream input,
        string remotePath,
        bool overwrite,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        UploadCalls.Add((remotePath, overwrite));
        if (!overwrite && factory.Files.ContainsKey(remotePath))
        {
            throw new IOException("raw existing destination details");
        }

        UploadStarted.TrySetResult();
        if (factory.UploadHandler is not null)
        {
            await factory.UploadHandler(this, input, remotePath, overwrite, progress, cancellationToken);
            return;
        }

        using var buffer = new MemoryStream();
        await input.CopyToAsync(buffer, cancellationToken);
        factory.Files[remotePath] = buffer.ToArray();
        progress?.Report(buffer.Length);
    }

    public async Task DownloadAsync(
        string remotePath,
        Stream output,
        IProgress<long>? progress,
        CancellationToken cancellationToken)
    {
        DownloadCalls.Add(remotePath);
        DownloadStarted.TrySetResult();
        if (factory.DownloadHandler is not null)
        {
            await factory.DownloadHandler(this, remotePath, output, progress, cancellationToken);
            return;
        }

        if (!factory.Files.TryGetValue(remotePath, out var bytes))
        {
            throw new SftpPathNotFoundException("raw missing file details");
        }

        await output.WriteAsync(bytes, cancellationToken);
        progress?.Report(bytes.LongLength);
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        _connected = false;
        return ValueTask.CompletedTask;
    }

    public void EmitTransportError() => TransportError?.Invoke(this, EventArgs.Empty);
}
