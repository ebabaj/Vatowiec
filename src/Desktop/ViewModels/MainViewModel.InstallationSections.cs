namespace Vatowiec.Desktop.ViewModels;

// ADR-110: działy Ustawień instalacji. Nowe ustawienie instalacji dopisz tutaj — lista po lewej, droga w zgłoszeniu i skróty korzystają z tego wykazu.
public static class InstallationSections
{
    public const string NewCompany = "NewCompany", Restore = "Restore", DeleteCompany = "DeleteCompany", Users = "Users", PasswordPolicy = "PasswordPolicy",
        ServerCertificate = "ServerCertificate", Gus = "Gus", Mf = "Mf", Vies = "Vies", JpkGateway = "JpkGateway", Sms = "Sms", ExchangeRates = "ExchangeRates",
        TaxRules = "TaxRules", JpkDefinitions = "JpkDefinitions", PrintTemplates = "PrintTemplates", OwnFields = "OwnFields";

    /// <param name="OpensScreen">Dział z dużą tabelą otwiera własny ekran na całą szerokość.</param>
    public sealed record Item(string Key, string Group, string Title, string AutomationId, string Hint, bool OpensScreen = false);

    public static readonly Item[] All =
    [
        new(NewCompany, "FIRMY", "Nowa firma", "OpenCompanyOperations", "Zakłada firmę z własną bazą danych."),
        new(Restore, "FIRMY", "Kopie i odtwarzanie", "OpenRestoreSection", "Ustawienia kopii zapasowych wszystkich firm i odtwarzanie firmy z kopii."),
        new(DeleteCompany, "FIRMY", "Usuwanie firmy", "OpenDeleteCompany", "Usuwa firmę razem z jej bazą, z kopią archiwalną albo bez niej."),
        new(Users, "UŻYTKOWNICY", "Użytkownicy i prawa", "OpenUsers", "Konta, hasła tymczasowe, dostęp do firm i rola administratora instalacji.", true),
        new(PasswordPolicy, "UŻYTKOWNICY", "Polityka haseł", "OpenPasswordPolicy", "Wymagania dla haseł wszystkich użytkowników."),
        new(ServerCertificate, "UŻYTKOWNICY", "Certyfikat serwera", "OpenServerCertificate", "Certyfikat HTTPS serwera i kod połączenia dla stacji."),
        new(Gus, "POŁĄCZENIA", "GUS", "OpenGus", "Dane firm z rejestru REGON: środowisko, klucz i próg zgodności nazwy."),
        new(Mf, "POŁĄCZENIA", "Wykaz VAT (MF)", "OpenMf", "Status VAT i rachunki kontrahentów z wykazu Ministerstwa Finansów."),
        new(Vies, "POŁĄCZENIA", "VIES", "OpenVies", "Sprawdzanie numerów VAT UE."),
        new(JpkGateway, "POŁĄCZENIA", "Bramka JPK", "OpenJpkGateway", "Wysyłka deklaracji i plików JPK do Ministerstwa Finansów."),
        new(Sms, "POŁĄCZENIA", "SMS-fly", "OpenSmsFly", "Konto do SMS-ów o podatkach, wspólne dla wszystkich firm."),
        new(ExchangeRates, "POŁĄCZENIA", "Kursy NBP", "OpenExchangeRates", "Codzienne pobieranie kursów walut."),
        new(TaxRules, "PODATKI I WYDRUKI", "Reguły podatkowe", "OpenTaxRules", "Stawki, progi, odliczenia i formuły na każdy rok. Zmienia się je bez nowej wersji programu.", true),
        new(JpkDefinitions, "PODATKI I WYDRUKI", "Pliki JPK", "OpenJpkDefinitions", "Nowy wzór JPK i reguły wypełniania jego pól. Zmienia się je bez nowej wersji programu.", true),
        new(PrintTemplates, "PODATKI I WYDRUKI", "Wydruki", "OpenPrintTemplates", "Wygląd wydruków, na przykład księgi przychodów i rozchodów. Zmienia się go bez nowej wersji programu.", true),
        new(OwnFields, "PODATKI I WYDRUKI", "Pola własne", "OpenOwnFields", "Dodatkowe pola w kartotekach, dokumentach i ewidencjach wszystkich firm.", true)
    ];

