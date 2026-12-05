using RelayDeck.App;
using RelayDeck.Core;
using RelayDeck.Infrastructure;

namespace RelayDeck.Integration.Tests;

public sealed class ConfigurationWorkflowTests
{
    private const string DiagnosticCanary = "rd-021-workflow-canary-not-a-secret";

    [Fact]
    public async Task Import_SkipsExistingIdsAtomically_AndRepeatImportDoesNotDuplicate()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var existing = ValidProfile("Existing") with { };
        existing = existing with { Credential = CredentialReference.ForProfile(existing.Id) };
        var added = ServerProfile.Create(ConnectionProtocol.Ssh) with
        {
            DisplayName = "Imported Linux",
            HostName = "linux.test",
            Username = "deploy",
            OperatingSystem = RemoteOperatingSystem.Linux,
            Group = "Imported",
            SshAuthentication = SshAuthenticationKind.PrivateKey,
            PrivateKeyPath = "C:\\keys\\disposable.pem",
        };
        added = added with { Credential = CredentialReference.ForProfile(added.Id) };
        var transfer = new ConfigurationTransferService(paths);
        var export = Path.Combine(directory.Root, "backup.relaydeck.json");
        await transfer.ExportAsync(export, [existing, added]);
        var profiles = new ServerProfileStore(paths);
        await profiles.SaveAsync([existing]);
        var diagnostics = new RecordingDiagnostics();
        var viewModel = CreateViewModel(paths, profiles, transfer, diagnostics);
        await viewModel.InitializeAsync();

        var first = await viewModel.ImportServersAsync(export);
        var firstStatus = viewModel.StatusMessage;
        var originalJson = await File.ReadAllTextAsync(paths.ServersFile);
        var second = await viewModel.ImportServersAsync(export);

        Assert.Equal(new ConfigurationImportResult(1, 1), first);
        Assert.Equal(new ConfigurationImportResult(0, 2), second);
        Assert.Equal(2, viewModel.Servers.Count);
        Assert.Equal(existing.Credential, viewModel.Servers.Single(server => server.Id == existing.Id).Profile.Credential);
        Assert.Null(viewModel.Servers.Single(server => server.Id == added.Id).Profile.Credential);
        Assert.Equal(originalJson, await File.ReadAllTextAsync(paths.ServersFile));
        Assert.Contains("Re-enter credentials", firstStatus, StringComparison.Ordinal);
        Assert.All(diagnostics.Entries, entry => Assert.DoesNotContain(DiagnosticCanary, entry, StringComparison.Ordinal));
        Assert.DoesNotContain("RelayDeck:server:", await File.ReadAllTextAsync(export), StringComparison.Ordinal);
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public async Task InvalidImport_LeavesExistingProfilesAndFileUntouched_AndSanitizesFailure()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var existing = ValidProfile("Existing");
        var profiles = new ServerProfileStore(paths);
        await profiles.SaveAsync([existing]);
        var original = await File.ReadAllBytesAsync(paths.ServersFile);
        var source = Path.Combine(directory.Root, $"invalid-{DiagnosticCanary}.json");
        await File.WriteAllTextAsync(source, $"{{\"password\":\"{DiagnosticCanary}\"}}");
        var diagnostics = new RecordingDiagnostics();
        var viewModel = CreateViewModel(paths, profiles, new ConfigurationTransferService(paths), diagnostics);
        await viewModel.InitializeAsync();

        var result = await viewModel.ImportServersAsync(source);

