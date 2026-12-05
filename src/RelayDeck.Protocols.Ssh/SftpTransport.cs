using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

internal interface ISftpTransportFactory
{
    ISftpTransport Create();
}

internal interface ISftpTransport : IAsyncDisposable
{
    event EventHandler? TransportError;

    Task ConnectAsync(
        ServerProfile profile,
        string credential,
        Func<SshHostKey, bool> authorizeHostKey,
        CancellationToken cancellationToken);

    Task DisconnectAsync(CancellationToken cancellationToken);
    Task<IReadOnlyList<SftpEntry>> ListDirectoryAsync(string path, CancellationToken cancellationToken);
    Task<bool> ExistsAsync(string path, CancellationToken cancellationToken);
    Task<long> GetFileSizeAsync(string path, CancellationToken cancellationToken);

    Task UploadAsync(
        Stream input,
        string remotePath,
        bool overwrite,
        IProgress<long>? progress,
        CancellationToken cancellationToken);

    Task DownloadAsync(
        string remotePath,
        Stream output,
        IProgress<long>? progress,
        CancellationToken cancellationToken);
}

internal sealed class SshNetSftpTransportFactory : ISftpTransportFactory
{
    public ISftpTransport Create() => new SshNetSftpTransport();
}
