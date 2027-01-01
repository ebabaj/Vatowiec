using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Stabilizacja 3 (§4.2): jeden stan aktywnego ekranu zamiast osobnej flagi każdego ekranu.
// Naraz widać jeden ekran; nakładkami poza tym stanem są karta kontrahenta (editor) i wymuszona zmiana hasła.
public enum ActiveScreen
{
    Dashboard,
    Contractors,
    CompanySettings,
    CompanyBackups,
    Currencies,
    // Cały obszar DOKUMENTY; który ekran obszaru jest otwarty, mówi jego model widoku (documents, ksef…).
    DocumentArea,
    InstallationSettings,
    Users,
    PasswordPolicy,
    CompanyOperations,
    ServerCertificate,
    ExchangeRates,
    PrintTemplates,
    TaxRules,
    JpkDefinitions,
    OwnFields,
    OwnPassword,
}

public sealed partial class MainViewModel
{
    private ActiveScreen screen;

    // Ekrany „Ustawień instalacji” — dostępne także bez otwartej firmy.
    private bool IsInstallationArea => screen is ActiveScreen.InstallationSettings or ActiveScreen.Users or ActiveScreen.PasswordPolicy
        or ActiveScreen.CompanyOperations or ActiveScreen.ServerCertificate or ActiveScreen.ExchangeRates or ActiveScreen.PrintTemplates or ActiveScreen.TaxRules or ActiveScreen.JpkDefinitions or ActiveScreen.OwnFields;

    private void Show(ActiveScreen value)
    {
        var changed = screen != value;
        screen = value;
        if (changed) ForgetRecord(); // ID na pasku stanu dotyczy tabeli ekranu, który był otwarty
    }

    // Zamknięcie ekranu wraca na pulpit tylko wtedy, gdy to on jest aktywny — inny otwarty ekran zostaje.
    private void Leave(ActiveScreen value)
    {
        if (screen != value) return;
        screen = ActiveScreen.Dashboard;
        ForgetRecord();
    }

    // ADR-079 (polecenie właściciela 2026-12-12): „Zamknij” wraca tam, skąd użytkownik przyszedł (np. dokumenty otwarte
    // z pulpitu wracają na pulpit, a nie do kontrahentów). Każde przejście na inny ekran zapamiętuje, jak otworzyć
    // poprzedni; zamknięcie otwiera ostatni zapamiętany (bez zapamiętywania samego powrotu). Bez historii — pulpit.
    private readonly List<(string Key, Func<Task> Open)> returns = [];
    private bool returnSuppressed;
    public int ReturnDepth => returns.Count;
    // Klucz ekranu, do którego wróciłoby „Zamknij” (do testów i opisu operacji).
    public string? ReturnTarget => returns.Count > 0 ? returns[^1].Key : null;

    private void RememberReturn()
    {
        if (returnSuppressed) { returnSuppressed = false; return; }
        if (Current() is not { } back) return;
        // Pulpit jest korzeniem: przejście z pulpitu zaczyna historię od nowa (ekran otwarty z pulpitu wraca na pulpit,
        // także gdy wcześniej ekrany zamknięto wprost na pulpit, bez historii).
        if (screen == ActiveScreen.Dashboard) returns.Clear();
        if (returns.Count > 0 && returns[^1].Key == back.Key)
        {
            if (keptDocuments == null && contractorReturn == null && keptDictionaries == null) return;
            returns.RemoveAt(returns.Count - 1); // wraca ta sama lista dokumentów, ten sam kontrahent albo towar, nie nowy ekran
        }
        returns.Add(back);
        if (returns.Count > 20) returns.RemoveAt(0);
    }

