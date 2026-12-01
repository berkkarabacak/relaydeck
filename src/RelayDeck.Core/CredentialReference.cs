namespace RelayDeck.Core;

/// <summary>
/// Identifies a credential stored outside RelayDeck configuration files.
/// The value contains only a fixed prefix and the owning profile ID.
/// </summary>
public sealed record CredentialReference
{
    private const string Prefix = "RelayDeck:server:";

    public CredentialReference(string value)
    {
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith(Prefix, StringComparison.Ordinal))
        {
            throw new ArgumentException("A valid RelayDeck credential reference is required.", nameof(value));
        }

        var id = value[Prefix.Length..];
        if (!Guid.TryParseExact(id, "N", out _))
        {
            throw new ArgumentException("A credential reference must contain its profile ID.", nameof(value));
        }

        Value = value;
    }

    public string Value { get; }

    public static CredentialReference ForProfile(Guid profileId)
    {
        if (profileId == Guid.Empty)
        {
            throw new ArgumentException("A non-empty profile ID is required.", nameof(profileId));
        }

        return new CredentialReference($"{Prefix}{profileId:N}");
    }

    public override string ToString() => Value;
}
