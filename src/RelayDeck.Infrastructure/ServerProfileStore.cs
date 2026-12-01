using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

public sealed class ServerProfileStore : IServerProfileStore
{
    private readonly VersionedJsonFile _file;

    public ServerProfileStore(RelayDeckDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _file = new VersionedJsonFile(paths.ServersFile);
    }

    public async Task<IReadOnlyList<ServerProfile>> LoadAsync(CancellationToken cancellationToken = default)
    {
        var profiles = await _file.LoadAsync<List<ServerProfile>>(cancellationToken).ConfigureAwait(false)
            ?? new List<ServerProfile>();
        Validate(profiles);
        return profiles.ToArray();
    }

    public async Task SaveAsync(IReadOnlyList<ServerProfile> profiles, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(profiles);
        var snapshot = profiles.ToArray();
        Validate(snapshot);
        await _file.SaveAsync(snapshot, cancellationToken).ConfigureAwait(false);
    }

    private static void Validate(IReadOnlyList<ServerProfile> profiles)
    {
        if (profiles.Any(profile => profile is null))
        {
            throw new InvalidDataException("A server profile entry is null.");
        }

        if (profiles.Select(profile => profile.Id).Distinct().Count() != profiles.Count)
        {
            throw new InvalidDataException("Server profile IDs must be unique.");
        }

        var errors = profiles
            .SelectMany(profile => profile.Validate().Select(error => $"{profile.DisplayName}: {error}"))
            .ToArray();

        if (errors.Length > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
    }
}
