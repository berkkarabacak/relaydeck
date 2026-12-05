using Renci.SshNet;
using RelayDeck.Core;

namespace RelayDeck.Protocols.Ssh;

internal static class SshNetAuthentication
{
    internal static AuthenticationMethod[] Create(ServerProfile profile, string credential)
    {
        ArgumentNullException.ThrowIfNull(profile);
        ArgumentNullException.ThrowIfNull(credential);

        if (profile.SshAuthentication == SshAuthenticationKind.Password)
        {
            return [new PasswordAuthenticationMethod(profile.Username, credential)];
        }

        if (profile.SshAuthentication != SshAuthenticationKind.PrivateKey
            || string.IsNullOrWhiteSpace(profile.PrivateKeyPath))
        {
            throw new InvalidOperationException("A supported SSH authentication method and key path are required.");
        }

        PrivateKeyFile? keyFile = null;
        try
        {
            keyFile = credential.Length == 0
                ? new PrivateKeyFile(profile.PrivateKeyPath)
                : new PrivateKeyFile(profile.PrivateKeyPath, credential);
            return [new PrivateKeyAuthenticationMethod(profile.Username, keyFile)];
        }
        catch (Exception exception) when (IsKeyLoadException(exception))
        {
            keyFile?.Dispose();
            throw SshPrivateKeyException.From(exception);
        }
    }

    internal static void Dispose(IEnumerable<IDisposable>? methods)
    {
        if (methods is null)
        {
            return;
        }

        foreach (var method in methods)
        {
            method.Dispose();
        }
    }

    private static bool IsKeyLoadException(Exception exception) =>
        // Third-party key parsers expose their own exception hierarchy. Sanitize all
        // recoverable parser failures rather than leaking their raw error details.
        exception is not OutOfMemoryException
            and not StackOverflowException
            and not AccessViolationException;
}

internal enum SshPrivateKeyFailure
{
    Missing,
    Inaccessible,
    Invalid,
}

internal sealed class SshPrivateKeyException : Exception
{
    private SshPrivateKeyException(SshPrivateKeyFailure failure, Exception innerException)
        : base(Describe(failure), innerException)
    {
        Failure = failure;
    }

    internal SshPrivateKeyFailure Failure { get; }

    internal static SshPrivateKeyException From(Exception exception)
    {
        var failure = exception switch
        {
            FileNotFoundException or DirectoryNotFoundException => SshPrivateKeyFailure.Missing,
            UnauthorizedAccessException => SshPrivateKeyFailure.Inaccessible,
            _ => SshPrivateKeyFailure.Invalid,
        };
        return new SshPrivateKeyException(failure, exception);
    }

    private static string Describe(SshPrivateKeyFailure failure) => failure switch
    {
        SshPrivateKeyFailure.Missing =>
            "The SSH private key file was not found. Choose an existing key file and retry.",
        SshPrivateKeyFailure.Inaccessible =>
            "The SSH private key file could not be accessed. Review its permissions and retry.",
        _ =>
            "The SSH private key could not be loaded. Check the key format and passphrase, then retry.",
    };
}
