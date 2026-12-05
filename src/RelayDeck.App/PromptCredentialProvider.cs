using System.Windows;
using RelayDeck.Core;

namespace RelayDeck.App;

public sealed class PromptCredentialProvider(ICredentialStore credentialStore) : ISessionCredentialProvider
{
    public Task<string?> GetPasswordAsync(ServerProfile profile, CancellationToken cancellationToken) =>
        GetCredentialAsync(profile, privateKey: false, cancellationToken);

    public Task<string?> GetPrivateKeyPassphraseAsync(ServerProfile profile, CancellationToken cancellationToken) =>
        GetCredentialAsync(profile, privateKey: true, cancellationToken);

    private async Task<string?> GetCredentialAsync(
        ServerProfile profile,
        bool privateKey,
        CancellationToken cancellationToken)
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
            return await dispatcher.InvokeAsync(() => ShowPrompt(profile, privateKey, cancellationToken)).Task.WaitAsync(cancellationToken);
        }

        return ShowPrompt(profile, privateKey, cancellationToken);
    }

    private static string? ShowPrompt(
        ServerProfile profile,
        bool privateKey,
        CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var owner = Application.Current.Windows.OfType<Window>().FirstOrDefault(window => window.IsActive)
            ?? Application.Current.MainWindow;
        var dialog = new PasswordPromptWindow(profile.DisplayName, privateKey) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.EnteredPassword : null;
    }
}