    public static Item Of(string key) => All.Single(x => x.Key == key);
}

public sealed partial class MainViewModel
{
    // Działy z formularzem na wspólnym ekranie; pozostałe (InstallationSections.Item.OpensScreen) mają własny.
    public bool IsInstallationFrame => session != null && !IsOwnPasswordChange &&
        screen is ActiveScreen.InstallationSettings or ActiveScreen.PasswordPolicy or ActiveScreen.ServerCertificate or ActiveScreen.ExchangeRates or ActiveScreen.CompanyOperations;

    public string InstallationSection => screen switch
    {
        ActiveScreen.PasswordPolicy => InstallationSections.PasswordPolicy,
        ActiveScreen.ServerCertificate => InstallationSections.ServerCertificate,
        ActiveScreen.ExchangeRates => InstallationSections.ExchangeRates,
        ActiveScreen.CompanyOperations => companyOperationsScreen?.Part ?? InstallationSections.NewCompany,
        _ => installationSettings?.Section ?? InstallationSections.Gus
    };
    public InstallationSections.Item InstallationSectionItem => InstallationSections.Of(InstallationSection);
    public bool IsConnectionSection => IsGusSettings && installationSettings?.IsServiceSection == true;
    public bool IsSmsFlySection => IsGusSettings && installationSettings?.IsSmsSection == true;
    // Po zamknięciu ekranu z tabelą (np. Użytkownicy) lista zostaje na jego dziale.
    public bool IsScreenSection => IsGusSettings && InstallationSectionItem.OpensScreen;

    public SettingsSectionGroup[] InstallationSectionGroups => !IsInstallationFrame ? [] :
        [.. InstallationSections.All.Where(x => !IsPersonal || x.Key != InstallationSections.ServerCertificate).GroupBy(x => x.Group).Select(g => new SettingsSectionGroup(g.Key, [.. g.Select(Section)]))];

    private SettingsSection Section(InstallationSections.Item item)
    {
        var (state, tone) = StateOf(item.Key);
        return new(item.Key, item.Title, new WorkspaceCommand(() => Fire(() => OpenInstallationSection(item.Key)), () => CanOpenGusSettings), item.Key == InstallationSection, item.AutomationId, state, tone, item.OpensScreen, item.Hint);
    }

    private (string, SettingsTone) StateOf(string key)
    {
        if (installationSettings is not { } s) return ("", SettingsTone.Neutral);
        return key switch
        {
            InstallationSections.Gus when s.EnvironmentOf("GUS") == "Production" && s.IsGusKeyConfigured == false => ("brak klucza", SettingsTone.Attention),
            InstallationSections.Gus => Environment("GUS"),
            InstallationSections.Mf => Environment("MF"),
            InstallationSections.Vies => Environment("VIES"),
            InstallationSections.JpkGateway => Environment("JPK"),
            InstallationSections.Sms when s.Sms.KeyConfigured is { } configured => (configured ? "klucz zapisany" : "brak klucza", SettingsTone.Neutral),
            _ => ("", SettingsTone.Neutral)
        };
        (string, SettingsTone) Environment(string source) => s.EnvironmentOf(source) switch
        {
            "Production" => ("PRODUKCJA", SettingsTone.Good),
            null => ("", SettingsTone.Neutral),
            _ => ("TEST", SettingsTone.Attention)
        };
    }

    // Niezapisane zmiany działu; wpisany klucz też się liczy, bo po przejściu dalej znika z pola.
    private bool HasInstallationChanges => IsInstallationFrame && (passwordPolicyScreen?.IsDirty == true || serverCertificate?.IsDirty == true || exchangeRateAdministration?.IsDirty == true
        || installationSettings?.IsDirty == true || companyOperationsScreen?.IsDirty == true || Secrets?.IsTyped() == true);

