using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

public sealed class SettingsStore : ISettingsStore
{
    private readonly VersionedJsonFile _file;

    public SettingsStore(RelayDeckDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _file = new VersionedJsonFile(paths.SettingsFile);
    }

    public async Task<AppSettings> LoadAsync(CancellationToken cancellationToken = default)
    {
        var settings = await _file.LoadAsync<AppSettings>(cancellationToken).ConfigureAwait(false)
            ?? AppSettings.Default;
        Validate(settings);
        return settings;
    }

    public async Task SaveAsync(AppSettings settings, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(settings);
        Validate(settings);
        await _file.SaveAsync(settings, cancellationToken).ConfigureAwait(false);
    }

    private static void Validate(AppSettings settings)
    {
        var errors = settings.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }
    }
}
