using System.IO;
using System.Windows;
using System.Windows.Input;
using Microsoft.Win32;

namespace RelayDeck.App;

public partial class ServerEditorWindow : Window
{
    public ServerEditorWindow(ServerEditorViewModel editor)
    {
        InitializeComponent();
        Editor = editor;
        DataContext = editor;
        Loaded += (_, _) => Keyboard.Focus(FindName("PasswordInput") as UIElement);
    }

    public ServerEditorViewModel Editor { get; }

    public string ReadAndClearPassword()
    {
        var password = PasswordInput.Password;
        PasswordInput.Clear();
        return password;
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            _ = Editor.BuildProfile();
            DialogResult = true;
        }
        catch (InvalidDataException exception)
        {
            MessageBox.Show(this, exception.Message, "Check server details", MessageBoxButton.OK, MessageBoxImage.Information);
        }
    }

    private void BrowseKey_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose an SSH private key",
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false,
        };
        if (dialog.ShowDialog(this) == true)
        {
            Editor.PrivateKeyPath = dialog.FileName;
        }
    }
}
