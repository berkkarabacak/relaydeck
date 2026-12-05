using System.Net;
using System.Security.Cryptography;
using System.Text;

namespace RelayDeck.Core;

/// <summary>A non-secret SSH endpoint identity presented during key negotiation.</summary>
public sealed record SshHostKey
{
    public string HostName { get; init; } = string.Empty;
    public int Port { get; init; }
    public string Algorithm { get; init; } = string.Empty;
    public string PublicKey { get; init; } = string.Empty;
    public string Fingerprint { get; init; } = string.Empty;
    public int KeyLength { get; init; }

    public static SshHostKey Create(
        string hostName,
        int port,
        string algorithm,
        ReadOnlySpan<byte> publicKey,
        int keyLength)
    {
        if (publicKey.IsEmpty)
        {
            throw new ArgumentException("An SSH public host key is required.", nameof(publicKey));
        }

        return new SshHostKey
        {
            HostName = NormalizeHostName(hostName),
            Port = port,
            Algorithm = algorithm,
            PublicKey = Convert.ToBase64String(publicKey),
            Fingerprint = ComputeFingerprint(publicKey),
            KeyLength = keyLength,
        };
    }

    public static string NormalizeHostName(string hostName)
    {
        if (string.IsNullOrWhiteSpace(hostName))
        {
            throw new ArgumentException("An SSH hostname is required.", nameof(hostName));
        }

        var trimmed = hostName.Trim();
        return IPAddress.TryParse(trimmed, out var address)
            ? address.ToString()
            : trimmed.TrimEnd('.').ToLowerInvariant();
    }

    public static string ComputeFingerprint(ReadOnlySpan<byte> publicKey) =>
        "SHA256:" + Convert.ToBase64String(SHA256.HashData(publicKey)).TrimEnd('=');

    public bool HasFingerprint(string? fingerprint)
    {
        if (fingerprint is null)
        {
            return false;
        }

        var left = Encoding.ASCII.GetBytes(Fingerprint);
        var right = Encoding.ASCII.GetBytes(fingerprint);
        return left.Length == right.Length && CryptographicOperations.FixedTimeEquals(left, right);
    }

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(HostName) || !string.Equals(
                HostName,
                NormalizeHostName(HostName),
                StringComparison.Ordinal))
        {
            errors.Add("A normalized SSH hostname is required.");
        }

        if (Port is < 1 or > 65535)
        {
            errors.Add("The SSH host-key port is invalid.");
        }

        if (string.IsNullOrWhiteSpace(Algorithm)
            || Algorithm.Length > 128
            || Algorithm.Any(char.IsWhiteSpace))
        {
            errors.Add("A valid SSH host-key algorithm is required.");
        }

        if (KeyLength is <= 0 or > 65536)
        {
            errors.Add("The SSH host-key length is invalid.");
        }

        byte[]? keyBytes = null;
        try
        {
            keyBytes = Convert.FromBase64String(PublicKey);
        }
        catch (FormatException)
        {
            errors.Add("The SSH public host key is not valid base64.");
        }

        if (keyBytes is null || keyBytes.Length == 0 || keyBytes.Length > 32768)
        {
            errors.Add("The SSH public host key is empty or too large.");
        }
        else
        {
            var expectedFingerprint = ComputeFingerprint(keyBytes);
            if (!HasFingerprint(expectedFingerprint))
            {
                errors.Add("The SSH host-key fingerprint does not match its public key.");
            }

            CryptographicOperations.ZeroMemory(keyBytes);
        }

        return errors;
    }
}

/// <summary>A host key explicitly trusted by the user. Public keys and fingerprints are not credentials.</summary>
public sealed record KnownHostKey
{
    public SshHostKey HostKey { get; init; } = null!;
    public DateTimeOffset TrustedAtUtc { get; init; }
}

public enum SshHostKeyTrustDecision
{
    Unknown = 0,
    Trusted = 1,
    Changed = 2,
}

public interface IKnownHostStore
{
    Task<KnownHostKey?> GetAsync(string hostName, int port, CancellationToken cancellationToken = default);

    /// <summary>
    /// Adds an unknown key when expectedCurrentFingerprint is null, or replaces a changed key only when
    /// the still-persisted key has expectedCurrentFingerprint.
    /// </summary>
    Task SetAsync(
        KnownHostKey trustedKey,
        string? expectedCurrentFingerprint,
        CancellationToken cancellationToken = default);
}
