namespace RelayDeck.Core;

public sealed record ServerProfile
{
    public const int RdpDefaultPort = 3389;
    public const int SshDefaultPort = 22;

    public Guid Id { get; init; } = Guid.NewGuid();
    public string DisplayName { get; init; } = string.Empty;
    public string HostName { get; init; } = string.Empty;
    public ConnectionProtocol Protocol { get; init; } = ConnectionProtocol.Rdp;
    public int Port { get; init; } = RdpDefaultPort;
    public string Username { get; init; } = string.Empty;
    public RemoteOperatingSystem OperatingSystem { get; init; } = RemoteOperatingSystem.Unknown;
    public string? Group { get; init; }
    public CredentialReference? Credential { get; init; }
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public SshAuthenticationKind SshAuthentication { get; init; } = SshAuthenticationKind.Password;
    public string? PrivateKeyPath { get; init; }
    public bool RedirectDrives { get; init; }

    public static int DefaultPort(ConnectionProtocol protocol) => protocol switch
    {
        ConnectionProtocol.Rdp => RdpDefaultPort,
        ConnectionProtocol.Ssh => SshDefaultPort,
        _ => throw new ArgumentOutOfRangeException(nameof(protocol)),
    };

    public static ServerProfile Create(ConnectionProtocol protocol) => new()
    {
        Protocol = protocol,
        Port = DefaultPort(protocol),
    };

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();

        if (Id == Guid.Empty)
        {
            errors.Add("A non-empty profile ID is required.");
        }

        if (string.IsNullOrWhiteSpace(DisplayName) || DisplayName.Trim().Length > 100)
        {
            errors.Add("Display name must contain 1 to 100 characters.");
        }

        if (string.IsNullOrWhiteSpace(HostName) || HostName.Trim().Length > 253 || HostName.Any(char.IsWhiteSpace))
        {
            errors.Add("Hostname or IP address must be non-empty and contain no whitespace.");
        }

        if (!Enum.IsDefined(Protocol))
        {
            errors.Add("A supported connection protocol is required.");
        }

        if (Port is < 1 or > 65535)
        {
            errors.Add("Port must be between 1 and 65535.");
        }

        if (string.IsNullOrWhiteSpace(Username) || Username.Trim().Length > 256)
        {
            errors.Add("Username must contain 1 to 256 characters.");
        }

        if (!Enum.IsDefined(OperatingSystem))
        {
            errors.Add("A valid remote operating system value is required.");
        }

        if (Group is not null && Group.Trim().Length > 100)
        {
            errors.Add("Group name cannot exceed 100 characters.");
        }

        if (!Enum.IsDefined(SshAuthentication))
        {
            errors.Add("A supported SSH authentication method is required.");
        }

        if (Protocol != ConnectionProtocol.Ssh && SshAuthentication != SshAuthenticationKind.Password)
        {
            errors.Add("SSH authentication options are valid only for SSH profiles.");
        }

        if (Protocol == ConnectionProtocol.Ssh
            && SshAuthentication == SshAuthenticationKind.PrivateKey
            && string.IsNullOrWhiteSpace(PrivateKeyPath))
        {
            errors.Add("Choose a private key file for SSH key authentication.");
        }

        if (Protocol != ConnectionProtocol.Ssh && !string.IsNullOrWhiteSpace(PrivateKeyPath))
        {
            errors.Add("A private key path is valid only for SSH profiles.");
        }

        if (PrivateKeyPath is not null && PrivateKeyPath.Length > 1024)
        {
            errors.Add("Private key path is too long.");
        }

        if (Protocol != ConnectionProtocol.Rdp && RedirectDrives)
        {
            errors.Add("Drive redirection is available only for RDP profiles.");
        }

        if (Credential is not null && Credential != CredentialReference.ForProfile(Id))
        {
            errors.Add("The credential reference does not belong to this profile.");
        }

        return errors;
    }

    public ServerProfile Duplicate()
    {
        if (Id == Guid.Empty)
        {
            throw new InvalidOperationException("An empty profile ID cannot be duplicated.");
        }

        var trimmedName = DisplayName.Trim();
        if (trimmedName.Length > 93)
        {
            trimmedName = trimmedName[..93].TrimEnd();
        }

        return this with
        {
            Id = Guid.NewGuid(),
            DisplayName = $"{trimmedName} (Copy)",
            Credential = null,
        };
    }
}
