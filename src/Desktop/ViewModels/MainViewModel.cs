using System.ComponentModel;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

public sealed partial class MainViewModel : INotifyPropertyChanged, IDisposable
{
    private readonly Func<string, IVatowiecApiClient> connect;
    private readonly Func<string, IVatowiecApiClient>? customConnect; // przekazywane kolejnym oknom (ADR-093)
    private readonly TimeProvider clock;
    private IVatowiecApiClient? api;
    private SessionResponse? session;
    private bool busy;
    private string message = "";
    private CompanyResponse[] companies = [];
    private CompanyResponse? selectedCompany;
    private CompanyProfileResponse? profile;
    private readonly System.Collections.ObjectModel.ObservableCollection<ContractorResponse> contractors = [];
    private bool contractorsLoaded;
    private bool disposed;
    private string? personalFailure;
    public bool IsPersonal => PersonalApiIdentity.TryParse(configuredApiAddress ?? "", out _);
    public bool IsPersonalUnavailable => personalFailure != null;
    public void NotifyPersonalFailure(string error)
    {
        personalFailure = error; message = error;
        if (!busy) ResetSession();
        ChangedAll();
    }

    public MainViewModel(Func<string, IVatowiecApiClient>? connect = null, TimeProvider? clock = null,
        ILoginPreferencesStore? preferencesStore = null, ILoginCredentialStore? credentialStore = null, string? apiAddressOverride = null,
        IServerTrustStore? trustStore = null)
    {
        this.trustStore = trustStore ?? new MemoryServerTrustStore();
        customConnect = connect;
        this.connect = connect ?? (address => VatowiecApiClient.Connect(address, FindTrust(address)));
        this.clock = clock ?? TimeProvider.System;
        this.preferencesStore = preferencesStore ?? new MemoryLoginPreferencesStore();
        this.credentialStore = credentialStore ?? new UnavailableLoginCredentialStore();
        configuredApiAddress = apiAddressOverride ?? Environment.GetEnvironmentVariable("VATOWIEC_API_URL");
        apiAddress = configuredApiAddress ?? "https://localhost:7243";
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool IsBusy => busy;
    public bool CanInteract => !busy && personalFailure == null;
    public bool IsLogin => session is null;
    public bool IsCompanySelection => session is not null && profile is null && !IsOwnPasswordChange && !IsInstallationArea;
    public bool IsWorkspace => session is not null && profile is not null;
    public string CurrentUser => session?.UserName ?? "";
    public string CurrentCompany => profile?.Name ?? "";
    // ADR-054 §6: na jednym komputerze sesja trwa do zamknięcia programu — godzina końca nic by nie mówiła.
    public string SessionExpiry => session is null || IsPersonal ? "" : $"Sesja do: {session.ExpiresAtUtc.ToLocalTime():HH:mm}";
    public string Message => message;
    // ADR-079: kolor komunikatu według rodzaju. Rodzaj nadany jawnie (błąd z Run, ostrzeżenie o zablokowanej komórce)
    // obowiązuje, dopóki komunikat ma ten sam tekst; inny tekst — rozpoznanie MessageTones.Infer.
    private (string Text, MessageTone Tone)? messageTone;
    public MessageTone MessageTone => messageTone is { } tagged && tagged.Text == message ? tagged.Tone : MessageTones.Infer(message);
    public Avalonia.Media.IBrush MessageBrush => MessageTones.Brush(MessageTone);
    // ADR-092 §3.6: linia komunikatów nad paskiem stanu znika, gdy nie ma czego pokazać; na czas operacji zostaje, żeby ekran nie skakał.
    private bool heldMessageBar;
    public bool ShowsMessageBar => message.Length > 0 || busy && heldMessageBar || IsWorkspace && (TableLayoutStatus.Length > 0 || HasTableLayoutSaveError);
    private void MarkMessage(MessageTone tone) => messageTone = (message, tone);
    public CompanyResponse[] Companies => companies;
    public CompanyResponse? SelectedCompany
    {
        get => selectedCompany;
        set
        {
            // Ukryta lista wyboru firm po odświeżeniu traci zaznaczenie; otwartej firmy to nie dotyczy, bo od niej zależą prawa i menu.
            if (value is null && profile is not null) return;
            selectedCompany = value; Changed(); Changed(nameof(CanSetDefaultCompany)); Changed(nameof(CanOpenSelectedInNewWindow));
        }
    }
    public System.Collections.ObjectModel.ObservableCollection<ContractorResponse> Contractors => contractors;
    public bool CanViewContractors => IsWorkspace && selectedCompany?.CanViewContractors == true;
    public bool CannotViewContractors => IsWorkspace && !CanViewContractors;
    // ADR-079 §10: pod tabelą tylko ładowanie, błąd odczytu i brak wyników; liczba kontrahentów — na pasku stanu okna.
    public string ContractorStatus => !CanViewContractors ? "" : IsContractorLoading ? "Ładowanie kontrahentów…" : !contractorsLoaded ? "Nie wczytano danych. Wybierz Odśwież, aby ponowić."
        : contractors.Count == 0 ? "Brak kontrahentów spełniających filtry." : "";

    public async Task Login(string password)
    {
        if (busy || disposed || !IsLogin) return;
        await Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(UserName)) throw new ArgumentException("Wpisz login i hasło.");
            var target = new LoginTarget(ApiAddress, UserName);
            var remember = RememberCredentials; var automatic = AutomaticLogin;
            var warning = ReadLoginPreferences();
            target = new(target.ApiAddress, target.UserName, loginPreferences.Find(target)?.UserId);
            if (string.IsNullOrEmpty(password) && target.UserId != null && credentialStore.Contains(target))
                password = credentialStore.Read(target) ?? "";
            if (string.IsNullOrEmpty(password)) throw new ArgumentException("Wpisz hasło. Nie znaleziono zapamiętanego poświadczenia dla tego serwera i loginu.");
            ResetSession();
            api = connect(target.ApiAddress);
            connection = new(api);
            session = await api.Login(target.UserName, password);
            if (session.UserId == Guid.Empty) { ResetSession(); throw new ApiException(502, "API nie zwróciło identyfikatora użytkownika. Wymagana jest aktualna wersja serwera."); }
            if (target.UserId != null && target.UserId != session.UserId)
            {
                var newId = session.UserId;
                try { await api.Logout(); } catch (Exception ex) when (IsExpected(ex)) { }
                try { credentialStore.Delete(target); } catch (LocalLoginStorageException) { }
                ResetSession(); rememberCredentials = automaticLogin = false;
                var clean = new LoginProfilePreferences(target.ApiAddress, target.UserName, UserId: newId);
                loginPreferences = loginPreferences.WithProfile(clean, makeLast: true);
                try { preferencesStore.Save(loginPreferences); } catch (LocalLoginStorageException) { }
                message = "Ten login należy do innej tożsamości użytkownika. Odrzucono zapamiętane dane, autologowanie i firmę domyślną. Zaloguj się ponownie ręcznie.";
                password = ""; return;
            }
            target = new(target.ApiAddress, target.UserName, session.UserId);
            signedInLoginTarget = target;
            ApplyTableZoomPreference(target); ApplyAutoFilterPreference(target); ApplySortPreference(target); ApplyMenuPreference(target);
            if (session.MustChangePassword)
            {
                password = "";
                message = "Przed dalszą pracą ustaw nowe własne hasło. Poświadczenie nie zostanie zapamiętane przed zakończeniem zmiany.";
                ChangedAll(); return;
            }
            if (!startingAutomaticLogin) warning = RememberSuccessfulLogin(target, password, remember, automatic) ?? warning;
            password = "";
            ChangedAll();
            companies = await api.Companies();
            if (warning != null) message = warning;
            ResumeOtherWindows();
            await OpenDefaultCompanyAfterLogin(target);
            ChangedAll();
        });
        if (session is null) ResetSession();
        password = "";
    }

    public Task RefreshCompanies() => Run(async () =>
    {
        if (api is null || session is null) return;
        companies = [];
        selectedCompany = null;
        companies = await api.Companies();
    });

    public Task OpenCompany() => Run(OpenCompanyCore);

    private async Task OpenCompanyCore()
    {
        if (api is null || session is null || selectedCompany is null)
            throw new ArgumentException("Wybierz firmę z listy.");
        if (signedInLoginTarget?.UserId != session.UserId || session.UserId == Guid.Empty)
            throw new ApiException(401, "Nie potwierdzono tożsamości użytkownika. Zaloguj się ponownie.");
        var company = selectedCompany;
        var id = company.CompanyId;
        ClearCompanyData();
        var result = await api.Profile(id);
        if (result.CompanyId != id) throw new ApiException(502, "API zwróciło dane innej firmy. Odmowa wyświetlenia danych.");
        profile = result;
        selectedCompany = company; // lista firm mogła w tym czasie zgubić zaznaczenie
        CreateCompanyBackups(id);
        await ReadTableViews();
        // ADR-056: po otwarciu firmy pulpit; kartoteki użytkownik otwiera z menu.
        _ = companyBackups?.CheckBackupReminder();
        _ = KsefPendingTick();
    }

    public Task OpenClickedCompany(CompanyResponse company)
    {
        if (busy || !IsCompanySelection || !companies.Contains(company)) return Task.CompletedTask;
        SelectedCompany = company;
        return OpenCompany();
    }

    public Task LoadContractors() => LoadPage(0);
    private CancellationTokenSource? contractorLoad;
    private long contractorLoadGeneration;
    public bool IsContractorLoading { get; private set; }
    private void CancelContractorLoading()
    {
        contractorLoadGeneration++;
        contractorLoad?.Cancel(); contractorLoad?.Dispose(); contractorLoad = null;
        IsContractorLoading = false;
    }
    // ADR-057: jedna lista bez stron — LoadPage(0) wczytuje od początku, LoadMoreContractors
    // dopisuje kolejną porcję przy przewijaniu (ten sam filtr i sortowanie, zaznaczenie zostaje).
    public Task LoadMoreContractors() =>
        hasNextPage && contractorsLoaded && !IsContractorLoading && !busy ? LoadPage(contractors.Count) : Task.CompletedTask;
    private readonly TableChunks<ContractorResponse> contractorChunks = new(x => x.Id, x => x.RowVersion);
    private async Task LoadPage(int offset)
    {
        CancelContractorLoading();
        if (disposed || api == null || profile == null || screen != ActiveScreen.Contractors) return;
        if (!CanViewContractors) { message = "Brak uprawnień do kartoteki kontrahentów."; ChangedAll(); return; }
        if (!CanBrowse) return;
        CheckExpiry();
        if (api == null || profile == null) return;
        var generation = contractorLoadGeneration;
        var client = api; var companyId = profile.CompanyId; var identity = session?.UserId;
        contractorLoad = new(); var token = contractorLoad.Token;
        var filter = (SearchText.Trim(), FilterCountry.Trim(), ShowInactiveContractors, (TableSorts.Format(ContractorSort) ?? "") + "|" + FilterKey("Contractors") + "|" + ShowOutsideContractors);
        if (filter != loadedFilter || offset != contractors.Count) offset = 0;
        if (offset == 0) { contractors.Clear(); selectedContractor = null; contractorsLoaded = false; contractorCount = null; KeepFailedCellStates(); }
        IsContractorLoading = true;
        ChangedAll();
        try
        {
            var request = new ContractorSearchRequest(filter.Item1, Active: ActiveRows.Hides(ShowInactiveContractors, ContractorFilters) ? true : null,
                Offset: TableChunks.Offset(offset), Limit: TableChunk + 1, VisibleColumns: ContractorTable.VisibleColumns,
                Sort: ContractorSort.Length == 0 ? null : ContractorSort, Filters: ContractorFilters.Length == 0 ? null : ContractorFilters,
                IncludeOutside: ShowOutsideContractors);
            Task<ContractorResponse[]> Page(int start, int limit) => client.SearchContractors(companyId, request with { Offset = start, Limit = limit }, CancellationToken.None);
            var rows = await client.SearchContractors(companyId, request, token);
            if (token.IsCancellationRequested || generation != contractorLoadGeneration || profile?.CompanyId != companyId || session?.UserId != identity) return;
            // ADR-079 §10: liczba kontrahentów na pasku stanu (te same kryteria co lista).
            if (offset == 0) contractorCount = await TableCounts.Read(() => client.CountContractors(companyId, request with { Offset = 0, Limit = 1 }));
            if (token.IsCancellationRequested || generation != contractorLoadGeneration || profile?.CompanyId != companyId || session?.UserId != identity) return;
            if (rows.Any(x => x.CompanyId != companyId)) throw new ApiException(502, "API zwróciło dane innej firmy. Odmowa wyświetlenia danych.");
            foreach (var row in contractorChunks.Accept(rows, offset, contractors, Page)) contractors.Add(row);
            if (offset == 0 && reselectContractorId is { } reselect) { selectedContractor = contractors.FirstOrDefault(x => x.Id == reselect); reselectContractorId = null; }
            hasNextPage = contractorChunks.More; loadedFilter = filter; contractorsLoaded = true;
            if (offset == 0) _ = LoadCellDictionaries(client, companyId);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception ex) when (IsExpected(ex))
        {
            if (generation != contractorLoadGeneration) return;
            if (ex is ApiException { StatusCode: 401 }) ResetSession();
            else if (ex is ApiException { StatusCode: 403, Code: "user_password_change_required" })
            {
                ClearCompanyData(); ResetUsersSettings(); ResetGusSettings(); ResetPasswordPolicy();
                if (session != null) session = session with { MustChangePassword = true };
            }
            else if (ex is ApiException { StatusCode: 403 }) ClearCompanyData();
            message = ex is ApiException error ? error.Message : "Nie można połączyć się z API i wczytać kartoteki. Sprawdź połączenie i wybierz Odśwież.";
            CaptureForReport(ex);
            MarkMessage(MessageTone.Error);
            ChangedAll();
        }
        finally { if (generation == contractorLoadGeneration) { IsContractorLoading = false; ChangedAll(); } }
    }

    public Task ChangeCompany() => Run(async () =>
    {
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = ChangeCompany(); }); return; }
        ClearCompanyData();
        selectedCompany = null;
        companies = [];
        ChangedAll();
        if (api is not null) companies = await api.Companies();
    });

    // ADR-092 §11.9: przełączenie firmy wprost z menu. Dostęp i nazwę sprawdza świeża lista firm z serwera; gdy firmy na niej nie ma,
    // zostaje otwarta dotychczasowa. Po przełączeniu — pulpit, jak po otwarciu firmy (ADR-056).
    public Task SwitchCompany(Guid companyId)
    {
        if (busy || api is null || profile is null || profile.CompanyId == companyId) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = SwitchCompany(companyId); }); return Task.CompletedTask; }
        return Run(async () =>
        {
            var list = await api.Companies();
            menuCompanies = list;
            var target = list.FirstOrDefault(x => x.CompanyId == companyId) ?? throw new ArgumentException("Nie masz już dostępu do tej firmy.");
            companies = list; selectedCompany = target;
            await OpenCompanyCore();
        });
    }

    // Lista firm w menu; wczytywana przy każdym rozwinięciu, bez blokowania ekranu. Bez połączenia zostaje lista z logowania.
    private CompanyResponse[]? menuCompanies;
    public MenuCompany[] MenuCompanies => session is null || profile is null ? [] :
        [.. (menuCompanies ?? companies).OrderBy(x => x.Name, StringComparer.CurrentCultureIgnoreCase).Select(x => new MenuCompany(x, x.CompanyId == profile.CompanyId))];
    public async Task LoadMenuCompanies()
    {
        if (api is not { } client || session is not { } current) return;
        try
        {
            var list = await client.Companies();
            if (session?.UserId != current.UserId || disposed) return;
            menuCompanies = list; Changed(nameof(MenuCompanies));
        }
        catch (Exception ex) when (IsExpected(ex)) { /* Wybór firmy i tak sprawdza dostęp na serwerze. */ }
    }

    public Task Logout()
    {
        if (busy || disposed) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = Logout(); }); return Task.CompletedTask; }
        if (UnfinishedWindow() is { } unfinished) { message = "Nie wylogowano. " + unfinished; MarkMessage(MessageTone.Warning); ChangedAll(); return Task.CompletedTask; }
        CloseSessionWindows();
        // An explicit logout must also disable startup login if CheckExpiry in Run
        // discovers that the server session has just expired.
        var preferenceWarning = DisableAutomaticLogin();
        return Run(async () =>
        {
            try { if (api is not null) await api.Logout(); }
            catch (Exception ex) when (IsExpected(ex))
            {
                if (ex is not ApiException { StatusCode: 401 })
                    message = "Wylogowano lokalnie. Nie potwierdzono wylogowania na serwerze; sesja wygaśnie zgodnie z terminem ważności.";
            }
            finally
            {
                ResetSession(); interrupted = null;
                if (preferenceWarning != null) message = preferenceWarning + " " + message;
            }
        });
    }

    // Nie usuwamy sesji podczas aktywnego żądania. Run ponownie sprawdzi termin po odpowiedzi.
    public void CheckExpiry()
    {
        // ADR-054: praca przesuwa termin sesji; przejmujemy go z ostatniej odpowiedzi serwera.
        if (session is not null && api?.SessionExpiresAtUtc is { } serverExpiry && serverExpiry != session.ExpiresAtUtc)
        {
            session = session with { ExpiresAtUtc = serverExpiry };
            Changed(nameof(SessionExpiry)); Changed(nameof(StatusBarText));
        }
        if (!busy && session is not null && clock.GetUtcNow() >= session.ExpiresAtUtc)
        {
            ResetSession();
            message = "Sesja wygasła. Zaloguj się ponownie.";
            ChangedAll();
        }
    }

    private Func<bool> ListAbandoned()
    {
        var company = selectedCompany?.CompanyId;
        return () => disposed || session is null || selectedCompany?.CompanyId != company;
    }

    private async Task Run(Func<Task> action)
    {
        if (busy || disposed || personalFailure != null) return;
        var wasAuthenticated = session is not null;
        CheckExpiry();
        if (wasAuthenticated && session is null) return;
        heldMessageBar = message.Length > 0;
        busy = true;
        message = "";
        ChangedAll();
        var failed = false;
        try { await action(); }
        catch (ApiException ex)
        {
            failed = true;
            if (ex.StatusCode == 403 && ex.Code == "user_password_change_required")
            {
                ClearCompanyData(); ResetUsersSettings(); ResetGusSettings(); ResetPasswordPolicy();
                if (session != null) session = session with { MustChangePassword = true };
                message = "Hasło wymaga zmiany. Ustaw własne hasło przed dalszą pracą.";
                failed = false;
                return;
            }
            if (ex.StatusCode == 403 && (IsUsersSettings || IsPasswordPolicyScreen || IsCompanyOperationsScreen || IsServerCertificateScreen || IsExchangeRateAdministrationScreen || IsPrintTemplatesScreen || IsTaxRulesScreen || IsJpkDefinitionsScreen || IsOwnFieldsScreen))
            {
                ResetUsersSettings(); ResetGusSettings(); ResetPasswordPolicy();
                if (session != null) session = session with { IsInstallationAdministrator = false };
            }
            if (ex.StatusCode == 401) ResetSession();
            if (ex.StatusCode == 403) ClearCompanyData();
            if (ex.StatusCode == 403 && screen == ActiveScreen.InstallationSettings)
            {
                if (session != null) session = session with { IsInstallationAdministrator = false };
                ResetGusSettings();
            }
            message = ex.Message;
            CaptureForReport(ex);
        }
        catch (LocalLoginStorageException ex) { failed = true; message = ex.Message; }
        catch (ArgumentException ex) { failed = true; message = ex.Message; }
        catch (Exception ex) when (IsExpected(ex))
        {
            failed = true;
            message = IsPersonal ? ex switch
            {
                TaskCanceledException => "Przekroczono czas oczekiwania na odpowiedź programu. Sprawdź ostatni zapis, zamknij program i uruchom go ponownie.",
                JsonException => "Program zwrócił nieprawidłową odpowiedź. Zainstaluj VATowca ponownie — dane zostaną zachowane.",
                _ => "Utracono połączenie z bazą programu na tym komputerze. Zamknij VATowca i uruchom go ponownie. Zapisane dane pozostają zachowane."
            } : ex switch
            {
                HttpRequestException { HttpRequestError: HttpRequestError.SecureConnectionError } => SecureConnectionMessage(),
                TaskCanceledException =>
                    "Przekroczono czas oczekiwania na API. Sprawdź adres serwera, połączenie LAN lub VPN i dostępność API. Spróbuj ponownie.",
                JsonException =>
                    "Serwer nie zwrócił prawidłowej odpowiedzi API VATowca. Sprawdź adres serwera i zgodność wersji klienta oraz API.",
                _ => "Nie można połączyć się z API. Sprawdź adres HTTPS serwera, połączenie LAN lub VPN i dostępność API. localhost oznacza ten komputer. Spróbuj ponownie."
            };
            CaptureForReport(ex);
        }
        finally
        {
            busy = false;
            if (disposed) ResetSession();
            if (personalFailure != null) { ResetSession(); message = personalFailure; failed = true; }
            if (failed) MarkMessage(MessageTone.Error);
            CheckExpiry();
            ChangedAll();
        }
    }

    // Ostatnia linia obrony dla obsługi zdarzeń UI (UiActions, ADR-046): komunikat zamiast zamknięcia
    // programu. Treści wyjątku nie pokazujemy ani nie logujemy — może zawierać dane formularza.
    public void ReportUnexpectedError(Exception error)
    {
        message = "Wystąpił nieoczekiwany błąd programu (" + error.GetType().Name + "). Operacja mogła nie zostać wykonana. " +
            "Odśwież dane przed ponowieniem; jeśli błąd się powtarza, zgłoś go administratorowi.";
        MarkMessage(MessageTone.Error);
        CaptureForReport(error, unexpected: true);
        ChangedAll();
    }

    internal static bool IsExpected(Exception ex) => ex is ApiException or HttpRequestException or TaskCanceledException or JsonException;
    private void ClearCompanyData()
    {
        CancelContractorLoading();
        ResetTableViews();
        ResetTableSorts();
        ResetTableFilters(); ResetCellEditing(); ClearReturns(); workingPeriod = null;
        var company = profile?.CompanyId;
        profile = null;
        Leave(ActiveScreen.Contractors);
        contractors.Clear();
        contractorsLoaded = false;
        ClearContractorState();
        ResetDataPortSettings();
        ResetCurrencyState();
        ClearBackupState();
        ResetDocumentArea();
        if (company != null) DocumentTempFiles.Clear(company: company); // tylko pliki tej firmy — inne okna mogą mieć otwarte swoje (ADR-093)
        SetKsefPending(null);
    }
    private void ResetSession()
    {
        lastServerVersion = api?.ServerVersion ?? lastServerVersion; // ADR-090: zgłoszenie po utracie połączenia
        if (session is not null && signedInLoginTarget is { } worked) interrupted = (worked.Key, session.UserId, profile?.CompanyId);
        connection?.Release(); connection = null;
        api = null;
        session = null;
        signedInLoginTarget = null;
        Leave(ActiveScreen.OwnPassword); ResetUsersSettings();
        ResetPasswordPolicy();
        ResetGusSettings();
        ResetKsefLighthouse();
        companies = []; menuCompanies = null; newCompany = null;
        selectedCompany = null;
        ClearCompanyData();
    }
    private void Changed([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        FollowTrail(name);
        if (name != nameof(Message)) return;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(MessageBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(ShowsMessageBar)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanReportError)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CanOpenPrinted)));
    }
    private void ChangedAll() { FollowDashboard(); Changed(string.Empty); taxSettings?.Refresh(); documentSettings?.Refresh(); currencies?.Refresh(); users?.Refresh(); companyOperationsScreen?.Refresh(); newCompany?.Refresh(); companyBackups?.Refresh(); passwordPolicyScreen?.Refresh(); installationSettings?.Refresh(); companyIntegrations?.Refresh(); card?.Refresh(); }
    public void Dispose()
    {
        disposed = true;
        CancelContractorLoading();
        if (!busy) ResetSession();
    }
}
