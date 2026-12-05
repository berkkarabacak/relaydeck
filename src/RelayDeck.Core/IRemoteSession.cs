namespace RelayDeck.Core;

/// <summary>Provides a connection secret for one attempt without adding it to persisted state.</summary>
public interface ISessionCredentialProvider
{
    Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken);

    Task<string?> GetPrivateKeyPassphraseAsync(ServerProfile profile, CancellationToken cancellationToken) =>
        GetPasswordAsync(profile, cancellationToken);
}

/// <summary>A protocol session whose observable lifecycle is independent of its rendering technology.</summary>
public interface IRemoteSession : IAsyncDisposable
{
    ServerProfile Profile { get; }
    SessionDescriptor Descriptor { get; }
    event EventHandler<SessionStateChangedEventArgs>? StateChanged;
    Task ConnectAsync(CancellationToken cancellationToken = default);
    Task DisconnectAsync(CancellationToken cancellationToken = default);
    Task ReconnectAsync(CancellationToken cancellationToken = default);
}
