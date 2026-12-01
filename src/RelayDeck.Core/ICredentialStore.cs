namespace RelayDeck.Core;

public interface ICredentialStore
{
    string? Read(CredentialReference reference);
    void Save(CredentialReference reference, string secret);
    void Delete(CredentialReference reference);
}