    public Task OpenInstallationSection(string key)
    {
        if (!CanOpenGusSettings) return Task.CompletedTask;
        var item = InstallationSections.Of(key);
        var isConnection = !item.OpensScreen && ScreenOf(key) == ActiveScreen.InstallationSettings;
        if (key == InstallationSection && !item.OpensScreen && (!isConnection || installationSettings?.IsLoaded == true)) return Task.CompletedTask;
        if (HasInstallationChanges)
        {
            RequestDiscard(() => { DiscardInstallationChanges(); _ = OpenInstallationSection(key); });
            return Task.CompletedTask;
        }
        message = ""; Secrets?.Clear();
        var settings = installationSettings ??= NewInstallationSettings();
        if (ScreenOf(key) == ActiveScreen.CompanyOperations && companyOperationsScreen is { } companies)
        {
            companies.Part = key; ChangedAll();
            return Task.CompletedTask;
        }
        LeaveInstallationSection();
        if (item.OpensScreen || isConnection) settings.Section = key;
        switch (key)
        {
            case InstallationSections.Users: return OpenUsersSettings();
            case InstallationSections.PasswordPolicy: return OpenPasswordPolicy();
            case InstallationSections.ServerCertificate: return OpenServerCertificate();
            case InstallationSections.ExchangeRates: return OpenExchangeRateAdministration();
            case InstallationSections.TaxRules: return OpenTaxRules();
            case InstallationSections.JpkDefinitions: return OpenJpkDefinitions();
            case InstallationSections.PrintTemplates: return OpenPrintTemplates();
            case InstallationSections.OwnFields: return OpenOwnFields();
            case InstallationSections.NewCompany or InstallationSections.Restore or InstallationSections.DeleteCompany: return OpenCompanyOperations(key);
        }
        Show(ActiveScreen.InstallationSettings); ChangedAll();
        return settings.IsLoaded ? Task.CompletedTask : Run(settings.Load);
    }

    private static ActiveScreen ScreenOf(string key) => key switch
    {
        InstallationSections.PasswordPolicy => ActiveScreen.PasswordPolicy,
        InstallationSections.ServerCertificate => ActiveScreen.ServerCertificate,
        InstallationSections.ExchangeRates => ActiveScreen.ExchangeRates,
        InstallationSections.NewCompany or InstallationSections.Restore or InstallationSections.DeleteCompany => ActiveScreen.CompanyOperations,
        _ => ActiveScreen.InstallationSettings
    };

    private void LeaveInstallationSection() { passwordPolicyScreen = null; serverCertificate = null; exchangeRateAdministration = null; companyOperationsScreen = null; }

    private void DiscardInstallationChanges()
    {
        Secrets?.Clear(); passwordPolicyScreen = null; serverCertificate = null; exchangeRateAdministration = null;
        installationSettings?.Discard(); companyOperationsScreen?.Discard();
    }

    // Zmiana w formularzu działu: dostępność zapisu i pytanie o porzucenie.
    private void InstallationChanged() { Changed(nameof(HasUnsavedChanges)); Changed(nameof(InstallationOperations)); }

    // Wpisany klucz odblokowuje swój przycisk zapisu.
    public void SecretChanged() { if (IsInstallationFrame) InstallationChanged(); else CompanySettingsChanged(); }

    // Ctrl+S: pierwszy dostępny zapis działu.
    public void SaveInstallationSection() => SaveFirst(InstallationOperations);
    private static void SaveFirst(WorkspaceOperation[] operations) =>
        operations.FirstOrDefault(x => x.AutomationId.StartsWith("Save", StringComparison.Ordinal) && x.AutomationId != "SaveConnectionFile" && x.Command.CanExecute(null))?.Command.Execute(null);

    public WorkspaceOperation[] InstallationOperations => !IsInstallationFrame ? [] : [.. SectionOperations(), CloseOperation("CloseGusSettings", CloseGusSettings, "Zamknij (Esc)")];

