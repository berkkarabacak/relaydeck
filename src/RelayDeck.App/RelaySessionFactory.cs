using RelayDeck.Core;
using RelayDeck.Infrastructure;
using RelayDeck.Protocols.Rdp;
using RelayDeck.Protocols.Ssh;

namespace RelayDeck.App;

public sealed class RelaySessionFactory(
    ISessionCredentialProvider credentialProvider,
    IKnownHostStore knownHosts,
    RelayDeckDataPaths paths) : ISessionFactory
{
    public IRemoteSession Create(ServerProfile profile, Guid sessionId) => profile.Protocol switch
    {
        ConnectionProtocol.Rdp => new RdpSession(profile, credentialProvider, sessionId),
        ConnectionProtocol.Ssh => CreateSshSession(profile, sessionId),
        _ => throw new NotSupportedException("The selected connection protocol is not supported."),
    };

    private IRemoteSession CreateSshSession(ServerProfile profile, Guid sessionId)
    {
        var session = new SshSession(profile, credentialProvider, knownHosts, sessionId);
        return new SshTerminalSession(session, new TerminalView(session, paths));
    }
}
