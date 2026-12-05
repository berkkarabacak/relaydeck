using RelayDeck.Core;

namespace RelayDeck.App;

public interface ISessionFactory
{
    IRemoteSession Create(ServerProfile profile, Guid sessionId);
}
