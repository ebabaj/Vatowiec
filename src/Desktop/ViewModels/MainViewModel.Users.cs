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
            WatchScreen(model, () => users == model, nameof(UserOperations));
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
        if (UnfinishedWindow() is { } unfinished) throw new ArgumentException("Nie zmieniono hasła. " + unfinished);
        await api.ChangeOwnPassword(new(current, replacement));
        CloseSessionWindows();
        ResetSession(); interrupted = null; message = "Hasło zmieniono. Zaloguj się nowym hasłem; stare zapisane poświadczenie nie będzie działać.";
    });
}

// ADR-079 §10: operacje ekranu Użytkownicy i uprawnienia w kolumnie po prawej (wzór — ekran Dokumenty). Przywrócenie
// usuniętego konta i historia administracyjna zostają przy swoich panelach (wybór z opisem skutków, stronicowanie historii).
public sealed partial class MainViewModel
{
    public WorkspaceOperation[] UserOperations => users is not { } u ? [] : [
        DocumentOperation("Zapisz uprawnienia", "SaveUserAccess", () => Fire(u.SaveAdminUserAccess), () => u.CanSaveUserAccess),
        DocumentOperation("Zapisz rolę systemową…", "SaveAdministratorRole", () => Fire(() => SaveAdministratorRole(u)), () => u.CanSaveAdministratorRole && AdministrationPrompts != null),
        DocumentOperation("Utwórz konto…", "CreateUser", () => Fire(() => CreateUser(u)), () => u.CanManageUsers && AdministrationPrompts != null, gap: true,
            hint: "Login nowego konta wpisz w polu „Nowe konto”"),
        DocumentOperation("Resetuj hasło…", "ResetUserPassword", () => Fire(() => ResetUserPassword(u)), () => u.CanChangeSelectedAccount && AdministrationPrompts != null),
        DocumentOperation(u.AdminBlockAction, "BlockUser", () => Fire(() => ToggleUserBlock(u)), () => u.CanChangeSelectedAccount && AdministrationPrompts != null),
        DocumentOperation("Usuń użytkownika…", "ArchiveUser", () => Fire(() => ArchiveUser(u)), () => u.CanArchiveUser && AdministrationPrompts != null),
        DocumentOperation("Odśwież listę", "SearchUsers", () => Fire(u.SearchAdminUsers), () => true, gap: true),
        DocumentOperation("Odśwież szczegóły", "RefreshUser", () => Fire(u.RefreshAdminUser), () => u.HasAdminUser),
        CloseOperation("CloseUsers", CloseUsersSettings)
    ];

    private async Task CreateUser(UsersViewModel u)
    {
        if (AdministrationPrompts is not { } prompts) return;
        var choice = await prompts.ChooseTemporaryPassword("Utwórz konto", "Nowe konto: „" + u.NewUserName + "”.");
        if (choice == null) return;
        var result = await u.CreateAdminUser(choice.Password);
        if (result != null) await prompts.ShowTemporaryPassword(result.User.User.UserName, result.TemporaryPassword, result.IsGenerated);
    }

    private async Task ResetUserPassword(UsersViewModel u)
    {
        if (AdministrationPrompts is not { } prompts) return;
        var choice = await prompts.ChooseTemporaryPassword("Resetuj hasło", "Zresetować hasło konta „" + u.AdminAccountName + "”? Dotychczasowe sesje przestaną działać.");
        if (choice == null) return;
        var result = await u.ResetAdminPassword(choice.Password);
        if (choice.Password == null && result is { IsGenerated: true })
            await prompts.ShowTemporaryPassword(result.User.User.UserName, result.TemporaryPassword, result.IsGenerated);
    }

    private async Task ToggleUserBlock(UsersViewModel u)
    {
        if (AdministrationPrompts is { } prompts &&
            await prompts.Confirm(u.AdminBlockAction + " Konto: „" + u.AdminAccountName + "”. Dotychczasowe sesje zostaną unieważnione.")) await u.ToggleAdminBlock();
    }

    private async Task ArchiveUser(UsersViewModel u)
    {
        if (AdministrationPrompts is { } prompts && await prompts.Confirm("Usunąć logicznie użytkownika „" + u.AdminAccountName +
                "”? Wszystkie sesje, role i prawa do firm zostaną wyłączone. Tożsamość i historia pozostaną w archiwum."))
            await u.ArchiveAdminUser();
    }

    private async Task SaveAdministratorRole(UsersViewModel u)
    {
        if (AdministrationPrompts is not { } prompts) return;
        var text = u.AdministratorRole ? "Nadać rolę administratora instalacji" : "Odebrać rolę administratora instalacji";
        if (await prompts.Confirm(text + " użytkownikowi „" + u.AdminAccountName + "”? Jego dotychczasowe sesje zostaną unieważnione. Dostęp do firm pozostanie bez zmian."))
            await u.SaveAdministratorRole();
    }

    // Usunięte konto: ta sama osoba (przywrócenie) albo nowa osoba z tym samym loginem — przyciski przy opisie skutków.
    public async Task RestoreUser(bool newPerson)
    {
        if (users is not { } u || AdministrationPrompts is not { } prompts) return;
        var action = newPerson ? "To nowa osoba — wykorzystaj login" : "To ta sama osoba — przywróć konto";
        var explanation = newPerson ? "Stara tożsamość pozostanie na zawsze w archiwum. Powstanie nowa osoba bez dawnych praw, haseł i sesji."
            : "Zachowasz oryginalną tożsamość i historię. Dawne uprawnienia nie zostaną przywrócone.";
        var choice = await prompts.ChooseTemporaryPassword(action, "Konto: „" + u.AdminAccountName + "”. " + explanation);
        if (choice == null) return;
        var result = await u.RestoreAdminUser(newPerson, choice.Password);
        if (choice.Password == null && result is { IsGenerated: true })
            await prompts.ShowTemporaryPassword(result.User.User.DisplayName, result.TemporaryPassword, true);
    }
}
