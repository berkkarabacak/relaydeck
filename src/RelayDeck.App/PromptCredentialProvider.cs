using System.Windows;
using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class PromptCredentialProvider(ICredentialStore credentialStore) : ISessionCredentialProvider
{
    public async Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (profile.Credential is not null)
        {
            var saved = credentialStore.Read(profile.Credential);
            if (!string.IsNullOrEmpty(saved))
            {
                return saved;
            }
        }

        var dispatcher = Application.Current?.Dispatcher
            ?? throw new InvalidOperationException("The credential prompt requires an active application.");
        if (!dispatcher.CheckAccess())
        {
            return await dispatcher.InvokeAsync(() => ShowPrompt(profile, cancellationToken)).Task.WaitAsync(cancellationToken);
        }

        return ShowPrompt(profile, cancellationToken);
    }

    private static string? ShowPrompt(ServerProfile profile, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
            ?? Application.Current.MainWindow;
        var dialog = new PasswordPromptWindow(profile.DisplayName) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.EnteredPassword : null;
    }
}
