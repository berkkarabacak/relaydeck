using System.Collections.Concurrent;
using RelayDeck.Core;

namespace RelayDeck.Infrastructure;

public sealed class KnownHostsStore : IKnownHostStore
{
    private static readonly ConcurrentDictionary<string, SemaphoreSlim> StoreGates =
        new(StringComparer.OrdinalIgnoreCase);

    private readonly VersionedJsonFile _file;
    private readonly SemaphoreSlim _gate;

    public KnownHostsStore(RelayDeckDataPaths paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        _file = new VersionedJsonFile(paths.KnownHostsFile);
        _gate = StoreGates.GetOrAdd(paths.KnownHostsFile, _ => new SemaphoreSlim(1, 1));
    }

    public async Task<KnownHostKey?> GetAsync(
        string hostName,
        int port,
        CancellationToken cancellationToken = default)
    {
        var normalizedHost = SshHostKey.NormalizeHostName(hostName);
        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var keys = await LoadValidatedAsync(cancellationToken).ConfigureAwait(false);
            return keys.SingleOrDefault(key => key.HostKey.HostName == normalizedHost && key.HostKey.Port == port);
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task SetAsync(
        KnownHostKey trustedKey,
        string? expectedCurrentFingerprint,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trustedKey);
        var normalized = NormalizeAndValidate(trustedKey);

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var keys = await LoadValidatedAsync(cancellationToken).ConfigureAwait(false);
            var index = keys.FindIndex(key =>
                key.HostKey.HostName == normalized.HostKey.HostName && key.HostKey.Port == normalized.HostKey.Port);
            var current = index >= 0 ? keys[index] : null;

            if (expectedCurrentFingerprint is null)
            {
                if (current is not null)
                {
                    throw new InvalidDataException("A trusted key already exists for this SSH endpoint; changed-key review is required.");
                }
            }
            else if (current is null || !current.HostKey.HasFingerprint(expectedCurrentFingerprint))
            {
                throw new InvalidDataException("The trusted SSH key changed before the replacement could be saved; review it again.");
            }

            if (index >= 0)
            {
                keys[index] = normalized;
            }
            else
            {
                keys.Add(normalized);
            }

            keys.Sort(static (left, right) =>
            {
                var host = string.CompareOrdinal(left.HostKey.HostName, right.HostKey.HostName);
                return host != 0 ? host : left.HostKey.Port.CompareTo(right.HostKey.Port);
            });
            await _file.SaveAsync(keys, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<List<KnownHostKey>> LoadValidatedAsync(CancellationToken cancellationToken)
    {
        var stored = await _file.LoadAsync<List<KnownHostKey>>(cancellationToken).ConfigureAwait(false) ?? [];
        var normalized = stored.Select(NormalizeAndValidate).ToList();
        var endpoints = normalized.Select(key => (key.HostKey.HostName, key.HostKey.Port)).ToHashSet();
        if (endpoints.Count != normalized.Count)
        {
            throw new InvalidDataException("The known-hosts file contains duplicate SSH endpoints.");
        }

        return normalized;
    }

    private static KnownHostKey NormalizeAndValidate(KnownHostKey key)
    {
        if (key.HostKey is null || key.TrustedAtUtc == default)
        {
            throw new InvalidDataException("The known-hosts entry is incomplete.");
        }

        var original = key.HostKey;
        var originalErrors = original.Validate();
        if (originalErrors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, originalErrors));
        }

        var normalized = new KnownHostKey
        {
            HostKey = SshHostKey.Create(
                original.HostName,
                original.Port,
                original.Algorithm,
                Convert.FromBase64String(original.PublicKey),
                original.KeyLength),
            TrustedAtUtc = key.TrustedAtUtc,
        };
        var errors = normalized.HostKey.Validate();
        if (errors.Count > 0)
        {
            throw new InvalidDataException(string.Join(Environment.NewLine, errors));
        }

        return normalized;
    }
}
