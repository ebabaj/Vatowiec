using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Stabilizacja 3 (§12 krok 3): nawigacja do ekranu „Użytkownicy i uprawnienia” (stan i akcje w UsersViewModel)
// oraz zmiana własnego hasła zalogowanego użytkownika.
public sealed partial class MainViewModel
{
    private UsersViewModel? users;
    public UsersViewModel? Users => users;
    public bool IsUsersSettings => session != null && screen == ActiveScreen.Users;
    public bool IsOwnPasswordChange => session != null && (session.MustChangePassword || screen == ActiveScreen.OwnPassword);
    public bool CanCancelPasswordChange => session != null && !session.MustChangePassword;
    public bool CanOpenOwnPasswordChange => session != null && !busy && !IsOwnPasswordChange;
    public TableViewResponse UserTable => View("Users");
    public TableColumn[] UserColumns => Visible(UserTable);
    public Task OpenUsersSettings()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange) return Task.CompletedTask;
        return Run(async () =>
        {
            Show(ActiveScreen.Users);
            var model = users = new UsersViewModel(api!, Host, () => IsUsersSettings, () => IsInstallationAdministrator, () => CurrentUser,
                RefuseBusyChange, new(() => UserSort, () => UserFilters), () => Changed(nameof(HasUnsavedChanges)));
            await model.ReadLookups(); await ReadTableView("Users"); await model.ReadAdminUsers();
        });
    }
    public void CloseUsersSettings()
    {
        if (busy) return;
        void Close() { ResetUsersSettings(); Show(ActiveScreen.InstallationSettings); ChangedAll(); }
        if (users?.HasAdminChanges == true) RequestDiscard(Close); else Close();
    }
    private void ResetUsersSettings() { Leave(ActiveScreen.Users); users = null; }
    public void OpenOwnPasswordChange()
    {
        if (!CanOpenOwnPasswordChange) return;
        void Open() { CancelContractorLoading(); ClearNavigationDrafts(); Show(ActiveScreen.OwnPassword); ChangedAll(); }
        if (HasUnsavedChanges) RequestDiscard(Open); else Open();
    }
    public void CancelOwnPasswordChange() { if (!busy && CanCancelPasswordChange) { Leave(ActiveScreen.OwnPassword); ChangedAll(); _ = LoadContractors(); } }
    public void ReportOwnPasswordMismatch() { message = "Nowe hasła muszą być identyczne. Popraw pola formularza."; Changed(nameof(Message)); }
    public Task ChangeOwnPassword(string current, string replacement) => Run(async () =>
    {
        if (api == null || !IsOwnPasswordChange) return;
        await api.ChangeOwnPassword(new(current, replacement));
        ResetSession(); message = "Hasło zmieniono. Zaloguj się nowym hasłem; stare zapisane poświadczenie nie będzie działać.";
    });
}
