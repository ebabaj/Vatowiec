using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Ekran „Słowniki → Kursy walut NBP” i „Ustawienia firmy → Waluty” (ADR-023/024/048) jednej otwartej firmy.
// Stabilizacja 3 (§12 krok 2): wydzielony z MainViewModel; nawigacja (otwarcie, zamknięcie) zostaje w MainViewModel.
public sealed class CurrenciesViewModel(
    IVatowiecApiClient api, Guid companyId, bool settings, ScreenHost host,
    Func<bool> isOpen, Func<bool> canManage, TableAccess currencyTable, TableAccess rateTable) : INotifyPropertyChanged, ICountedTable
{
    private bool currencySettings = settings;
    private CurrencyResponse? selectedCurrency;
    private int currencyHistoryOffset;
    private string? loadedRateFilter;
    private CurrencyHistoryResponse? selectedCurrencyHistory;
    private TableCountResponse? rateCount;

    public event PropertyChangedEventHandler? PropertyChanged;

    public bool IsCurrencySettings => isOpen() && currencySettings;
    public bool IsRateList => isOpen() && !currencySettings;
    public bool CanConfigureCurrencies => IsCurrencySettings && canManage();
    public bool CanEditCurrencySettings => CanConfigureCurrencies && !CurrencyActivityPrompt;
    public string CurrencyScreenTitle => currencySettings ? "Waluty firmy" : "Kursy walut NBP";
    public bool IsDirty => CurrencyEditor?.IsDirty == true;
    public CurrencyResponse[] CurrencyRows { get; private set; } = [];
    private CurrencyResponse[]? selectionSource;
    private CurrencySelection[] currencySelections = [];
    private CurrencySelection[]? visibleSelectionRows;
    private CurrencyResponse[]? visibleSelectionSource;
    private CurrencySelection[] CurrencySelections
    {
        get
        {
            if (!ReferenceEquals(selectionSource, CurrencyRows))
            {
                var selected = currencySelections.Where(x => x.IsChecked).Select(x => x.Code).ToHashSet();
                selectionSource = CurrencyRows;
                currencySelections = CurrencyRows.Select(x => new CurrencySelection(x, selected.Contains(x.Code), host.ChangedAll)).ToArray();
                visibleSelectionSource = null;
            }
            return currencySelections;
        }
    }
    public CurrencySelection[] VisibleCurrencySelections
    {
        get
        {
            var all = CurrencySelections;
            if (!ReferenceEquals(visibleSelectionSource, VisibleCurrencyRows))
            {
                visibleSelectionSource = VisibleCurrencyRows;
                // Kolejność widocznych wierszy (także po sortowaniu) wyznacza VisibleCurrencyRows.
                var byCode = all.ToDictionary(x => x.Code, StringComparer.Ordinal);
                visibleSelectionRows = VisibleCurrencyRows.Where(x => byCode.ContainsKey(x.Code)).Select(x => byCode[x.Code]).ToArray();
            }
            return visibleSelectionRows!;
        }
    }
    public CurrencySelection? SelectedCurrencySelection
    {
        get => CurrencySelections.FirstOrDefault(x => x.Code == selectedCurrency?.Code);
        set => SelectedCurrency = value?.Currency;
    }
    public string CurrencySelectionCount => $"Zaznaczono: {CurrencySelections.Count(x => x.IsChecked)} z {CurrencyRows.Length}";
    public bool CanStartCurrencyActivity => CanConfigureCurrencies && !host.IsBusy() && !CurrencyActivityPrompt;
    public bool CurrencyActivityPrompt { get; private set; }
    public string CurrencyActivityConfirmation { get; private set; } = "";
    private CurrencyActivityRequest? pendingActivity;
    private string? pendingActivityPayload;
    public void SelectCurrencies(bool all)
    {
        if (!CanStartCurrencyActivity) return;
        foreach (var row in all ? CurrencySelections : VisibleCurrencySelections) row.IsChecked = true;
        host.ChangedAll();
    }
    public void ClearCurrencySelection()
    {
        if (!CanStartCurrencyActivity) return;
        foreach (var row in CurrencySelections) row.IsChecked = false;
        host.ChangedAll();
    }
    public void BeginCurrencyActivity(bool active, bool all = false)
    {
        if (!CanStartCurrencyActivity) return;
        if (CurrencyEditor?.IsDirty == true)
        { host.Report("Najpierw zapisz lub porzuć zmiany edytowanej waluty."); host.ChangedAll(); return; }
        var rows = all ? CurrencyRows : CurrencySelections.Where(x => x.IsChecked).Select(x => x.Currency).ToArray();
        if (rows.Length == 0) { host.Report("Zaznacz waluty do operacji."); host.ChangedAll(); return; }
        var versions = rows.Select(x => new CurrencyVersion(x.Code, x.RowVersion)).ToArray();
        var payload = JsonSerializer.Serialize(new { active, all, versions });
        if (pendingActivityPayload != payload)
        {
            pendingActivityPayload = payload;
            pendingActivity = new(Guid.NewGuid(), active, all, versions, true);
        }
        var changes = rows.Count(x => x.IsActive != active && (active || x.Code != "PLN"));
        CurrencyActivityConfirmation = $"{(active ? "Aktywować" : "Dezaktywować")} {(all ? "wszystkie waluty" : "zaznaczone waluty")}? Zakres: {rows.Length}. Do zmiany: {changes}; pominięte: {rows.Length - changes}.\n" +
            (!active ? "PLN zostanie pominięty i pozostanie aktywny. " : "") +
            "Aktywność decyduje tylko o widoczności waluty w tej firmie; kursy NBP są wspólne dla instalacji i pozostają bez zmian.";
        CurrencyActivityPrompt = true; host.ChangedAll();
    }
    public void CancelCurrencyActivity() { if (!host.IsBusy()) { CurrencyActivityPrompt = false; host.ChangedAll(); } }
    public Task ConfirmCurrencyActivity()
    {
        if (!CurrencyActivityPrompt || pendingActivity == null || !CanConfigureCurrencies) return Task.CompletedTask;
        return host.Run(async () =>
        {
            var result = await api.ChangeCurrencyActivity(companyId, pendingActivity);
            if (result.CompanyId != companyId || result.Changed.Any(x => x.CompanyId != companyId))
                throw new ApiException(502, "Wynik operacji dotyczy innej firmy.");
            CurrencyActivityPrompt = false; pendingActivity = null; pendingActivityPayload = null;
            await Reload();
            host.Report($"Zmieniono waluty: {result.Changed.Length}; pominięto: {result.Skipped.Length}.");
        });
    }
    private CurrencyResponse[]? filteredCurrencySource;
    private string? filteredCurrencySearch;
    private bool filteredShowInactive;
    private CurrencyResponse[] visibleCurrencyRows = [];
    private TableSort[]? filteredCurrencySort;
    private string? filteredCurrencyFilters;
    // Keep the collection stable during editor notifications. Replacing ItemsSource
    // would reset selection and re-enter the unsaved-changes prompt through binding.
    public CurrencyResponse[] VisibleCurrencyRows
    {
        get
        {
            var sort = currencyTable.Sort();
            var filterKey = currencyTable.FilterKey;
            if (!ReferenceEquals(filteredCurrencySource, CurrencyRows) || filteredCurrencySearch != CurrencySearch || filteredShowInactive != showInactive || !ReferenceEquals(filteredCurrencySort, sort) ||
                filteredCurrencyFilters != filterKey)
            {
                filteredCurrencySource = CurrencyRows;
                filteredCurrencySearch = CurrencySearch; filteredShowInactive = showInactive;
                filteredCurrencySort = sort; filteredCurrencyFilters = filterKey;
                visibleCurrencyRows = MainViewModel.SortLocally(
                    LocalTable.Matching(ShownCurrencies(currencyTable.Filters()), TableCatalog.Currencies, currencyTable.Filters(), CurrencyValue).Where(x => string.IsNullOrWhiteSpace(CurrencySearch) ||
                    (x.Code + " " + x.Name).Contains(CurrencySearch.Trim(), StringComparison.CurrentCultureIgnoreCase)), sort, CurrencyValue);
            }
            return visibleCurrencyRows;
        }
    }
    private static object? CurrencyValue(CurrencyResponse row, string column) => column switch
    {
        "Code" => row.Code,
        "Name" => row.Name,
        "IsActive" => row.IsActive,
        _ => null
    };
    // Lista wartości autofiltru słownika walut — w pamięci, jak lista wierszy.
    public TableColumnValuesResponse ColumnValues(string columnId, string? search, TableFilter[] others) =>
        LocalTable.Values(ShownCurrencies(others, columnId), TableCatalog.Currencies, columnId, others, search, CurrencyValue);
    // Po zmianie sortowania lub autofiltru słownika — lista liczy się na nowo przy odczycie.
    public Task Arrange()
    {
        Changed(nameof(VisibleCurrencyRows)); Changed(nameof(VisibleCurrencySelections));
        return Task.CompletedTask;
    }
    // ADR-092 §11.25: na liście waluty aktywne; walutę do włączenia pokaże ptaszek „Pokaż nieaktywne”.
    private bool showInactive;
    public bool ShowInactive
    {
        get => showInactive;
        set
        {
            if (showInactive == value) return;
            showInactive = value;
            // Zaznaczenie do zmiany zbiorczej nie może zostać na walutach, których nie widać.
            if (!value) foreach (var row in CurrencySelections.Where(x => x.IsChecked && !x.Currency.IsActive)) row.IsChecked = false;
            host.ChangedAll();
        }
    }
    // Szukana waluta jest w słowniku, tylko firma jej nie używa.
    public string HiddenCurrencyNotice => ActiveRows.Hides(showInactive, currencyTable.Filters()) && !string.IsNullOrWhiteSpace(CurrencySearch) && VisibleCurrencyRows.Length == 0 &&
        CurrencyRows.Any(x => !x.IsActive && (x.Code + " " + x.Name).Contains(CurrencySearch.Trim(), StringComparison.CurrentCultureIgnoreCase))
        ? "Pasująca waluta jest nieaktywna — zaznacz „Pokaż nieaktywne”, żeby ją włączyć." : "";
    private IEnumerable<CurrencyResponse> ShownCurrencies(TableFilter[] filters, string? valuesOf = null) =>
        ActiveRows.Hides(showInactive, filters, valuesOf) ? CurrencyRows.Where(x => x.IsActive) : CurrencyRows;
    private string currencySearch = "";
    public string CurrencySearch { get => currencySearch; set { currencySearch = value; Changed(nameof(VisibleCurrencyRows)); Changed(nameof(VisibleCurrencySelections)); Changed(nameof(HiddenCurrencyNotice)); } }
    public CurrencyResponse? SelectedCurrency
    {
        get => selectedCurrency;
        set
        {
            if (host.IsBusy() || host.IsDiscardPrompt() || CurrencyActivityPrompt || value == selectedCurrency) return;
            // ItemsSource replacement after a save briefly deselects the old
            // object. Preserve the clean editor if that currency is still listed.
            if (value == null && CurrencyEditor?.IsDirty == false &&
                VisibleCurrencyRows.Any(x => x.Code == selectedCurrency?.Code)) return;
            void Select() { selectedCurrency = value; SetCurrencyEditor(value); host.ChangedAll(); }
            if (CurrencyEditor?.IsDirty == true) host.RequestDiscard(Select); else Select();
        }
    }
    public CurrencySettingsEditor? CurrencyEditor { get; private set; }
    private void SetCurrencyEditor(CurrencyResponse? value)
    {
        CurrencyEditor = value == null ? null : new(value);
        if (CurrencyEditor != null) CurrencyEditor.PropertyChanged += (_, _) => host.ChangedAll();
    }
    private CurrencyResponse? rateCurrencyFilter;
    private bool publishingRateChoices;
    private HashSet<string> currenciesWithRates = [];
    public bool ShowInactiveRateCurrencies { get; private set; }
    public FinanceCurrency[] RateCurrencyChoices { get; private set; } = [];
    public CurrencyResponse? RateCurrencyFilter
    {
        get => rateCurrencyFilter;
        set
        {
            if (host.IsBusy() || publishingRateChoices) return;
            rateCurrencyFilter = value; Changed(nameof(SelectedRateCurrency));
        }
    }
    public FinanceCurrency? SelectedRateCurrency
    {
        get => RateCurrencyChoices.FirstOrDefault(x => x.Code == (rateCurrencyFilter?.Code ?? ""));
        set
        {
            if (host.IsBusy() || publishingRateChoices || value == null) return;
            var row = CurrencyRows.FirstOrDefault(x => x.Code == value.Code);
            if (value.Code.Length > 0 && (row == null || row.Code == "PLN" ||
                !row.IsActive && !(ShowInactiveRateCurrencies && currenciesWithRates.Contains(row.Code)) && row.Code != rateCurrencyFilter?.Code)) return;
            if (rateCurrencyFilter?.Code == row?.Code) return;
            rateCurrencyFilter = row; PublishRateChoices();
        }
    }
    private void PublishRateChoices()
    {
        publishingRateChoices = true;
        try
        {
            // Keep the explicitly chosen code even when its activity changes.
            // ItemsSource replacement must not write a transient null back to the filter.
            rateCurrencyFilter = CurrencyRows.FirstOrDefault(x => x.Code == rateCurrencyFilter?.Code) ?? rateCurrencyFilter;
            RateCurrencyChoices = [new("", "Wszystkie kursy z bieżącego zakresu", true), .. CurrencyRows
                .Where(x => x.Code != "PLN" && (x.IsActive || ShowInactiveRateCurrencies && currenciesWithRates.Contains(x.Code) || x.Code == rateCurrencyFilter?.Code))
                .Select(x => new FinanceCurrency(x.Code, x.Name, x.IsActive))];
            Changed(nameof(RateCurrencyChoices)); Changed(nameof(SelectedRateCurrency));
        }
        finally { publishingRateChoices = false; }
    }
    private async Task ReadCurrenciesWithRates()
    {
        var rows = await api.CurrenciesWithRates(companyId);
        if (rows.Any(x => x.CompanyId != companyId)) throw new ApiException(502, "Archiwum walut dotyczy innej firmy.");
        currenciesWithRates = rows.Select(x => x.Code).ToHashSet(StringComparer.Ordinal);
    }
    public Task ShowInactiveCurrencies(bool show) => host.Run(async () =>
    {
        if (!isOpen()) return;
        if (show) await ReadCurrenciesWithRates();
        ShowInactiveRateCurrencies = show; PublishRateChoices();
    });
    public int RateTableFilter { get; set; }
    public DateTimeOffset? RateFromFilter { get; set; }
    public DateTimeOffset? RateToFilter { get; set; }
    public bool RateDescending { get; set; } = true;
    // ADR-057: jedna lista doczytywana przy przewijaniu zamiast stron.
    public ObservableCollection<RateResponse> RateRows { get; } = [];
    public bool HasNextRates { get; private set; }
    // ADR-079 §10: liczba wierszy aktywnego widoku (waluty firmy albo kursy) na pasku stanu okna.
    public string CountText => IsCurrencySettings
        ? TableCounts.Text("Waluty", TableCounts.Local(VisibleCurrencyRows.Length, CurrencyRows.Length), VisibleCurrencyRows.Length, false)
        : TableCounts.Text("Kursy", rateCount, RateRows.Count, HasNextRates);
    public string CountHint => IsCurrencySettings
        ? TableCounts.Hint("Waluty", "w słowniku firmy", "szukanie, autofiltr", TableCounts.Local(VisibleCurrencyRows.Length, CurrencyRows.Length), false)
        : TableCounts.Hint("Kursy", "NBP w bazie instalacji", "waluta, tabela, daty, autofiltr", rateCount, HasNextRates);
    // ADR-048: kursy pobiera codziennie usługa VATowiec Operations; firma widzi stan ostatniego pobrania.
    public string StoredRateDates { get; private set; } = "";
    public CurrencyHistoryResponse[] CurrencyHistoryRows { get; private set; } = [];
    public CurrencyHistoryResponse? SelectedCurrencyHistory
    {
        get => selectedCurrencyHistory;
        set { if (!host.IsBusy()) { selectedCurrencyHistory = value; host.ChangedAll(); } }
    }
    public bool HasPreviousCurrencyHistory => currencyHistoryOffset > 0;
    public bool HasNextCurrencyHistory { get; private set; }

    // Pełne wczytanie ekranu — wywołuje je otwarcie ekranu (MainViewModel) w ramach własnego Run.
    internal async Task Reload()
    {
        CurrencyRows = await api.Currencies(companyId);
        if (CurrencyRows.Any(x => x.CompanyId != companyId)) throw new ApiException(502, "Słownik dotyczy innej firmy.");
        if (ShowInactiveRateCurrencies) await ReadCurrenciesWithRates();
        PublishRateChoices();
        var code = selectedCurrency?.Code;
        selectedCurrency = CurrencyRows.FirstOrDefault(x => x.Code == code) ?? CurrencyRows.FirstOrDefault(x => x.Code == "EUR");
        SetCurrencyEditor(selectedCurrency);
        await ReadRates(0); await ReadCurrencyHistory(0);
    }
    public void ShowCurrencySettings(bool settings)
    {
        if (host.IsBusy() || CurrencyActivityPrompt) return;
        void Select() { currencySettings = settings; SetCurrencyEditor(selectedCurrency); host.ChangedAll(); }
        if (CurrencyEditor?.IsDirty == true) host.RequestDiscard(Select); else Select();
    }
    public void CancelCurrencyChanges() { if (!host.IsBusy() && !CurrencyActivityPrompt) { SetCurrencyEditor(selectedCurrency); host.ChangedAll(); } }
    public Task RefreshCurrencies()
    {
        if (CurrencyActivityPrompt) return Task.CompletedTask;
        if (CurrencyEditor?.IsDirty == true)
        { host.Report("Najpierw zapisz lub porzuć zmiany ustawień przed odświeżeniem słownika."); host.ChangedAll(); return Task.CompletedTask; }
        return host.Run(Reload);
    }
    public Task SaveCurrencySettings()
    {
        if (!CanConfigureCurrencies || CurrencyEditor == null || CurrencyActivityPrompt) return Task.CompletedTask;
        return host.Run(async () =>
        {
            var result = await api.SaveCurrency(companyId, CurrencyEditor.Code, CurrencyEditor.Request());
            if (result.CompanyId != companyId || result.Code != CurrencyEditor.Code) throw new ApiException(502, "Odpowiedź ustawień dotyczy innej firmy lub waluty.");
            CurrencyRows = CurrencyRows.Select(x => x.Code == result.Code ? result : x).ToArray(); selectedCurrency = result; SetCurrencyEditor(result);
            PublishRateChoices();
            await ReadCurrencyHistory(0); host.Report("Zapisano aktywność waluty z audytem.");
        });
    }
    public Task LoadRates() => host.Run(() => ReadRates(0));
    public Task LoadMoreRates() => HasNextRates && !host.IsBusy() ? host.Run(() => ReadRates(RateRows.Count)) : Task.CompletedTask;
    public void ClearRateFilters()
    { if (!host.IsBusy()) { RateCurrencyFilter = null; RateTableFilter = 0; RateFromFilter = RateToFilter = null; PublishRateChoices(); host.ChangedAll(); } }
    private static DateOnly? Date(DateTimeOffset? value) => value == null ? null : DateOnly.FromDateTime(value.Value.Date);
    private string? RateTableCode => RateTableFilter == 0 ? null : new[] { "A", "B", "C" }[RateTableFilter - 1];
    private readonly TableChunks<RateResponse> rateChunks = new(x => x.Id);
    public bool IsRatesShifted => rateChunks.Shifted;
    public Task<bool> AreRatesCurrent() => rateChunks.IsCurrent(RateRows);
    private async Task ReadRates(int offset)
    {
        if (!isOpen()) return;
        var rateSort = rateTable.Sort(); var rateFilters = rateTable.Filters();
        var filter = JsonSerializer.Serialize(new { RateCurrencyFilter?.Code, RateTableFilter, From = Date(RateFromFilter), To = Date(RateToFilter), RateDescending, Sort = TableSorts.Format(rateSort), Filters = rateTable.FilterKey });
        if (loadedRateFilter != filter || offset != RateRows.Count) offset = 0;
        var (code, table, from, to, descending) = (RateCurrencyFilter?.Code, RateTableCode, Date(RateFromFilter), Date(RateToFilter), RateDescending);
        Task<RatePage> Page(int start, int limit) => api.Rates(companyId, code, table, from, to, start, descending, rateSort, limit, rateFilters.Length == 0 ? null : rateFilters);
        var page = await Page(TableChunks.Offset(offset), TableChunks.Size + 1);
        if (page.CompanyId != companyId || page.Items.Any(x => x.CompanyId != companyId)) throw new ApiException(502, "Kursy dotyczą innej firmy.");
        var next = rateChunks.Accept(page.Items, offset, RateRows, async (start, limit) => (await Page(start, limit)).Items);
        if (offset == 0) RateRows.Clear();
        foreach (var row in next) RateRows.Add(row);
        if (offset == 0) rateCount = await TableCounts.Read(() => api.CountRates(companyId, RateCurrencyFilter?.Code, RateTableCode, Date(RateFromFilter), Date(RateToFilter),
            rateFilters.Length == 0 ? null : rateFilters));
        HasNextRates = rateChunks.More;
        loadedRateFilter = filter;
        StoredRateDates = (page.Sync?.Summary ?? $"Ostatnie tabele NBP: A {page.LastA:dd.MM.yyyy} · B {page.LastB:dd.MM.yyyy} · C {page.LastC:dd.MM.yyyy}.") +
            "\nKursy NBP są wspólne dla wszystkich firm instalacji; pobiera je codziennie około 13:00 usługa VATowiec Operations.";
    }
    // Lista wartości autofiltru kursów — z serwera, przy bieżących filtrach nad tabelą.
    public Task<TableColumnValuesResponse> RateColumnValues(string columnId, string? search, TableFilter[] others) =>
        api.RateColumnValues(companyId, columnId, search, RateCurrencyFilter?.Code, RateTableCode, Date(RateFromFilter), Date(RateToFilter),
            others.Length == 0 ? null : others);
    public Task LoadCurrencyHistory() => host.Run(() => ReadCurrencyHistory(0));
    public Task NextCurrencyHistory() => host.Run(() => ReadCurrencyHistory(currencyHistoryOffset + 50));
    public Task PreviousCurrencyHistory() => host.Run(() => ReadCurrencyHistory(Math.Max(0, currencyHistoryOffset - 50)));
    private async Task ReadCurrencyHistory(int offset)
    {
        var rows = await api.CurrencyHistory(companyId, offset);
        if (rows.Any(x => x.CompanyId != companyId)) throw new ApiException(502, "Historia walut dotyczy innej firmy.");
        CurrencyHistoryRows = rows.Take(50).ToArray(); HasNextCurrencyHistory = rows.Length > 50; currencyHistoryOffset = offset;
    }

    // Wywołuje ChangedAll okna — ekran odświeża się razem z resztą okna, jak przed wydzieleniem.
    internal void Refresh() => Changed(string.Empty);
    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

public sealed class CurrencySelection(CurrencyResponse currency, bool selected, Action changed) : INotifyPropertyChanged
{
    private bool isChecked = selected;
    public CurrencyResponse Currency { get; } = currency;
    public string Code => Currency.Code;
    public string Label => Currency + (Currency.IsActive ? " · aktywna" : " · nieaktywna");
    public bool IsChecked
    {
        get => isChecked;
        set
        {
            if (isChecked == value) return;
            isChecked = value; PropertyChanged?.Invoke(this, new(nameof(IsChecked))); changed();
        }
    }
    public event PropertyChangedEventHandler? PropertyChanged;
}

// Edytor aktywności waluty w firmie (ADR-048: bez wyboru tabel NBP — kursy są wspólne dla instalacji).
public sealed class CurrencySettingsEditor(CurrencyResponse original) : INotifyPropertyChanged
{
    private bool active = original.IsActive;
    private string? payload;
    private Guid operation = Guid.NewGuid();
    public event PropertyChangedEventHandler? PropertyChanged;
    public string Code => original.Code;
    public string Label => original.Code + " — " + original.Name;
    public bool IsPln => original.Code == "PLN";
    public bool IsActive { get => active; set { active = value; Changed(); } }
    public bool IsDirty => active != original.IsActive;
    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    public CurrencyWriteRequest Request()
    {
        var current = active.ToString();
        if (payload != current) { payload = current; operation = Guid.NewGuid(); }
        return new(operation, original.RowVersion, active);
    }
}