    private IEnumerable<WorkspaceOperation> SectionOperations() => InstallationSection switch
    {
        _ when IsScreenSection => [DocumentOperation("Otwórz", "OpenInstallationScreen", () => Fire(() => OpenInstallationSection(InstallationSection)), () => true)],
        InstallationSections.PasswordPolicy when passwordPolicyScreen is { } p => [
            DocumentOperation("Zapisz politykę haseł", "SavePasswordPolicy", () => Fire(SavePasswordPolicy), () => p.CanSavePasswordPolicy),
            DocumentOperation("Odśwież", "RefreshPasswordPolicy", () => Fire(p.RefreshPasswordPolicy), () => true, gap: true)],
        InstallationSections.ServerCertificate when serverCertificate is { } c => [
            DocumentOperation("Zapisz ustawienia", "SaveServerCertificate", () => Fire(SaveServerCertificate), () => c.IsDirty),
            DocumentOperation("Zapisz plik połączenia…", "SaveConnectionFile", () => Fire(SaveConnectionFile), () => c.HasConnectionCode && ConnectionFileSaver != null, gap: true, hint: "Plik do sparowania stacji z serwerem."),
            DocumentOperation("Wymień CA instalacji…", "ReplaceInstallationCa", () => Fire(ReplaceInstallationCa), () => c.CanRequestCaReplacement && AdministrationPrompts != null,
                hint: "Przy podejrzeniu wycieku klucza albo przed końcem ważności CA. Każda stacja potrzebuje potem nowego kodu."),
            DocumentOperation("Odśwież", "RefreshServerCertificate", () => Fire(RefreshServerCertificate), () => true, gap: true)],
        InstallationSections.ExchangeRates when exchangeRateAdministration is { } r => [
            DocumentOperation("Zapisz datę początkową", "SaveExchangeRateHistoryStart", () => Fire(SaveExchangeRateHistoryStart), () => r.IsDirty),
            DocumentOperation("Pobierz teraz", "RunExchangeRates", () => Fire(RequestExchangeRateRun), () => r.IsLoaded),
            .. r.HasConflicts ? new[] {
                DocumentOperation("Zachowaj zapisany kurs", "KeepExchangeRate", () => Fire(() => ResolveExchangeRateConflict(false)), () => r.CanResolve, gap: true, hint: "Rozstrzyga wybraną różnicę po zaznaczeniu potwierdzenia."),
                DocumentOperation("Przyjmij dane NBP", "AcceptExchangeRate", () => Fire(() => ResolveExchangeRateConflict(true)), () => r.CanResolve, hint: "Rozstrzyga wybraną różnicę po zaznaczeniu potwierdzenia.") } : [],
            DocumentOperation("Odśwież", "RefreshExchangeRates", () => Fire(RefreshExchangeRateAdministration), () => true, gap: true)],
        InstallationSections.NewCompany or InstallationSections.Restore or InstallationSections.DeleteCompany when companyOperationsScreen is { } o => CompanyOperationsOf(o),
        InstallationSections.Sms when installationSettings?.Sms is { } sms => [
            DocumentOperation("Zapisz", "SaveSms", () => { var key = TakeSecret("SmsKey"); Fire(() => sms.Save(key)); }, () => sms.CanManage && (sms.IsDirty || Secrets?.IsTyped("SmsKey") == true)),
            DocumentOperation("Sprawdź połączenie", "CheckSms", () => Fire(sms.Check), () => sms.CanCheck, hint: "Czyta saldo i nazwy nadawcy. Nie wysyła SMS-a."),
            DocumentOperation("Usuń klucz…", "DeleteSmsKey", () => { Secrets?.Clear(); sms.RequestDelete(); }, () => sms.CanDelete, gap: true),
            DocumentOperation("Odśwież", "RefreshSms", () => Fire(RefreshInstallationSettings), () => true, gap: true)],
        _ when IsConnectionSection && installationSettings is { } s => [
            DocumentOperation("Zapisz ustawienia usługi", "SaveRegistrySettings", () => Fire(s.SaveRegistryConfiguration), () => s.CanSaveRegistryConfiguration && s.RegistrySettingsEditor?.IsDirty == true,
                hint: "Zapis nie odpytuje usługi. Zmiana obowiązuje od następnego zapytania."),
            .. s.IsGusSection ? new[] {
                DocumentOperation("Zapisz klucz", "SaveGusKey", () => { var key = TakeSecret("GusKey"); Fire(() => s.SaveGusKey(key)); }, () => s.CanManageGus && Secrets?.IsTyped("GusKey") == true, hint: "Zastępuje zapisany klucz produkcyjny."),
                DocumentOperation("Zapisz próg nazwy", "SaveGusNameMatch", () => Fire(s.SaveGusNameMatch), () => s.CanManageGus && s.IsNameMatchDirty),
                DocumentOperation("Usuń klucz…", "DeleteGusKey", () => { Secrets?.Clear(); s.RequestGusDelete(); }, () => s.CanDeleteGusKey, gap: true) } : [],
            DocumentOperation("Odśwież", "RefreshRegistrySettings", () => Fire(RefreshInstallationSettings), () => true, gap: true)],
        _ => []
    };

