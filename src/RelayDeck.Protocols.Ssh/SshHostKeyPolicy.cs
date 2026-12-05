using System.Security.Cryptography;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

public static class SshHostKeyPolicy
{
    public static SshHostKeyTrustDecision Evaluate(SshHostKey presented, KnownHostKey? trusted)
    {
        ArgumentNullException.ThrowIfNull(presented);
        if (trusted?.HostKey is null)
        {
            return SshHostKeyTrustDecision.Unknown;
        }

        var expected = trusted.HostKey;
        if (!string.Equals(presented.HostName, expected.HostName, StringComparison.Ordinal)
            || presented.Port != expected.Port)
        {
            throw new ArgumentException("The presented key belongs to a different SSH endpoint.", nameof(presented));
        }

        if (!string.Equals(presented.Algorithm, expected.Algorithm, StringComparison.Ordinal)
            || !presented.HasFingerprint(expected.Fingerprint))
        {
            return SshHostKeyTrustDecision.Changed;
        }

        byte[]? presentedBytes = null;
        byte[]? trustedBytes = null;
        try
        {
            presentedBytes = Convert.FromBase64String(presented.PublicKey);
            trustedBytes = Convert.FromBase64String(expected.PublicKey);
            return presentedBytes.Length == trustedBytes.Length
                && CryptographicOperations.FixedTimeEquals(presentedBytes, trustedBytes)
                ? SshHostKeyTrustDecision.Trusted
                : SshHostKeyTrustDecision.Changed;
        }
        catch (FormatException)
        {
            return SshHostKeyTrustDecision.Changed;
        }
        finally
        {
            if (presentedBytes is not null)
            {
                CryptographicOperations.ZeroMemory(presentedBytes);
            }

            if (trustedBytes is not null)
            {
                CryptographicOperations.ZeroMemory(trustedBytes);
            }
        }
    }
}
