namespace Vatowiec.Desktop.ViewModels;

// Ustawienia instalacji → Polityka haseł. Treść ekranu — PasswordPolicyViewModel (Stabilizacja 3, §12 krok 6);
// tu tylko nawigacja.
public sealed partial class MainViewModel
{
    private PasswordPolicyViewModel? passwordPolicyScreen;

    public PasswordPolicyViewModel? PasswordPolicyScreen => passwordPolicyScreen;
    public bool IsPasswordPolicyScreen => session != null && screen == ActiveScreen.PasswordPolicy;

    public Task OpenPasswordPolicy()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange) return Task.CompletedTask;
        return Run(async () =>
        {
            Show(ActiveScreen.PasswordPolicy);
            var model = passwordPolicyScreen = new PasswordPolicyViewModel(api!, Host, () => IsPasswordPolicyScreen,
                () => IsInstallationAdministrator, () => Changed(nameof(HasUnsavedChanges)));
            await model.Load();
        });
    }

    public void ClosePasswordPolicy()
    {
        if (busy) return;
        void Close() { ResetPasswordPolicy(); Show(ActiveScreen.InstallationSettings); ChangedAll(); }
        if (passwordPolicyScreen?.IsDirty == true) RequestDiscard(Close); else Close();
    }

    private void ResetPasswordPolicy() { Leave(ActiveScreen.PasswordPolicy); passwordPolicyScreen = null; }
}