    private WorkspaceOperation[] CompanyOperationsOf(CompanyOperationsViewModel o) => [
        .. CompanyPartOperations(o),
        DocumentOperation("Odśwież zlecenia", "RefreshCompanyOperations", () => Fire(() => o.RefreshCompanyOperations()), () => true, gap: true),
        DocumentOperation("Ponów zlecenie", "RetryCompanyOperation", () => Fire(o.RetryCompanyOperation), () => o.CanRetryCompanyOperation, hint: o.RetryHint),
        .. o.IsDeletePart ? new[] { DocumentOperation("Anuluj usuwanie", "CancelCompanyOperation", () => Fire(o.CancelCompanyOperation), () => o.CanCancelCompanyOperation, hint: "Zaznacz zlecenie usunięcia na liście.") } : []
    ];

    private WorkspaceOperation[] CompanyPartOperations(CompanyOperationsViewModel o) => o.Part switch
    {
        InstallationSections.Restore => [
            DocumentOperation("Odtwórz…", "RequestRestore", o.RequestRestore, () => o.CanRequestRestore, hint: "Najpierw wybierz kopię na liście."),
            .. o.IsLocal ? new[] { DocumentOperation("Otwórz folder na przeniesione kopie", "OpenImportFolder", o.OpenImportFolder, () => true) } : [],
            DocumentOperation("Odśwież listę kopii", "RefreshRestoreSources", () => Fire(o.RefreshRestoreSources), () => true),
            DocumentOperation("Zapisz ustawienia kopii", "SaveBackupPolicy", () => Fire(o.SaveBackupPolicy), () => o.CanSaveBackupPolicy, gap: true)],
        InstallationSections.DeleteCompany => [DocumentOperation("Usuń firmę…", "RequestCompanyDelete", o.RequestCompanyDelete, () => o.CanRequestCompanyDelete, hint: "Najpierw wybierz firmę. Program jeszcze zapyta o potwierdzenie.")],
        _ => [DocumentOperation("Utwórz firmę", "ProvisionCompany", () => Fire(o.ProvisionCompany), () => o.CanProvisionCompany)]
    };

    public Task RefreshInstallationSettings()
    {
        if (installationSettings is not { } settings || busy) return Task.CompletedTask;
        if (HasInstallationChanges) { RequestDiscard(() => { DiscardInstallationChanges(); _ = Run(settings.Load); }); return Task.CompletedTask; }
        return Run(settings.Load);
    }

    // ADR-034: wyłączenie wymagań wymaga osobnego potwierdzenia.
    public async Task SavePasswordPolicy()
    {
        if (passwordPolicyScreen is not { PasswordPolicyEditor: { } editor } policy) return;
        if (editor.IsEnabled || AdministrationPrompts is { } prompts && await prompts.Confirm(
            "Wyłączyć wymagania złożoności haseł w całej instalacji? Nie będzie ograniczeń długości ani klas znaków. Historia i ważność hasła pozostają niezależne."))
            await policy.SavePasswordPolicy(!editor.IsEnabled);
    }
}
