using System.Text.Json;
using System.Text.Json.Serialization;
using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

/// <summary>Strict, non-secret profile migration using an explicit allow-listed format.</summary>
public sealed class ConfigurationTransferService : IConfigurationTransferService
{
    internal const int CurrentTransferSchemaVersion = 1;
    internal const int MaximumProfiles = 1000;
    private const long MaximumImportBytes = 1024 * 1024;
    private static readonly JsonSerializerOptions SerializerOptions = CreateSerializerOptions();
    private static readonly string[] EnvelopeProperties = ["schemaVersion", "data"];
    private static readonly string[] DataProperties = ["profiles"];
    private static readonly string[] ProfileProperties =
    [
        "id", "displayName", "hostName", "protocol", "port", "username", "operatingSystem",
        "group", "sshAuthentication", "privateKeyPath", "redirectDrives",
    ];

    private readonly RelayDeckDataPaths _paths;

    public ConfigurationTransferService(RelayDeckDataPaths paths)
    {
        _paths = paths ?? throw new ArgumentNullException(nameof(paths));
    }

    public Task ExportAsync(
        string destinationPath,
        IReadOnlyList<ServerProfile> profiles,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destinationPath);
        ArgumentNullException.ThrowIfNull(profiles);
        EnsureNotInternalFile(destinationPath);
        if (profiles.Count is 0 or > MaximumProfiles || profiles.Any(profile => profile is null))
        {
            throw new InvalidDataException($"Export requires between 1 and {MaximumProfiles} valid, non-empty server profiles.");
        }

