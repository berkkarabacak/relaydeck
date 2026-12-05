using System.Windows;
using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class PromptCredentialProvider(ICredentialStore credentialStore) : ISessionCredentialProvider
{
    public Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (profile.Credential is not null)
        {
            var saved = credentialStore.Read(profile.Credential);
            if (!string.IsNullOrEmpty(saved))
            {
                return Task.FromResult<string?>(saved);
            }
        }

        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
            ?? Application.Current.MainWindow;
        var dialog = new PasswordPromptWindow(profile.DisplayName) { Owner = owner };
        return Task.FromResult(dialog.ShowDialog() == true ? dialog.EnteredPassword : null);
    }
}
