using RelayDeck.Core;
using RelayDeck.Protocols.Rdp;

namespace RelayDeck.App;

public sealed class RelaySessionFactory(ISessionCredentialProvider credentialProvider) : ISessionFactory
{
    public IRemoteSession Create(ServerProfile profile, Guid sessionId) => profile.Protocol switch
    {
        ConnectionProtocol.Rdp => new RdpSession(profile, credentialProvider, sessionId),
        _ => throw new NotSupportedException("This preview currently connects only through RDP."),
    };
}
