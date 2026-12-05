using System.IO;
using RelayDeck.Core;

namespace RelayDeck.App;

/// <summary>Contains only non-secret form state. PasswordBox contents are passed separately when saving.</summary>
public sealed class ServerEditorViewModel : ObservableObject
{
    private readonly Guid _id;
    private readonly CredentialReference? _originalCredential;
    private readonly ConnectionProtocol _originalProtocol;
    private readonly SshAuthenticationKind _originalSshAuthentication;
    private string _displayName = string.Empty;
    private string _hostName = string.Empty;
    private string _username = string.Empty;
    private string _port = ServerProfile.RdpDefaultPort.ToString();
    private string _group = string.Empty;
    private string _privateKeyPath = string.Empty;
    private ConnectionProtocol _protocol = ConnectionProtocol.Rdp;
    private SshAuthenticationKind _sshAuthentication = SshAuthenticationKind.Password;
    private RemoteOperatingSystem _operatingSystem = RemoteOperatingSystem.Windows;
    private bool _rememberCredential;
    private bool _redirectDrives;

    public ServerEditorViewModel(ServerProfile? profile = null)
    {
        profile ??= ServerProfile.Create(ConnectionProtocol.Rdp);
        _id = profile.Id;
        _originalCredential = profile.Credential;
        _originalProtocol = profile.Protocol;
        _originalSshAuthentication = profile.SshAuthentication;
        _displayName = profile.DisplayName;
        _hostName = profile.HostName;
        _username = profile.Username;
        _port = profile.Port.ToString();
        _group = profile.Group ?? string.Empty;
        _privateKeyPath = profile.PrivateKeyPath ?? string.Empty;
        _protocol = profile.Protocol;
        _sshAuthentication = profile.SshAuthentication;
        _operatingSystem = profile.OperatingSystem;
        _rememberCredential = profile.Credential is not null;
        _redirectDrives = profile.RedirectDrives;
    }

    public IReadOnlyList<ConnectionProtocol> Protocols { get; } = [ConnectionProtocol.Rdp, ConnectionProtocol.Ssh];
    public IReadOnlyList<SshAuthenticationOption> AuthenticationMethods { get; } =
    [
        new(SshAuthenticationKind.Password, "Password"),
        new(SshAuthenticationKind.PrivateKey, "Private key"),
    ];
    public IReadOnlyList<RemoteOperatingSystem> OperatingSystems { get; } =
        [RemoteOperatingSystem.Windows, RemoteOperatingSystem.Linux, RemoteOperatingSystem.Unknown];
    public bool HasStoredCredential => _originalCredential is not null;
    public bool CredentialPurposeChanged =>
        _originalProtocol != Protocol
        || (Protocol == ConnectionProtocol.Ssh && _originalSshAuthentication != SshAuthentication);
    public bool IsRdp => Protocol == ConnectionProtocol.Rdp;
    public bool IsSsh => Protocol == ConnectionProtocol.Ssh;
    public bool UsesPrivateKeyAuthentication => IsSsh && SshAuthentication == SshAuthenticationKind.PrivateKey;
    public string CredentialLabel => UsesPrivateKeyAuthentication ? "Private-key passphrase" : "Password";
    public string RememberCredentialLabel => UsesPrivateKeyAuthentication
        ? "Remember this passphrase in Windows Credential Manager"
        : "Remember this password in Windows Credential Manager";
    public string CredentialHint => UsesPrivateKeyAuthentication
        ? "Leave blank to keep an existing saved passphrase or to be asked when connecting. Unencrypted keys need no passphrase. Secrets and key contents never enter JSON."
        : "Leave blank to keep an existing saved password or to be asked when connecting. Passwords never enter JSON.";

    public string DisplayName { get => _displayName; set => Set(ref _displayName, value); }
    public string HostName { get => _hostName; set => Set(ref _hostName, value); }
    public string Username { get => _username; set => Set(ref _username, value); }
    public string Port { get => _port; set => Set(ref _port, value); }
    public string Group { get => _group; set => Set(ref _group, value); }
    public string PrivateKeyPath { get => _privateKeyPath; set => Set(ref _privateKeyPath, value); }
    public bool RememberCredential { get => _rememberCredential; set => Set(ref _rememberCredential, value); }
    public bool RedirectDrives { get => _redirectDrives; set => Set(ref _redirectDrives, value); }
    public RemoteOperatingSystem OperatingSystem { get => _operatingSystem; set => Set(ref _operatingSystem, value); }

    public SshAuthenticationKind SshAuthentication
    {
        get => _sshAuthentication;
        set
        {
            if (Set(ref _sshAuthentication, value))
            {
                OnCredentialPurposeChanged();
            }
        }
    }

    public ConnectionProtocol Protocol
    {
        get => _protocol;
        set
        {
            if (_protocol == value)
            {
                return;
            }

            if (int.TryParse(Port, out var currentPort) && currentPort == ServerProfile.DefaultPort(_protocol))
            {
                Port = ServerProfile.DefaultPort(value).ToString();
            }

            if (value != ConnectionProtocol.Rdp)
            {
                RedirectDrives = false;
            }

            if (value != ConnectionProtocol.Ssh)
            {
                PrivateKeyPath = string.Empty;
                SshAuthentication = SshAuthenticationKind.Password;
            }

            Set(ref _protocol, value);
            OnPropertyChanged(nameof(IsRdp));
            OnPropertyChanged(nameof(IsSsh));
            OnCredentialPurposeChanged();
        }
    }

    public ServerProfile BuildProfile()
    {
        var profile = new ServerProfile
        {
            Id = _id,
            DisplayName = DisplayName.Trim(),
            HostName = HostName.Trim(),
            Protocol = Protocol,
            Port = int.TryParse(Port, out var port) ? port : 0,
            Username = Username.Trim(),
            OperatingSystem = OperatingSystem,
            Group = string.IsNullOrWhiteSpace(Group) ? null : Group.Trim(),
            Credential = RememberCredential ? _originalCredential ?? CredentialReference.ForProfile(_id) : null,
            SshAuthentication = IsSsh ? SshAuthentication : SshAuthenticationKind.Password,
            PrivateKeyPath = IsSsh && !string.IsNullOrWhiteSpace(PrivateKeyPath) ? PrivateKeyPath.Trim() : null,
            RedirectDrives = IsRdp && RedirectDrives,
        };

        var errors = profile.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }

        return profile;
    }

    private void OnCredentialPurposeChanged()
    {
        OnPropertyChanged(nameof(CredentialPurposeChanged));
        OnPropertyChanged(nameof(UsesPrivateKeyAuthentication));
        OnPropertyChanged(nameof(CredentialLabel));
        OnPropertyChanged(nameof(RememberCredentialLabel));
        OnPropertyChanged(nameof(CredentialHint));
    }
}

public sealed record SshAuthenticationOption(SshAuthenticationKind Kind, string Label);
