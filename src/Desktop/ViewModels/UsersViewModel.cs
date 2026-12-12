using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Ustawienia instalacji → Użytkownicy i uprawnienia (ADR-033/034/035). Stabilizacja 3 (§12 krok 3): wydzielony
// z MainViewModel; nawigacja (otwarcie, zamknięcie) i zmiana własnego hasła zostają w MainViewModel.
public sealed class UsersViewModel(
    IVatowiecApiClient api, ScreenHost host, Func<bool> isOpen, Func<bool> isInstallationAdministrator, Func<string> currentUser,
    Func<bool> refuseBusyChange, TableAccess table, Action unsavedChanged) : INotifyPropertyChanged, ICountedTable
{
    private bool showArchivedUsers;
    public event PropertyChangedEventHandler? PropertyChanged;
    public bool ShowArchivedUsers
    {
        get => showArchivedUsers;
        set
        {
            if (value == showArchivedUsers) return;
            if (refuseBusyChange()) { Changed(nameof(ShowArchivedUsers)); return; }
            void Apply() { showArchivedUsers = value; NewUserName = ""; _ = host.Run(ReadAdminUsers); }
            if (HasAdminChanges) { host.RequestDiscard(Apply); Changed(nameof(ShowArchivedUsers)); } else Apply();
        }
    }
    public bool IsArchivedAdminUser => adminUser?.User.IsArchived == true;
    public bool CanChangeSelectedAccount => CanManageUsers && adminUser != null && !IsArchivedAdminUser;
    public bool CanArchiveUser => CanChangeSelectedAccount && !string.Equals(adminUser!.User.UserName, currentUser(), StringComparison.OrdinalIgnoreCase);
    public bool CanRestoreAdminUser => CanManageUsers && IsArchivedAdminUser && adminUser?.User.IsLoginReleased == false;
    public string ArchivedUserInfo => !IsArchivedAdminUser ? "" : $"Konto usunięte: {adminUser!.User.ArchivedAtUtc?.ToLocalTime():g}; administrator: {adminUser.User.ArchivedByName}. " +
        (adminUser.User.IsLoginReleased ? "Login przekazano nowej osobie; tego konta nie można już przywrócić." : "Login pozostaje zarezerwowany. Wybierz świadomie tę samą albo nową osobę.");
    private readonly ObservableCollection<UserSummary> adminUsers = [];
    private UserSummary? selectedAdminUser;
    private UserAdministrationDetail? adminUser;
    private bool administratorRole;
    private bool adminRoleUnconfirmed;
    public bool AdministratorRole { get => administratorRole; set { if (host.IsBusy()) return; administratorRole = value; Changed(); Changed(nameof(CanSaveAdministratorRole)); Changed(nameof(AdminRoleStatus)); Changed(nameof(AdminDirtyStatus)); unsavedChanged(); } }
    public bool HasRoleChanges => adminUser != null && administratorRole != adminUser.User.IsInstallationAdministrator;
    public bool CanEditAdministratorRole => CanChangeSelectedAccount && !adminRoleUnconfirmed && !string.Equals(adminUser!.User.UserName, currentUser(), StringComparison.OrdinalIgnoreCase);
    public bool CanSaveAdministratorRole => CanEditAdministratorRole && HasRoleChanges;
    public string AdminRoleStatus => adminUser == null ? "" : adminRoleUnconfirmed
        ? "Aktualny stan roli nie został potwierdzony. Checkbox pokazuje ostatni odczytany stan. Odśwież szczegóły użytkownika przed kolejną zmianą."
        : "Stan odczytany z serwera: " + (adminUser.User.IsInstallationAdministrator ? "administrator instalacji." : "bez roli administratora instalacji.") +
            (HasRoleChanges ? " Checkbox zawiera niezapisaną propozycję zmiany." : "");
    private UserAdministrationLookups? adminLookups;
    private CompanyAccessEditor[] adminCompanyAccess = [];
    private int adminHistoryOffset;
    private UserAdministrationHistoryRow[] adminHistory = [];
    public string AdminSearch { get; set; } = "";
    private string newUserName = "";
    public string NewUserName { get => newUserName; set { newUserName = value; Changed(); Changed(nameof(AdminDirtyStatus)); unsavedChanged(); } }
    public bool CanManageUsers => isOpen() && isInstallationAdministrator() && !host.IsBusy();
    public bool HasAdminUser => isOpen() && adminUser != null;
    public bool HasAdminChanges => HasRoleChanges || adminCompanyAccess.Any(x => x.IsDirty) || !string.IsNullOrWhiteSpace(NewUserName);
    public bool CanSaveUserAccess => CanChangeSelectedAccount && adminCompanyAccess.Any(x => x.IsDirty);
    public ObservableCollection<UserSummary> AdminUsers => adminUsers;
    public CompanyAccessEditor[] AdminCompanyAccess => adminCompanyAccess;
    public UserAdministrationHistoryRow[] AdminHistory => adminHistory;
    // ADR-057 krok 6b: wszystkie konta (wg wyszukiwania) na wspólnej tabeli — sortowanie i autofiltr w pamięci.
    public UserSummary[] AdminUserRows => LocalTable.Apply(adminUsers, TableCatalog.Users, table.Sort(), table.Filters(), UserValue);
    public static object? UserValue(UserSummary row, string column) => column switch
    {
        "DisplayName" => row.DisplayName,
        "IsInstallationAdministrator" => row.IsInstallationAdministrator,
        "IsBlocked" => row.IsBlocked,
        "MustChangePassword" => row.MustChangePassword,
        "IsArchived" => row.IsArchived,
        "ArchivedAtUtc" => row.ArchivedAtUtc,
        "ArchivedByName" => row.ArchivedByName,
        _ => null
    };
    // ADR-079 §10: liczba kont na pasku stanu okna.
    public string CountText => TableCounts.Text("Konta", TableCounts.Local(AdminUserRows.Length, adminUsers.Count), adminUsers.Count, false);
    public string CountHint => TableCounts.Hint("Konta", showArchivedUsers ? "(z usuniętymi)" : "(bez usuniętych)", "szukanie, autofiltr",
        TableCounts.Local(AdminUserRows.Length, adminUsers.Count), false);
    // Lista wartości autofiltru — z tych samych wierszy w pamięci.
    public TableColumnValuesResponse ColumnValues(string columnId, string? search, TableFilter[] others) =>
        LocalTable.Values(adminUsers, TableCatalog.Users, columnId, others, search, UserValue);
    // Po zmianie sortowania lub autofiltru — wiersze liczą się na nowo przy odczycie.
    public Task Arrange()
    {
        Changed(nameof(AdminUserRows));
        return Task.CompletedTask;
    }
    public bool AdminHistoryHasNext { get; private set; }
    public bool AdminHistoryHasPrevious => adminHistoryOffset > 0;
    public string AdminAccountName => adminUser?.User.DisplayName ?? "Wybierz konto lub utwórz nowe";
    public string AdminAccountStatus => adminUser == null ? "" :
        (adminUser.User.IsArchived ? "Konto usunięte" : adminUser.User.IsBlocked ? "Konto zablokowane" : "Konto aktywne") +
        (adminUser.User.MustChangePassword ? " · wymagana zmiana hasła" : "") +
        (adminUser.User.IsInstallationAdministrator ? " · administrator instalacji (bez automatycznych praw do firm)" : "");
    public string AdminBlockAction => adminUser?.User.IsBlocked == true ? "Aktywuj konto…" : "Zablokuj konto…";
    public string AdminDirtyStatus => HasAdminChanges ? "Niezapisane zmiany" : "Brak niezapisanych zmian";
    public UserSummary? SelectedAdminUser
    {
        get => selectedAdminUser;
        set
        {
            if (value == null || value.Id == selectedAdminUser?.Id || !adminUsers.Any(x => x.Id == value.Id)) return;
            if (refuseBusyChange()) { Changed(nameof(SelectedAdminUser)); return; }
            void Select() { selectedAdminUser = value; _ = host.Run(ReadAdminUser); }
            if (HasAdminChanges) { host.RequestDiscard(() => { NewUserName = ""; Select(); }); Changed(nameof(SelectedAdminUser)); }
            else Select();
        }
    }
    // Słowniki ekranu (firmy, prawa) — przed listą kont; wywołuje je otwarcie ekranu w ramach własnego Run.
    internal async Task ReadLookups() => adminLookups = await api.UserLookups();
    // Wszystkie konta pasujące do wyszukiwania — porcjami po 50 (limit serwera), bez stron w interfejsie.
    internal async Task ReadAdminUsers()
    {
        if (!isOpen()) return;
        var text = AdminSearch.Trim(); var all = new List<UserSummary>();
        for (var offset = 0; ; offset += 50)
        {
            var rows = await api.Users(text, offset, showArchivedUsers);
            all.AddRange(rows.Take(50)); if (rows.Length <= 50) break;
        }
        adminUsers.Clear(); foreach (var row in all) adminUsers.Add(row);
        selectedAdminUser = null; adminUser = null; adminCompanyAccess = []; adminHistory = [];
    }
    public Task SearchAdminUsers()
    {
        void Search() { NewUserName = ""; _ = host.Run(ReadAdminUsers); }
        if (host.IsBusy() || !isOpen()) return Task.CompletedTask;
        if (HasAdminChanges) { host.RequestDiscard(Search); return Task.CompletedTask; }
        return host.Run(ReadAdminUsers);
    }
    private async Task ReadAdminUser()
    {
        adminUser = null; adminCompanyAccess = []; adminHistory = [];
        if (selectedAdminUser == null || !isOpen()) return;
        var detail = await api.UserDetail(selectedAdminUser.Id); AcceptAdminUser(detail); await ReadAdminHistory(0);
    }
    private void AcceptAdminUser(UserAdministrationDetail detail)
    {
        if (adminLookups == null || (selectedAdminUser != null && detail.User.Id != selectedAdminUser.Id))
            throw new ApiException(502, "Odpowiedź dotyczy innego użytkownika. Odśwież listę.");
        adminUser = detail; selectedAdminUser = detail.User; adminRoleUnconfirmed = false;
        administratorRole = detail.User.IsInstallationAdministrator;
        var existing = adminUsers.FirstOrDefault(x => x.Id == detail.User.Id);
        if (existing != null) adminUsers[adminUsers.IndexOf(existing)] = detail.User;
        else adminUsers.Insert(0, detail.User);
        adminCompanyAccess = adminLookups.Companies.Select(c => new CompanyAccessEditor(c, adminLookups.Permissions, detail.Access.SingleOrDefault(x => x.CompanyId == c.CompanyId))).ToArray();
        foreach (var company in adminCompanyAccess) company.PropertyChanged += (_, _) => { Changed(nameof(CanSaveUserAccess)); Changed(nameof(AdminDirtyStatus)); unsavedChanged(); };
    }
    public Task SaveAdminUserAccess() => host.Run(async () =>
    {
        if (adminUser == null || !isOpen() || IsArchivedAdminUser) return;
        if (HasRoleChanges) throw new ArgumentException("Zapisz lub porzuć zmianę roli systemowej przed zapisem praw firmowych.");
        var result = await api.SaveUserAccess(adminUser.User.Id, new(adminUser.ConcurrencyStamp, adminCompanyAccess.Select(x => x.Request()).ToArray()));
        AcceptAdminUser(result); await ReadAdminHistory(0);
        host.Report("Zapisano prawa. Dotychczasowe sesje użytkownika zostały unieważnione.");
    });
    public Task RefreshAdminUser()
    {
        if (host.IsBusy()) return Task.CompletedTask;
        void Refresh() { NewUserName = ""; _ = host.Run(ReadAdminUser); }
        if (HasAdminChanges) { host.RequestDiscard(Refresh); return Task.CompletedTask; }
        return host.Run(ReadAdminUser);
    }
    public async Task<TemporaryPasswordResponse?> CreateAdminUser(string? temporaryPassword = null)
    {
        TemporaryPasswordResponse? result = null;
        if (!CanManageUsers || HasRoleChanges || adminCompanyAccess.Any(x => x.IsDirty)) { host.Report("Zapisz lub porzuć szkic uprawnień przed utworzeniem konta."); host.ChangedAll(); return null; }
        await host.Run(async () =>
        {
            result = await api.CreateUser(new(NewUserName, temporaryPassword)); NewUserName = ""; selectedAdminUser = null;
            AcceptAdminUser(result.User); await ReadAdminHistory(0); host.Report("Utworzono konto. Przekaż hasło tymczasowe bezpiecznym kanałem.");
        });
        return result;
    }
    public async Task<TemporaryPasswordResponse?> ResetAdminPassword(string? temporaryPassword = null)
    {
        TemporaryPasswordResponse? result = null;
        if (!CanChangeSelectedAccount || adminUser == null) return null;
        if (HasAdminChanges) { host.Report("Zapisz lub porzuć niezapisane zmiany przed resetem hasła."); host.ChangedAll(); return null; }
        await host.Run(async () =>
        {
            var response = await api.ResetUserPassword(adminUser.User.Id, new(adminUser.ConcurrencyStamp, true, temporaryPassword));
            AcceptAdminUser(response.User); result = response;
            // No further API call here: resetting our own password revokes this session too.
            host.Report(temporaryPassword == null && result.IsGenerated
                ? "Zresetowano hasło i unieważniono sesje. Wymagana zmiana hasła przy logowaniu."
                : "Hasło użytkownika zostało zmienione. Przy następnym logowaniu użytkownik będzie musiał ustawić własne hasło");
        });
        return result;
    }
    public Task ToggleAdminBlock() => host.Run(async () =>
    {
        if (adminUser == null || !isOpen() || IsArchivedAdminUser) return;
        if (HasAdminChanges) throw new ArgumentException("Zapisz lub porzuć niezapisane zmiany przed zmianą stanu konta.");
        AcceptAdminUser(await api.BlockUser(adminUser.User.Id, new(adminUser.ConcurrencyStamp, !adminUser.User.IsBlocked, true)));
        await ReadAdminHistory(0); host.Report("Zapisano stan konta i unieważniono dotychczasowe sesje.");
    });
    public Task SaveAdministratorRole() => host.Run(async () =>
    {
        if (adminUser == null || !isOpen() || IsArchivedAdminUser) return;
        if (adminCompanyAccess.Any(x => x.IsDirty) || !string.IsNullOrWhiteSpace(NewUserName))
            throw new ArgumentException("Zapisz lub porzuć pozostałe zmiany przed zmianą roli systemowej.");
        if (!isInstallationAdministrator() || adminRoleUnconfirmed || string.Equals(adminUser.User.UserName, currentUser(), StringComparison.OrdinalIgnoreCase)) return;
        var id = adminUser.User.Id; var proposed = administratorRole;
        var failureContext = "Nie potwierdzono zapisu roli administratora instalacji.";
        var detailsConfirmed = false;
        try
        {
            AcceptAdminUser(await api.SaveAdministratorRole(id, new(adminUser.ConcurrencyStamp, proposed, true)));
            failureContext = "API potwierdziło zapis roli, ale nie udało się ponownie odczytać stanu użytkownika.";
            AcceptAdminUser(await api.UserDetail(id)); detailsConfirmed = true;
            failureContext = "Rola została zapisana i odczytana z serwera, ale nie udało się odświeżyć historii.";
            await ReadAdminHistory(0);
            host.Report(administratorRole == proposed
                ? "Zapisano rolę systemową i odczytano aktualny stan z serwera. Sesje użytkownika unieważniono. Dostęp do firm pozostaje bez zmian."
                : "API potwierdziło zapis, ale aktualny stan roli różni się od wybranej propozycji. Sprawdź stan odczytany z serwera.");
        }
        catch (Exception ex) when (MainViewModel.IsExpected(ex))
        {
            // A lost response may follow a committed write. Do not present the draft as a saved role.
            administratorRole = adminUser?.User.IsInstallationAdministrator ?? false;
            adminRoleUnconfirmed = !detailsConfirmed;
            throw ex is ApiException apiError
                ? new ApiException(apiError.StatusCode, failureContext + " " + apiError.Message) { Code = apiError.Code }
                : new ApiException(0, failureContext + " Nie można połączyć się z API. Sprawdź adres HTTPS i połączenie, a następnie odśwież szczegóły użytkownika.");
        }
    });
    public Task ArchiveAdminUser() => host.Run(async () =>
    {
        if (adminUser == null || !isOpen() || IsArchivedAdminUser) return;
        if (HasAdminChanges) throw new ArgumentException("Zapisz lub porzuć szkic przed usunięciem użytkownika.");
        AcceptAdminUser(await api.ArchiveUser(adminUser.User.Id, new(adminUser.ConcurrencyStamp, true)));
        if (!showArchivedUsers) await ReadAdminUsers();
        await ReadAdminHistory(0); host.Report("Usunięto użytkownika. Sesje i uprawnienia wyłączono; tożsamość i historia pozostają w archiwum.");
    });
    public async Task<TemporaryPasswordResponse?> RestoreAdminUser(bool newPerson, string? password)
    {
        TemporaryPasswordResponse? result = null;
        if (!CanRestoreAdminUser || adminUser == null) return null;
        if (HasAdminChanges) { host.Report("Zapisz lub porzuć szkic przed przywróceniem lub wykorzystaniem loginu."); host.ChangedAll(); return null; }
        await host.Run(async () =>
        {
            var response = await api.RestoreUser(adminUser.User.Id, new(adminUser.ConcurrencyStamp, true, password), newPerson);
            if (newPerson) selectedAdminUser = null;
            AcceptAdminUser(response.User); result = response; await ReadAdminHistory(0);
            host.Report(newPerson ? "Utworzono konto nowej osoby. Stara tożsamość pozostaje w archiwum. Nadaj świadomie nowe uprawnienia."
                : "Przywrócono tę samą osobę. Przy logowaniu wymagana jest zmiana hasła. Nadaj ponownie uprawnienia i role.");
        });
        return result;
    }
    private async Task ReadAdminHistory(int offset)
    {
        if (!isOpen()) return;
        var rows = await api.UserHistory(adminUser?.User.Id, offset);
        adminHistory = rows.Take(50).Select(x => new UserAdministrationHistoryRow(x, adminLookups!)).ToArray(); AdminHistoryHasNext = rows.Length > 50; adminHistoryOffset = offset;
    }
    public Task LoadAdminHistory(int direction = 0) => host.Run(() => ReadAdminHistory(Math.Max(0, adminHistoryOffset + direction * 50)));

    // Wywołuje ChangedAll okna — ekran odświeża się razem z resztą okna, jak przed wydzieleniem.
    internal void Refresh() => Changed(string.Empty);
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
