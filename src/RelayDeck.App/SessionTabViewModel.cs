using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class SessionTabViewModel(IRemoteSession session) : ObservableObject
{
    private SessionDescriptor _descriptor = session.Descriptor;

    public IRemoteSession Session { get; } = session;
    public Guid Id => Session.Descriptor.SessionId;
    public Guid ProfileId => Session.Profile.Id;
    public string Title => Session.Profile.DisplayName;
    public string Protocol => Session.Profile.Protocol.ToString().ToUpperInvariant();
    public SessionDescriptor Descriptor => _descriptor;
    public SessionState State => _descriptor.State;
    public string? Diagnostic => _descriptor.Diagnostic;
    public bool IsConnected => State == SessionState.Connected;
    public bool IsBusy => State is SessionState.Connecting or SessionState.Disconnecting;
    public bool CanReconnect => State is SessionState.Disconnected or SessionState.Faulted or SessionState.Connected;
    public string StatusText => State switch
    {
        SessionState.Connecting => "Connecting securely…",
        SessionState.Connected => "Connected",
        SessionState.Disconnecting => "Disconnecting…",
        SessionState.Faulted => Diagnostic ?? "Connection needs attention.",
        _ => "Disconnected. Reconnect when you are ready.",
    };

    public void Update(SessionDescriptor descriptor)
    {
        if (descriptor.SessionId != Id || descriptor.Revision < _descriptor.Revision)
        {
            return;
        }

        _descriptor = descriptor;
        OnPropertyChanged(nameof(Descriptor));
        OnPropertyChanged(nameof(State));
        OnPropertyChanged(nameof(Diagnostic));
        OnPropertyChanged(nameof(IsConnected));
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(CanReconnect));
        OnPropertyChanged(nameof(StatusText));
    }
}