        Assert.Null(result);
        Assert.Single(viewModel.Servers);
        Assert.Equal(original, await File.ReadAllBytesAsync(paths.ServersFile));
        Assert.Contains("were not changed", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.DoesNotContain(DiagnosticCanary, viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.Contains(diagnostics.Entries, entry => entry.Contains("configuration.import.failed", StringComparison.Ordinal));
        Assert.All(diagnostics.Entries, entry => Assert.DoesNotContain(DiagnosticCanary, entry, StringComparison.Ordinal));
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public async Task FailedImportSave_DoesNotChangeMemoryOrLastGoodFile()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var existing = ValidProfile("Existing");
        var store = new ServerProfileStore(paths);
        await store.SaveAsync([existing]);
        var original = await File.ReadAllBytesAsync(paths.ServersFile);
        var rejecting = new RejectingProfileStore(store);
        var transfer = new ConfigurationTransferService(paths);
        var export = Path.Combine(directory.Root, "new-server.relaydeck.json");
        await transfer.ExportAsync(export, [ValidProfile("Imported")]);
        var diagnostics = new RecordingDiagnostics();
        var viewModel = CreateViewModel(paths, rejecting, transfer, diagnostics);
        await viewModel.InitializeAsync();

        var result = await viewModel.ImportServersAsync(export);

        Assert.Null(result);
        Assert.Single(viewModel.Servers);
        Assert.Equal(existing.Id, viewModel.Servers[0].Id);
        Assert.Equal(original, await File.ReadAllBytesAsync(paths.ServersFile));
        Assert.DoesNotContain(DiagnosticCanary, viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.All(diagnostics.Entries, entry => Assert.DoesNotContain(DiagnosticCanary, entry, StringComparison.Ordinal));
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public async Task Export_UsesCurrentProfilesAndDoesNotExposeSecretsToStatusOrDiagnostics()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var profile = ValidProfile("Existing") with { };
        profile = profile with { Credential = CredentialReference.ForProfile(profile.Id) };
        var store = new ServerProfileStore(paths);
        await store.SaveAsync([profile]);
        var diagnostics = new RecordingDiagnostics();
        var transfer = new ConfigurationTransferService(paths);
        var viewModel = CreateViewModel(paths, store, transfer, diagnostics);
        await viewModel.InitializeAsync();
        var destination = Path.Combine(directory.Root, "export.relaydeck.json");

        Assert.True(await viewModel.ExportServersAsync(destination));
        var imported = await transfer.ImportAsync(destination);

        Assert.Null(Assert.Single(imported).Credential);
        Assert.DoesNotContain("credential", await File.ReadAllTextAsync(destination), StringComparison.OrdinalIgnoreCase);
        Assert.Contains("without passwords", viewModel.StatusMessage, StringComparison.Ordinal);
        Assert.All(diagnostics.Entries, entry => Assert.DoesNotContain(DiagnosticCanary, entry, StringComparison.Ordinal));
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public async Task EmptyExport_DoesNotCreateAFile()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var viewModel = CreateViewModel(paths, new ServerProfileStore(paths), new ConfigurationTransferService(paths), null);
        await viewModel.InitializeAsync();
        var destination = Path.Combine(directory.Root, "empty.relaydeck.json");

        Assert.False(await viewModel.ExportServersAsync(destination));

        Assert.False(File.Exists(destination));
        Assert.Contains("Add a server", viewModel.StatusMessage, StringComparison.Ordinal);
        await viewModel.ShutdownAsync();
    }

    [Fact]
    public async Task Import_RejectsOverlappingTransfer_WithoutDuplicatingProfiles()
    {
        using var directory = new TemporaryDirectory();
        var paths = new RelayDeckDataPaths(directory.Root);
        var transfer = new BlockingConfigurationTransfer(ValidProfile("Imported once"));
        var viewModel = CreateViewModel(paths, new ServerProfileStore(paths), transfer, null);
        await viewModel.InitializeAsync();
        var firstImport = viewModel.ImportServersAsync("first.relaydeck.json");
        try
        {
            await transfer.Started;
            var secondResult = await viewModel.ImportServersAsync("second.relaydeck.json");

            Assert.Null(secondResult);
            Assert.Equal("Another configuration import or export is still running.", viewModel.StatusMessage);
            Assert.Equal(1, transfer.ImportCalls);

            transfer.Release();
            var firstResult = await firstImport;

            Assert.Equal(new ConfigurationImportResult(1, 0), firstResult);
            Assert.Single(viewModel.Servers);
            Assert.Equal("Imported once", viewModel.Servers[0].DisplayName);
            Assert.Equal(1, transfer.ImportCalls);
        }
        finally
        {
            transfer.Release();
            await viewModel.ShutdownAsync();
        }
    }

    private static MainViewModel CreateViewModel(
        RelayDeckDataPaths paths,
        IServerProfileStore profiles,
        IConfigurationTransferService transfer,
        ILocalDiagnostics? diagnostics) =>
        new(profiles, new WorkspaceStore(paths), new NullCredentialStore(), new UnusedSessionFactory(),
            configurationTransfer: transfer, diagnostics: diagnostics);

    private static ServerProfile ValidProfile(string name) => ServerProfile.Create(ConnectionProtocol.Rdp) with
    {
        DisplayName = name,
        HostName = "server.test",
        Username = "tester",
        OperatingSystem = RemoteOperatingSystem.Windows,
    };

    private sealed class BlockingConfigurationTransfer(ServerProfile profile) : IConfigurationTransferService
    {
        private readonly TaskCompletionSource<bool> _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource<bool> _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _importCalls;

        public Task Started => _started.Task;
        public int ImportCalls => Volatile.Read(ref _importCalls);

        public void Release() => _release.TrySetResult(true);

        public async Task<IReadOnlyList<ServerProfile>> ImportAsync(
            string sourcePath,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref _importCalls);
            _started.TrySetResult(true);
            await _release.Task;
            return [profile];
        }

        public Task ExportAsync(
            string destinationPath,
            IReadOnlyList<ServerProfile> profiles,
            CancellationToken cancellationToken = default) =>
            throw new InvalidOperationException("This overlapping-import test does not export configuration.");
    }

    private sealed class RejectingProfileStore(ServerProfileStore inner) : IServerProfileStore
    {
        public Task<IReadOnlyList<ServerProfile>> LoadAsync(CancellationToken cancellationToken = default) =>
            inner.LoadAsync(cancellationToken);

        public Task SaveAsync(IReadOnlyList<ServerProfile> profiles, CancellationToken cancellationToken = default) =>
            Task.FromException(new IOException(DiagnosticCanary));
    }

    private sealed class RecordingDiagnostics : ILocalDiagnostics
    {
        public List<string> Entries { get; } = [];
        public Task WriteAsync(string eventName, string detail, CancellationToken cancellationToken = default)
        {
            Entries.Add($"{eventName}: {detail}");
            return Task.CompletedTask;
        }
    }

    private sealed class NullCredentialStore : ICredentialStore
    {
        public string? Read(CredentialReference reference) => null;
        public void Save(CredentialReference reference, string secret) { }
        public void Delete(CredentialReference reference) { }
    }

    private sealed class UnusedSessionFactory : ISessionFactory
    {
        public IRemoteSession Create(ServerProfile profile, Guid sessionId) =>
            throw new InvalidOperationException("Configuration tests must not create remote sessions.");
    }
}
