using RelayDeck.Protocols.Rdp;

namespace RelayDeck.Integration.Tests;

public sealed class RdpDisconnectReasonTests
{
    [Theory]
    [InlineData(3, "idle timeout")]
    [InlineData(4, "logon timed out")]
    [InlineData(7, "denied")]
    [InlineData(9999, "reason code 9999")]
    public void DisconnectReasons_AreActionableAndNonSecret(int code, string expected)
    {
        var diagnostic = RdpDisconnectReason.Describe(code);
        Assert.Contains(expected, diagnostic, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("password", diagnostic, StringComparison.OrdinalIgnoreCase);
    }
}
