namespace RelayDeck.Protocols.Rdp;

/// <summary>Maps native disconnect codes to non-secret, actionable diagnostics.</summary>
public static class RdpDisconnectReason
{
    public static string Describe(int reasonCode) => reasonCode switch
    {
        0 => "The remote desktop connection ended.",
        1 => "The remote desktop connection was disconnected.",
        2 => "The remote user was signed out.",
        3 => "The remote desktop session reached its idle timeout.",
        4 => "The remote desktop logon timed out.",
        5 => "Another connection replaced this remote desktop session.",
        6 => "The remote desktop server is low on memory.",
        7 => "The remote desktop server denied the connection.",
        _ => $"The remote desktop connection ended (reason code {reasonCode}). Check the server, network, and credentials before reconnecting.",
    };
}
