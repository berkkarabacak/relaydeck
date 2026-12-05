using System.Text;
using Renci.SshNet;
using Renci.SshNet.Common;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

internal sealed class SshNetTransport : ISshTransport
{
    private readonly object _disposeSync = new();
    private SshClient? _client;
    private ShellStream? _shell;
    private AuthenticationMethod[]? _authenticationMethods;
    private Task? _disposeTask;

    public event EventHandler<byte[]>? OutputReceived;
    public event EventHandler? Disconnected;
    public event EventHandler? TransportError;

    public async Task ConnectAsync(
        ServerProfile profile,
        string credential,
        Func<SshHostKey, bool> authorizeHostKey,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(credential);
        ArgumentNullException.ThrowIfNull(authorizeHostKey);
        ObjectDisposedException.ThrowIf(_disposeTask is not null, this);
        if (_client is not null)
        {
            throw new InvalidOperationException("This SSH transport has already been used for a connection attempt.");
        }

        _authenticationMethods = SshNetAuthentication.Create(profile, credential);
        var connection = new ConnectionInfo(profile.HostName, profile.Port, profile.Username, _authenticationMethods);
        SshNetSecurity.ApplySecureDefaults(connection);

        var client = new SshClient(connection)
        {
            KeepAliveInterval = TimeSpan.FromSeconds(15),
        };
        client.HostKeyReceived += (_, args) =>
        {
            args.CanTrust = false;
            var presented = SshHostKey.Create(
                profile.HostName,
                profile.Port,
                args.HostKeyName,
                args.HostKey,
                args.KeyLength);
            args.CanTrust = authorizeHostKey(presented);
        };
        client.ErrorOccurred += OnClientError;
        _client = client;

        await client.ConnectAsync(cancellationToken).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();

        var shell = await Task.Run(
            () => client.CreateShellStream("xterm-256color", 80, 24, 0, 0, 65536),
            cancellationToken).ConfigureAwait(false);
        shell.DataReceived += OnShellDataReceived;
        shell.Closed += OnShellClosed;
        shell.ErrorOccurred += OnShellError;
        _shell = shell;
    }

    public async Task DisconnectAsync(CancellationToken cancellationToken)
    {
        var shell = _shell;
        _shell = null;
        if (shell is not null)
        {
            shell.DataReceived -= OnShellDataReceived;
            shell.Closed -= OnShellClosed;
            shell.ErrorOccurred -= OnShellError;
            await Task.Run(shell.Dispose, cancellationToken).ConfigureAwait(false);
        }

        var client = _client;
        if (client is not null)
        {
            client.ErrorOccurred -= OnClientError;
            if (client.IsConnected)
            {
                await Task.Run(client.Disconnect, cancellationToken).ConfigureAwait(false);
            }
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        var shell = _shell ?? throw new InvalidOperationException("The SSH shell is not connected.");
        await shell.WriteAsync(data, cancellationToken).ConfigureAwait(false);
    }

    public async Task ResizeAsync(
        uint columns,
        uint rows,
        uint width,
        uint height,
        CancellationToken cancellationToken)
    {
        if (columns == 0 || rows == 0)
        {
            throw new ArgumentOutOfRangeException(nameof(columns), "Terminal rows and columns must be positive.");
        }

        var shell = _shell ?? throw new InvalidOperationException("The SSH shell is not connected.");
        await Task.Run(() => shell.ChangeWindowSize(columns, rows, width, height), cancellationToken)
            .ConfigureAwait(false);
    }

    public ValueTask DisposeAsync()
    {
        lock (_disposeSync)
        {
            _disposeTask ??= DisposeCoreAsync();
            return new ValueTask(_disposeTask);
        }
    }

    private async Task DisposeCoreAsync()
    {
        try
        {
            await DisconnectAsync(CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception exception) when (IsCleanupException(exception))
        {
            // The client is disposed below even when a remote disconnect is not clean.
        }
        finally
        {
            try
            {
                _client?.Dispose();
            }
            finally
            {
                _client = null;
                SshNetAuthentication.Dispose(_authenticationMethods);
                _authenticationMethods = null;
            }
        }
    }

    private void OnShellDataReceived(object? sender, ShellDataEventArgs args) =>
        OutputReceived?.Invoke(this, args.Data.ToArray());

    private void OnShellClosed(object? sender, EventArgs args) => Disconnected?.Invoke(this, EventArgs.Empty);

    private void OnShellError(object? sender, ExceptionEventArgs args) => TransportError?.Invoke(this, EventArgs.Empty);

    private void OnClientError(object? sender, ExceptionEventArgs args) => TransportError?.Invoke(this, EventArgs.Empty);

    private static bool IsCleanupException(Exception exception) =>
        exception is SshException or IOException or ObjectDisposedException or InvalidOperationException;
}

internal static class SshNetSecurity
{
    internal static void ApplySecureDefaults(ConnectionInfo connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        connection.Timeout = TimeSpan.FromSeconds(30);
        connection.Encoding = Encoding.UTF8;

        RemoveWhere(connection.Encryptions, name =>
            name == "3des-cbc" || name.EndsWith("-cbc", StringComparison.Ordinal));
        RemoveWhere(connection.HmacAlgorithms, name =>
            name.StartsWith("hmac-md5", StringComparison.Ordinal)
            || name.StartsWith("hmac-sha1", StringComparison.Ordinal));

        foreach (var name in new[]
                 {
                     "diffie-hellman-group1-sha1",
                     "diffie-hellman-group14-sha1",
                     "diffie-hellman-group-exchange-sha1",
                 })
        {
            connection.KeyExchangeAlgorithms.Remove(name, out _);
        }

        foreach (var name in new[] { "ssh-rsa", "ssh-rsa-cert-v01@openssh.com" })
        {
            connection.HostKeyAlgorithms.Remove(name, out _);
        }
    }

    private static void RemoveWhere<T>(IOrderedDictionary<string, T> algorithms, Func<string, bool> shouldRemove)
    {
        foreach (var name in algorithms.Keys.Where(shouldRemove).ToArray())
        {
            algorithms.Remove(name, out _);
        }
    }
}
