using System.Windows;

namespace RelayDeck.App;

public partial class PasswordPromptWindow : Window
{
    public PasswordPromptWindow(string serverName)
    {
        InitializeComponent();
        ServerText.Text = $"Enter the password for {serverName}.";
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
