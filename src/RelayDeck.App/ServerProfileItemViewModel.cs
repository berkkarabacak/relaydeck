using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class ServerProfileItemViewModel(ServerProfile profile) : ObservableObject
{
    private SessionState _state = SessionState.Disconnected;

    public ServerProfile Profile { get; } = profile;
    public Guid Id => Profile.Id;
    public string DisplayName => Profile.DisplayName;
    public string Summary => $"{Profile.Protocol.ToString().ToUpperInvariant()} · {Profile.HostName}:{Profile.Port}";
    public string OperatingSystemText => Profile.OperatingSystem switch
    {
        RemoteOperatingSystem.Windows => "Windows",
        RemoteOperatingSystem.Linux => "Linux",
        _ => "Remote system",
    };
    public string GroupText => string.IsNullOrWhiteSpace(Profile.Group) ? "Ungrouped" : Profile.Group.Trim();
    public string Initial => string.IsNullOrWhiteSpace(DisplayName) ? "?" : DisplayName.Trim()[0].ToString().ToUpperInvariant();
    public bool CanConnect => Profile.Protocol == ConnectionProtocol.Rdp;
    public SessionState State => _state;
    public bool IsConnected => _state == SessionState.Connected;
    public string StatusText => CanConnect ? _state.ToString() : "SSH planned";

    public void SetState(SessionState state)
    {
        if (Set(ref _state, state))
        {
            OnPropertyChanged(nameof(IsConnected));
            OnPropertyChanged(nameof(StatusText));
        }
    }
}