    private (string Key, Func<Task> Open)? Current() => screen switch
    {
        ActiveScreen.Dashboard => ("Dashboard", ShowDashboard),
        ActiveScreen.Contractors => ("Contractors", contractorReturn ?? NavigateContractors),
        ActiveScreen.Currencies when currenciesInSettings => ("CompanySettings", () => OpenCompanySettings(CompanySections.Currencies)),
        ActiveScreen.Currencies when currencies is { } c => (c.IsCurrencySettings ? "CurrencySettings" : "CurrencyRates", () => OpenCurrencies(c.IsCurrencySettings)),
        ActiveScreen.CompanySettings => ("CompanySettings", () => OpenCompanySettings(companySection)),
        ActiveScreen.CompanyBackups => ("CompanyBackups", OpenCompanyBackups),
        ActiveScreen.DocumentArea when parkedVatRegisters != null => ("VatRegisters", OpenVatRegisters),
        ActiveScreen.DocumentArea when parkedKsef != null => ("Ksef", OpenKsef),
        ActiveScreen.DocumentArea when parkedKpir != null => ("Kpir", OpenKpir),
        ActiveScreen.DocumentArea when parkedLegacyImport != null => (LegacyImportScreenKey, ReopenLegacyImport),
        ActiveScreen.DocumentArea when parkedRevenue != null => ("Revenue", OpenRevenue),
        ActiveScreen.DocumentArea when parkedAssets != null => ("Assets", OpenAssets),
        ActiveScreen.DocumentArea when parkedEuSummary != null => ("EuSummary", OpenEuSummary),
        ActiveScreen.DocumentArea when parkedLedgerVat != null => ("LedgerVat", OpenLedgerVat),
        ActiveScreen.DocumentArea when documents != null => ("Documents", keptDocuments is { } list ? ReturnToDocuments(list) : documents.Contractor is { Id: { } id, Label: var name } ? () => OpenDocumentsOf(id, name)
            : documents.Product is { Id: { } productId, Label: var productName } ? () => OpenDocumentsOfProduct(productId, productName) : OpenDocuments),
        ActiveScreen.DocumentArea when assets != null => ("Assets", OpenAssets),
        ActiveScreen.DocumentArea when ksef != null => ("Ksef", OpenKsef),
        ActiveScreen.DocumentArea when vatRegisters != null => ("VatRegisters", OpenVatRegisters),
        ActiveScreen.DocumentArea when declarations != null => ("Declarations", OpenDeclarations),
        ActiveScreen.DocumentArea when socialContributions != null => ("SocialContributions", OpenSocialContributions),
        ActiveScreen.DocumentArea when incomeTax != null => ("IncomeTax", OpenIncomeTax),
        ActiveScreen.DocumentArea when kpir != null => ("Kpir", OpenKpir),
        ActiveScreen.DocumentArea when lumpSum != null => ("LumpSum", OpenLumpSum),
        ActiveScreen.DocumentArea when revenue != null => ("Revenue", OpenRevenue),
        ActiveScreen.DocumentArea when jpkVat != null => ("JpkVat", OpenJpkVat),
        ActiveScreen.DocumentArea when jpkLedger != null => ("JpkLedger", ReopenJpkLedger),
        ActiveScreen.DocumentArea when taxReturn != null => ("TaxReturn", OpenTaxReturns),
        ActiveScreen.DocumentArea when euSummary != null => ("EuSummary", OpenEuSummary),
        ActiveScreen.DocumentArea when ledgerVat != null => ("LedgerVat", OpenLedgerVat),
        ActiveScreen.DocumentArea when vatYear != null => ("VatYear", OpenVatYear),
        ActiveScreen.DocumentArea when taxCalendar != null => ("TaxCalendar", OpenTaxCalendar),
        ActiveScreen.DocumentArea when legacyImport != null => (LegacyImportScreenKey, ReopenLegacyImport),
        ActiveScreen.DocumentArea when vatImport != null => ("VatImport", OpenVatImport),
        ActiveScreen.DocumentArea when fakturaXl != null => ("FakturaXl", OpenFakturaXl),
        ActiveScreen.DocumentArea when documentDictionaries is { } dictionaries && dictionaries.TableId?[TableCatalog.DictionaryPrefix.Length..] is var name =>
            (dictionaries.IsCatalogue ? "Products" : "Dictionaries", keptDictionaries is { } catalogue ? () => ReturnToDictionaries(catalogue) : () => OpenDocumentDictionaries(name)),
        _ => null
    };

    private Task ShowDashboard()
    {
        ClearNavigationDrafts();
        Show(ActiveScreen.Dashboard);
        ChangedAll();
        return Task.CompletedTask;
    }

    // Klucz zamykanego ekranu — liczony przed zamknięciem (potem jego model już nie istnieje).
    private string? ClosingKey() => Current()?.Key;

