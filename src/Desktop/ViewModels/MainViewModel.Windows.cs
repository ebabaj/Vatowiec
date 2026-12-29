using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-093: kilka firm naraz — każda we własnym oknie. Nowe okno korzysta z trwającego logowania (bez hasła i bez zapisywania sesji),
// a serwer jak zawsze sprawdza dostęp do firmy przy każdym żądaniu.
public sealed partial class MainViewModel
{
    public ProgramWindows Windows { get; init; } = new();
    private SharedConnection? connection;
    // Kto i w jakiej firmie pracował, gdy sesja wygasła — po zalogowaniu w innym oknie to okno wraca do pracy bez drugiego logowania.
    private (string LoginKey, Guid UserId, Guid? CompanyId)? interrupted;

    public bool CanOpenAnotherWindow => !disposed && personalFailure == null && api != null && session is { MustChangePassword: false } && Windows.Show != null;
    public bool CanOpenSelectedInNewWindow => IsCompanySelection && selectedCompany != null && CanOpenAnotherWindow;
    public Task OpenSelectedInNewWindow() => selectedCompany is { } company ? OpenInNewWindow(company) : Task.CompletedTask;

    // Firma otwarta już w innym oknie nie otwiera się drugi raz — program pokazuje tamto okno.
    public Task OpenInNewWindow(CompanyResponse company)
    {
        if (!CanOpenAnotherWindow) return Task.CompletedTask;
        if (Windows.Models.FirstOrDefault(x => x.profile?.CompanyId == company.CompanyId) is { } opened) { Windows.BringToFront(opened); return Task.CompletedTask; }
        var next = Another();
        Windows.Show!(next, this);
        next.SelectedCompany = company;
        return next.OpenCompany();
    }

    public void OpenCompanyListWindow()
    {
        if (!CanOpenAnotherWindow) return;
        var next = Another();
        Windows.Show!(next, this);
        _ = next.RefreshCompanies();
    }

    private MainViewModel Another()
    {
        var next = new MainViewModel(customConnect, clock, preferencesStore, credentialStore, configuredApiAddress, trustStore) { Windows = Windows, KsefNoticeStore = KsefNoticeStore, LocalBackups = LocalBackups };
        next.Join(this);
        return next;
    }

    private void Join(MainViewModel source)
    {
        connection?.Release();
        connection = source.connection!.Share(); api = connection.Api;
        session = source.session; signedInLoginTarget = source.signedInLoginTarget;
        loginPreferences = source.loginPreferences; loginPreferencesLoaded = loginInitialized = true;
        apiAddress = source.apiAddress; userName = source.userName; companies = source.menuCompanies ?? source.companies;
        interrupted = null; message = "";
        ApplyLoginFlags();
        if (signedInLoginTarget is { } target) { ApplyTableZoomPreference(target); ApplyAutoFilterPreference(target); ApplySortPreference(target); ApplyMenuPreference(target); }
        ChangedAll();
    }

    // Po zalogowaniu wracają okna tego samego użytkownika, którym wygasła sesja — każde do swojej firmy.
    private void ResumeOtherWindows()
    {
        interrupted = null;
        if (session is not { MustChangePassword: false } current || signedInLoginTarget is not { } target) return;
        foreach (var other in Windows.Models.Where(x => !ReferenceEquals(x, this)).ToArray())
        {
            if (!other.IsLogin || other.busy || other.disposed || other.interrupted is not { } work || work.UserId != current.UserId || work.LoginKey != target.Key) continue;
            other.Join(this);
            if (companies.FirstOrDefault(x => x.CompanyId == work.CompanyId) is not { } company) continue;
            other.SelectedCompany = company;
            _ = other.OpenCompany();
        }
    }

    // Wylogowanie i zmiana hasła kończą sesję we wszystkich oknach, więc najpierw każde musi mieć zapisaną pracę.
    private MainViewModel[] SessionWindows => [.. Windows.Models.Where(x => !ReferenceEquals(x, this) && x.connection != null && ReferenceEquals(x.connection, connection))];
    private string? UnfinishedWindow()
    {
        if (SessionWindows.FirstOrDefault(x => x.busy || x.IsTableLayoutSaving || x.HasUnsavedChanges) is not { } other) return null;
        Windows.BringToFront(other);
        var place = other.CurrentCompany.Length > 0 ? $"W oknie firmy „{other.CurrentCompany}”" : "W innym oknie programu";
        return place + (other.HasUnsavedChanges ? " są niezapisane zmiany. Zapisz je albo zamknij to okno, a potem spróbuj ponownie."
            : " trwa operacja. Poczekaj na jej koniec i spróbuj ponownie.");
    }
    private void CloseSessionWindows() { foreach (var other in SessionWindows) Windows.Close(other); }

    // Układ tabel jest wspólny dla użytkownika: zapisany w jednym oknie obowiązuje od razu w pozostałych, bez pytania o konflikt z samym sobą.
    private void ShareTableLayout(string table)
    {
        foreach (var other in Windows.Models.Where(x => !ReferenceEquals(x, this) && x.session?.UserId == session?.UserId && x.connection == connection)) _ = other.RefreshSharedLayout(table);
    }
    private async Task RefreshSharedLayout(string table)
    {
        if (api is not { } client || profile is not { } company || disposed || !tableViews.ContainsKey(table)) return;
        var epoch = layoutEpoch;
        try
        {
            var saved = await client.TableView(company.CompanyId, table);
            if (disposed || epoch != layoutEpoch || profile?.CompanyId != company.CompanyId || layoutConflict != null) return;
            if (pendingTableLayouts.ContainsKey(table)) tableViews[table] = View(table) with { UserVersion = saved.UserVersion, InstallationVersion = saved.InstallationVersion };
            else { tableViews[table] = saved; confirmedTableViews[table] = saved; }
            NotifyTableLayout(table);
        }
        catch (Exception ex) when (IsExpected(ex)) { /* Układ wczyta się przy następnym otwarciu firmy; zapis i tak sprawdza wersję. */ }
    }
}
