using System.Windows;
using RelayDeck.Core;

namespace RelayDeck.App;

public partial class HostKeyReviewWindow : Window
{
    public HostKeyReviewWindow(SshHostKey presented, KnownHostKey? trusted, bool reconnect = true)
    {
        ArgumentNullException.ThrowIfNull(presented);
        InitializeComponent();
        var changed = trusted is not null;
        Heading.Text = changed ? "The SSH host key has changed" : "Trust this SSH host?";
        Explanation.Text = changed
            ? "RelayDeck blocked the connection. A changed key can indicate server replacement or a man-in-the-middle attack. Verify both fingerprints through a trusted channel before accepting the replacement."
            : "RelayDeck has no trusted key for this endpoint. Verify the fingerprint through a trusted channel before connecting. RelayDeck will not trust it automatically.";
        Endpoint.Text = $"{presented.HostName}:{presented.Port} · {presented.Algorithm} · {presented.KeyLength} bits";
        NewFingerprint.Text = presented.Fingerprint;
        OldFingerprint.Text = trusted?.HostKey.Fingerprint ?? string.Empty;
        OldFingerprintLabel.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        OldFingerprint.Visibility = changed ? Visibility.Visible : Visibility.Collapsed;
        TrustButton.Content = (changed, reconnect) switch
        {
            (true, true) => "Accept replacement and reconnect",
            (true, false) => "Accept replacement and connect",
            (false, true) => "Trust and reconnect",
            (false, false) => "Trust and connect",
        };
    }

    private void Trust_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