    // Powrót do poprzedniego ekranu (bieżący ekran jest już zamknięty przez wywołującego). Wpisy zamykanego ekranu
    // (np. ten sam ekran otwarty ponownie z menu) są pomijane — „Zamknij” nie otwiera ponownie tego samego ekranu.
    private Task GoBack(string? closing)
    {
        while (returns.Count > 0 && returns[^1].Key == closing) returns.RemoveAt(returns.Count - 1);
        if (returns.Count == 0) { Show(ActiveScreen.Dashboard); ChangedAll(); return Task.CompletedTask; }
        var back = returns[^1].Open;
        returns.RemoveAt(returns.Count - 1);
        returnSuppressed = true;
        var task = back();
        returnSuppressed = false; // przejście już się odbyło (albo zostało odmówione) — flaga nie czeka na kolejne
        return task;
    }

    private void ClearReturns() { returns.Clear(); returnSuppressed = false; }
}

public sealed partial class MainViewModel
{
    // ADR-079: ekrany na wspólnym szablonie mają własną kolumnę operacji; kolumna okna służy pozostałym (karta kontrahenta)
    // i tylko wtedy, gdy ma przyciski — ekran bez operacji nie traci szerokości na pustą kolumnę.
    public bool UsesWindowOperations => IsWorkspace && !IsBrowsingWorkspace && !IsCurrencyScreen && !IsDocumentsScreen && WorkspaceOperations.Length > 0;
    // Operacje kolumny okna tylko wtedy, gdy ekran nie ma własnej (te same przyciski nie mogą istnieć dwa razy).
    public WorkspaceOperation[] WindowOperations => UsesWindowOperations ? WorkspaceOperations : [];

    // ADR-079 §9–§10: liczba wierszy tabeli aktywnego ekranu — na pasku stanu okna (jedno miejsce dla wszystkich ekranów).
    private ICountedTable? CountedScreen => screen switch
    {
        ActiveScreen.DocumentArea => new object?[] { documents, ksef, vatRegisters, declarations, socialContributions, incomeTax, kpir, lumpSum, revenue, assets, jpkLedger, euSummary, ledgerVat, vatYear, taxCalendar, legacyImport, vatImport, documentDictionaries }.OfType<ICountedTable>().FirstOrDefault(),
        ActiveScreen.Contractors when IsBrowsingWorkspace => ContractorCount,
        ActiveScreen.Currencies => (object?)currencies as ICountedTable,
        ActiveScreen.Users => (object?)users as ICountedTable,
        ActiveScreen.TaxRules => taxRules,
        ActiveScreen.JpkDefinitions => jpkDefinitions,
        ActiveScreen.OwnFields => ownFields,
        _ => null
    };
    public string StatusCountText => CountedScreen?.CountText ?? "";
    public string StatusCountHint => CountedScreen?.CountHint ?? "";

    // Zmiany stanu ekranu (zaznaczenie, wczytanie, liczba wierszy) odświeżają jego kolumnę operacji i pasek stanu.
    // current — czy to nadal otwarty ekran (zamknięty model może jeszcze kończyć zadanie w tle).
    private void WatchScreen(System.ComponentModel.INotifyPropertyChanged screen, Func<bool> current, string operations) =>
        screen.PropertyChanged += (_, _) =>
        {
            if (!current()) return;
            Changed(operations); Changed(nameof(StatusCountText)); Changed(nameof(StatusCountHint)); Changed(nameof(StatusRecordText));
        };
}

// Uwaga właściciela 2026-12-13 („byłem w styczniu, a wracam do grudnia”): okres wybrany na jednym ekranie z miesiącami
// (Dokumenty, Rejestry VAT, Faktury z KSeF) jest okresem pracy — kolejny taki ekran otwiera się w tym samym okresie.
// Tylko do końca pracy z firmą (bez zapisu, jak filtry — ADR-079); nowa firma zaczyna od domyślnych miesięcy ekranów.
public sealed partial class MainViewModel
{
    private (int From, int To)? workingPeriod;
    public (int From, int To)? WorkingPeriod => workingPeriod;

    private void SharePeriod(TablePeriodState period)
    {
        if (workingPeriod is { } p) period.Preset(p.From, p.To);
        period.Moved += (from, to) => workingPeriod = (from, to);
    }
}
