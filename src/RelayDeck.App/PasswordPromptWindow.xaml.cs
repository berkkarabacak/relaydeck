using System.Windows;

namespace RelayDeck.App;

public partial class PasswordPromptWindow : Window
{
    public PasswordPromptWindow(string serverName, bool privateKey = false)
    {
        InitializeComponent();
        ServerText.Text = privateKey
            ? $"Enter the private-key passphrase for {serverName}. Leave it blank for an unencrypted key."
            : $"Enter the password for {serverName}.";
        CredentialExplanation.Text = privateKey
            ? "The passphrase is used for this connection attempt only. It is not added to server or workspace files."
            : "The password is used for this connection attempt only. It is not added to server or workspace files.";
        Loaded += (_, _) => PasswordBox.Focus();
    }

    public string EnteredPassword { get; private set; } = string.Empty;

    private void Connect_Click(object sender, RoutedEventArgs e)
    {
        EnteredPassword = PasswordBox.Password;
        PasswordBox.Clear();
        DialogResult = true;
    }
}