        var exported = profiles.Select(TransferProfile.FromProfile).ToArray();
        ValidateProfiles(exported);
        return new VersionedJsonFile(destinationPath).SaveAsync(new TransferData(exported), cancellationToken);
    }

    public async Task<IReadOnlyList<ServerProfile>> ImportAsync(
        string sourcePath,
        CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sourcePath);
        var fullPath = Path.GetFullPath(sourcePath);
        await using var stream = new FileStream(
            fullPath,
            FileMode.Open,
            FileAccess.Read,
            FileShare.Read,
            4096,
            FileOptions.Asynchronous | FileOptions.SequentialScan);
        if (stream.Length is 0 or > MaximumImportBytes)
        {
            throw new InvalidDataException("The selected configuration is empty or exceeds the 1 MiB import limit.");
        }

        try
        {
            using var document = await JsonDocument.ParseAsync(
                stream,
                new JsonDocumentOptions
                {
                    AllowTrailingCommas = false,
                    CommentHandling = JsonCommentHandling.Disallow,
                    MaxDepth = 16,
                },
                cancellationToken).ConfigureAwait(false);
            var root = document.RootElement;
            RequireObject(root, EnvelopeProperties);
            if (!root.TryGetProperty("schemaVersion", out var version)
                || version.ValueKind != JsonValueKind.Number
                || !version.TryGetInt32(out var schemaVersion)
                || schemaVersion != CurrentTransferSchemaVersion)
            {
                throw new InvalidDataException("The selected configuration uses an unsupported schema version.");
            }

            var data = root.GetProperty("data");
            RequireObject(data, DataProperties);
            var profileElements = data.GetProperty("profiles");
            if (profileElements.ValueKind != JsonValueKind.Array
                || profileElements.GetArrayLength() > MaximumProfiles)
            {
                throw new InvalidDataException($"The configuration must contain an array of at most {MaximumProfiles} profiles.");
            }

            var profiles = new List<TransferProfile>(profileElements.GetArrayLength());
            foreach (var element in profileElements.EnumerateArray())
            {
                RequireObject(element, ProfileProperties);
                RequireScalarTypes(element);
                profiles.Add(element.Deserialize<TransferProfile>(SerializerOptions)
                    ?? throw new InvalidDataException("A server profile entry is empty."));
            }

            ValidateProfiles(profiles);
            return profiles.Select(profile => profile.ToProfile()).ToArray();
        }
        catch (JsonException)
        {
            throw new InvalidDataException("The selected configuration is malformed or contains invalid values. No profiles were imported.");
        }
        catch (NotSupportedException)
        {
            throw new InvalidDataException("The selected configuration contains unsupported data. No profiles were imported.");
        }
    }

    private static void RequireObject(JsonElement element, IReadOnlyCollection<string> allowedProperties)
    {
        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new InvalidDataException("The selected configuration has an invalid JSON structure.");
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in element.EnumerateObject())
        {
            if (!names.Add(property.Name) || !allowedProperties.Contains(property.Name, StringComparer.Ordinal))
            {
                throw new InvalidDataException("The selected configuration contains duplicate or unsupported fields.");
            }
        }

        if (!names.SetEquals(allowedProperties))
        {
            throw new InvalidDataException("The selected configuration is missing required fields.");
        }
    }

    private static void RequireScalarTypes(JsonElement profile)
    {
        foreach (var name in new[] { "id", "displayName", "hostName", "protocol", "username", "operatingSystem", "sshAuthentication" })
        {
            if (profile.GetProperty(name).ValueKind != JsonValueKind.String)
            {
                throw new InvalidDataException("A server profile contains a value of the wrong type.");
            }
        }

        if (!profile.GetProperty("port").TryGetInt32(out _)
            || profile.GetProperty("redirectDrives").ValueKind is not (JsonValueKind.True or JsonValueKind.False))
        {
            throw new InvalidDataException("A server profile contains a value of the wrong type.");
        }

        foreach (var name in new[] { "group", "privateKeyPath" })
        {
            if (profile.GetProperty(name).ValueKind is not (JsonValueKind.String or JsonValueKind.Null))
            {
                throw new InvalidDataException("A server profile contains a value of the wrong type.");
            }
        }
    }

    private static void ValidateProfiles(IReadOnlyList<TransferProfile> profiles)
    {
        if (profiles.Select(profile => profile.Id).Distinct().Count() != profiles.Count)
        {
            throw new InvalidDataException("Server profile IDs in the configuration must be unique.");
        }

        if (profiles.SelectMany(profile => profile.ToProfile().Validate()).Any())
        {
            throw new InvalidDataException("The configuration contains an invalid server profile. No profiles were imported.");
        }
    }

    private void EnsureNotInternalFile(string destinationPath)
    {
        var destination = Path.GetFullPath(destinationPath);
        var internalFiles = new[]
        {
            _paths.ServersFile,
            _paths.WorkspaceFile,
            _paths.SettingsFile,
            _paths.KnownHostsFile,
        };
        if (internalFiles.Contains(destination, StringComparer.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Choose a separate export file; RelayDeck's active configuration files cannot be overwritten.");
        }
    }

    private static JsonSerializerOptions CreateSerializerOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            PropertyNameCaseInsensitive = false,
        };
        options.Converters.Add(new JsonStringEnumConverter());
        return options;
    }

    private sealed record TransferData(IReadOnlyList<TransferProfile> Profiles);

    private sealed record TransferProfile
    {
        public Guid Id { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string HostName { get; init; } = string.Empty;
        public ConnectionProtocol Protocol { get; init; }
        public int Port { get; init; }
        public string Username { get; init; } = string.Empty;
        public RemoteOperatingSystem OperatingSystem { get; init; }
        public string? Group { get; init; }
        public SshAuthenticationKind SshAuthentication { get; init; }
        public string? PrivateKeyPath { get; init; }
        public bool RedirectDrives { get; init; }

        internal static TransferProfile FromProfile(ServerProfile profile) => new()
        {
            Id = profile.Id,
            DisplayName = profile.DisplayName,
            HostName = profile.HostName,
            Protocol = profile.Protocol,
            Port = profile.Port,
            Username = profile.Username,
            OperatingSystem = profile.OperatingSystem,
            Group = profile.Group,
            SshAuthentication = profile.SshAuthentication,
            PrivateKeyPath = profile.PrivateKeyPath,
            RedirectDrives = profile.RedirectDrives,
        };

        internal ServerProfile ToProfile() => new()
        {
            Id = Id,
            DisplayName = DisplayName,
            HostName = HostName,
            Protocol = Protocol,
            Port = Port,
            Username = Username,
            OperatingSystem = OperatingSystem,
            Group = Group,
            Credential = null,
            SshAuthentication = SshAuthentication,
            PrivateKeyPath = PrivateKeyPath,
            RedirectDrives = RedirectDrives,
        };
    }
}
