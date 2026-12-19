using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz tabeli: uwaga do pliku albo różnica korekty.
public sealed class JpkLedgerRow(object item, Func<string, object?> cell) : ITableRowValues
{
    public object Item => item;
    public object? Cell(string column) => cell(column);
}

// ADR-088 §8: RAPORTY → „Pliki JPK: księga, ryczałt, środki trwałe”. Plik buduje i sprawdza API. Ekran zbiera okres i dane, których program
// nie zna, pokazuje podsumowanie z uwagami i zapisuje gotowy plik w Dokumenty\[Firma]\Raporty\JPK.
public sealed class JpkLedgerViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string RemarksTable = "JpkLedgerRemarks";
    public const string ChangesTable = "JpkLedgerChanges";
    public static readonly string[] Tables = [RemarksTable, ChangesTable];
    public static readonly TaxCodeChoice[] KindChoices = [.. JpkLedgerKinds.All.Select(x => new TaxCodeChoice(x, $"{JpkLedgerKinds.Label(x)} — {x}"))];
    private static readonly TaxCodeChoice Annual = new("Annual", "Plik roczny"), OnDemandMode = new("OnDemand", "Na żądanie urzędu");
    public const string RemarksTab = "Uwagi", ChangesTab = "Różnice od złożonego pliku";
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly string companyName;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly int lastYear; // ostatni zakończony rok
    private TaxCodeChoice kind = KindChoices[0], mode;
    private string yearText, caseNumber = "", tab = RemarksTab;
    private DateTime? start, from, to;
    private JpkLedgerPreview? preview;
    private bool changed, loaded;
    private Guid? operation;
    private string? resultText;
    private JpkLedgerRow[] all = [], rows = [];
    private JpkLedgerRow? current;
    public event PropertyChangedEventHandler? PropertyChanged;

    public JpkLedgerViewModel(IVatowiecApiClient api, Guid companyId, string companyName, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, DateOnly? today = null)
    {
        (this.api, this.companyId, this.companyName, this.canEdit, this.run, this.report, this.sort, this.filters) = (api, companyId, companyName, canEdit, run, report, sort, filters);
        var day = today ?? DateOnly.FromDateTime(DateTime.Today);
        lastYear = day.Year - 1;
        yearText = Math.Max(lastYear, JpkLedgerKinds.FirstAnnualYear).ToString(CultureInfo.InvariantCulture);
        // Dopóki nie ma roku, za który składa się plik roczny — plik na żądanie za rok bieżący do końca poprzedniego miesiąca.
        mode = lastYear >= JpkLedgerKinds.FirstAnnualYear ? Annual : OnDemandMode;
        var end = new DateTime(day.Year, day.Month, 1).AddDays(-1);
        (from, to) = (new DateTime(end.Year, 1, 1), end);
    }

    // Pytanie tak/nie — podaje okno.
    public Func<string, Task<bool>>? Confirm { get; set; }
    public bool BelongsTo(IVatowiecApiClient client, Guid company) => ReferenceEquals(api, client) && companyId == company;

    // --- Rodzaj, tryb i okres: zmiana czyści podgląd i dane wpisane do poprzedniego pliku ---

    public TaxCodeChoice Kind
    {
        get => kind;
        set
        {
            if (value is null || value == kind) return;
            kind = value;
            if (!ModeChoices.Contains(mode)) mode = OnDemandMode;
            Reset();
        }
    }
    // JPK_ST składa się co roku dopiero od 2029 r. — wcześniej tylko na żądanie.
    public TaxCodeChoice[] ModeChoices => kind.Code == JpkLedgerKinds.Assets && lastYear < JpkLedgerKinds.FirstAnnualAssetsYear ? [OnDemandMode] : [Annual, OnDemandMode];
    public TaxCodeChoice Mode { get => mode; set { if (value is null || value == mode) return; mode = value; Reset(); } }
    public bool IsOnDemand => mode == OnDemandMode;
    public bool IsAnnual => !IsOnDemand;
    public string YearText { get => yearText; set { if (value == yearText) return; yearText = value ?? ""; start = null; Reset(); } }
    public DateTime? Start { get => start; set { if (value == start) return; start = value; Reset(); } }
    public DateTime? From { get => from; set { if (value == from) return; from = value; Reset(); } }
    public DateTime? To { get => to; set { if (value == to) return; to = value; Reset(); } }
    public string CaseNumber { get => caseNumber; set { caseNumber = value ?? ""; Changed(); } }

    private void Reset()
    {
        (preview, changed, resultText, operation, tab) = (null, false, null, null, RemarksTab);
        (InKindWages, Opening, Closing, Region, District, Commune, PostOffice) = ("", "", "", "", "", "", "");
        CashMethod = AcceptPlaceholders = false;
        Arrange(null);
    }

    // --- Dane, których program nie zna (widoczne po przeliczeniu) ---

    private bool cashMethod, acceptPlaceholders;
    private string inKindWages = "", opening = "", closing = "", region = "", district = "", commune = "", postOffice = "";
    public bool CashMethod { get => cashMethod; set => Input(ref cashMethod, value); }
    public bool AcceptPlaceholders { get => acceptPlaceholders; set => Input(ref acceptPlaceholders, value); }
    public string InKindWages { get => inKindWages; set => Input(ref inKindWages, value ?? ""); }
    public string Opening { get => opening; set => Input(ref opening, value ?? ""); }
    public string Closing { get => closing; set => Input(ref closing, value ?? ""); }
    public string Region { get => region; set => Input(ref region, value ?? ""); }
    public string District { get => district; set => Input(ref district, value ?? ""); }
    public string Commune { get => commune; set => Input(ref commune, value ?? ""); }
    public string PostOffice { get => postOffice; set => Input(ref postOffice, value ?? ""); }

    private void Input<T>(ref T field, T value)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return;
        field = value;
        if (preview is null) return;
        changed = true;
        ChangedAll();
    }

    public bool HasPreview => preview is not null;
    public bool IsKpir => HasPreview && kind.Code == JpkLedgerKinds.Kpir;
    public bool HasCashMethod => HasPreview && kind.Code != JpkLedgerKinds.Assets;
    public bool HasPlaceholders => preview?.Placeholders > 0;
    public string PlaceholderText => $"Wpisy bez kontrahenta ({preview?.Placeholders ?? 0}): wpisz w pliku słowo „brak”";
    public bool NeedsAddress => preview?.NeedsAddress == true;

    // --- Podsumowanie ---

    public string Header => preview is not { } x ? "Wybierz rodzaj pliku i okres, a potem kliknij „Przelicz”."
        : $"{x.FormLabel} · {x.From:dd.MM.yyyy}–{x.To:dd.MM.yyyy} · {JpkLedgerText.Purpose(x.Purpose)}" + (x.CorrectsDocumentNumber is { } number ? $" pliku {number}" : "")
            + (IncomeTaxForms.Label(x.IncomeTaxForm) is { Length: > 0 } form ? $" · {form}" : "");
    public string Summary => preview is not { } x ? "" : kind.Code == JpkLedgerKinds.Assets
        ? $"Środki: {x.Rows} · wartość: {Money(x.Total)} · odpisy roku: {Money(x.YearWriteOffs ?? 0)}"
        : $"Wiersze: {x.Rows} · przychód: {Money(x.Total)}";
    public string IncomeText
    {
        get
        {
            if (preview?.Income is not { } x) return "";
            var text = $"Koszty {Money(x.Costs)} = spis na początek {Money(x.Opening)} ({x.OpeningSource}) + zakup towarów i materiałów {Money(x.PurchaseGoods)} + koszty uboczne {Money(x.IncidentalCosts)}" +
                $" − spis na koniec {Money(x.Closing)} ({x.ClosingSource}) + pozostałe wydatki {Money(x.Expenses)}" + (x.InKindWages == 0 ? "" : $" − wynagrodzenia w naturze {Money(x.InKindWages)}") + "." +
                $"\n{(x.Income < 0 ? "Strata" : "Dochód")} od początku roku: przychód {Money(x.Revenue)} − koszty {Money(x.Costs)} = {Money(x.Income)}.";
            return x.Advances is not { } saved || x.AdvancesPeriod is not { } period ? text
                : text + $" W zapisanych zaliczkach za {ClosedPeriodAreas.Month(period)}: {Money(saved)}" + (saved == x.Income ? " — zgodnie." : $", różnica {Money(x.Income - saved)}.");
        }
    }
    public string? ResultText => resultText;
    public string FooterText => preview is not { } x ? "" : string.Join(" ", new[]
    {
        x.Remarks.Count(r => r.IsBlocking) is > 0 and var blocking ? $"Uwagi do poprawy: {blocking}. Dopóki są, plik nie powstanie." : changed ? "" : "Plik można wytworzyć.",
        changed ? "Dane pliku zmieniły się — kliknij „Przelicz”." : "",
        x.ChangeCount > x.Changes.Length ? $"Różnic jest {x.ChangeCount}, lista pokazuje pierwsze {x.Changes.Length}." : "",
        x.Unsent > 0 ? $"Niewysłane pliki za ten okres w tabeli deklaracji: {x.Unsent}." : ""
    }.Where(t => t.Length > 0));
    private static string Money(decimal value) => value.ToString("N2", Pl) + " zł";

    // --- Tabela ---

    public string[] Tabs => preview?.Changes.Length > 0 ? [RemarksTab, ChangesTab] : [RemarksTab];
    public string Tab { get => tab; set { if (value is null || value == tab || !Tabs.Contains(value)) return; tab = value; Arrange(null); } }
    public bool HasTabs => Tabs.Length > 1;
    public string TableId => tab == ChangesTab ? ChangesTable : RemarksTable;
    public JpkLedgerRow[] Rows => rows;
    public JpkLedgerRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } current = value; ChangedAll(); } }
    private string CountName => tab == ChangesTab ? "Różnice" : "Uwagi";
    public string CountText => preview is null ? "" : TableCounts.Text(CountName, TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => preview is null ? "" : TableCounts.Hint(CountName, "pliku", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    public Task Arrange() { Arrange(current?.Item); return Task.CompletedTask; }

    private void Arrange(object? item)
    {
        all = preview is not { } x ? [] : tab == ChangesTab
            ? [.. x.Changes.Select(c => new JpkLedgerRow(c, column => column == "Change" ? c.Change : c.Text))]
            : [.. x.Remarks.Select(r => new JpkLedgerRow(r, column => column switch { "Kind" => JpkLedgerRemarkKinds.Label(r.Kind), "Subject" => r.Subject, _ => r.Text }))];
        rows = LocalTable.Apply(all, TableCatalog.Find(TableId)!, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = item is null ? null : rows.FirstOrDefault(r => Equals(r.Item, item));
        ChangedAll();
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.Find(TableId)!, column, others, search, (row, id) => row.Cell(id));

    // Wpis księgi albo ewidencji przychodów lub karta środka, których dotyczy zaznaczona uwaga.
    public JpkLedgerRemark? Target => current?.Item is JpkLedgerRemark { } x && (x.EntryId ?? x.AssetId) is not null ? x : null;
    public (DateOnly From, DateOnly To)? Period => preview is { } x ? (x.From, x.To) : null;

    // --- Obliczenie ---

    private static string? Text(string value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static string Text(decimal? value) => value?.ToString("N2", Pl) ?? "";
    private static DateOnly? Day(DateTime? value) => value is { } x ? DateOnly.FromDateTime(x) : null;

    private static bool Amount(string text, string label, List<string> errors, out decimal? value)
    {
        value = null;
        if (string.IsNullOrWhiteSpace(text)) return true;
        if (UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(text), out var x)) { value = x; return true; }
        errors.Add($"{label}: wpisz kwotę, np. 1234,56.");
        return false;
    }

    private JpkLedgerInput? ReadInput()
    {
        var errors = new List<string>();
        Amount(InKindWages, "Wynagrodzenia w naturze", errors, out var wages);
        Amount(Opening, "Spis na początek", errors, out var first);
        Amount(Closing, "Spis na koniec", errors, out var last);
        if (errors.Count > 0) { report(string.Join(" ", errors)); return null; }
        return new(CashMethod, wages, first, last, AcceptPlaceholders, Text(Region), Text(District), Text(Commune), Text(PostOffice));
    }

    private JpkLedgerRequest? Request(JpkLedgerInput? input)
    {
        if (IsOnDemand)
        {
            if (from is not null && to is not null) return new(kind.Code, true, Day(from), Day(to), input, Text(caseNumber));
            report("Podaj okres z wezwania urzędu: datę od i datę do.");
            return null;
        }
        if (int.TryParse(yearText.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var year) && year is >= 2000 and <= 9998)
            return start is null ? new(kind.Code, false, null, new(year, 12, 31), input) : new(kind.Code, false, Day(start), new(year, 12, 31), input);
        report("Podaj rok pliku, np. 2026.");
        return null;
    }

    private void Accept(JpkLedgerPreview value)
    {
        var item = current?.Item;
        preview = value;
        var x = value.Input;
        (cashMethod, acceptPlaceholders, inKindWages, opening, closing) = (x.CashMethod, x.AcceptPlaceholders, Text(x.InKindWages), Text(x.Opening), Text(x.Closing));
        (region, district, commune, postOffice) = (x.Region ?? "", x.District ?? "", x.Commune ?? "", x.PostOffice ?? "");
        changed = false;
        if (!Tabs.Contains(tab)) tab = RemarksTab;
        Arrange(item);
    }

    private async Task<bool> Read()
    {
        // Pierwszy podgląd okresu — bez danych wejściowych: serwer podpowiada je z poprzedniego pliku.
        var input = preview is null ? null : ReadInput();
        if (preview is not null && input is null || Request(input) is not { } request) return false;
        Accept(await api.JpkLedgerPreview(companyId, request));
        return true;
    }

    // Otwarcie ekranu: rodzaj pliku według formy opodatkowania firmy (ryczałt — ewidencja przychodów).
    public Task Load() => run(async () =>
    {
        await Read();
        if (loaded || preview is null) return;
        loaded = true;
        if (kind.Code != JpkLedgerKinds.Kpir || !RevenueRecordRules.KeepsRecords(preview.IncomeTaxForm)) return;
        kind = KindChoices.Single(x => x.Code == JpkLedgerKinds.Revenue);
        Reset();
        await Read();
    });

    public Task Calculate() => run(async () => { loaded = true; if (await Read()) resultText = null; ChangedAll(); });

    // --- Wytworzenie pliku ---

    public bool CanEdit => canEdit;
    public string? GenerateHint => !canEdit ? "Wytworzenie pliku wymaga prawa do edycji dokumentów."
        : preview is null ? "Najpierw przelicz plik."
        : changed ? "Dane pliku zmieniły się — najpierw „Przelicz”."
        : !preview.CanGenerate ? "Popraw uwagi oznaczone „do poprawy” i przelicz plik."
        : null;
    public bool CanGenerate => GenerateHint is null;

    public async Task Generate()
    {
        if (!CanGenerate) return;
        operation ??= Guid.NewGuid();
        if (await Send(false) is not { } question) return;
        if (Confirm is { } ask && await ask(question)) await Send(true);
        else operation = null;
    }

    // Zwraca pytanie o zastąpienie niewysłanego pliku; null — plik zapisany albo błąd pokazany użytkownikowi.
    private async Task<string?> Send(bool replace)
    {
        string? question = null;
        await run(async () =>
        {
            if (preview?.Fingerprint is not { } fingerprint || ReadInput() is not { } input || Request(input) is not { } request) return;
            request = request with { Fingerprint = fingerprint, OperationId = operation, ComputerName = Environment.MachineName, ReplaceUnsent = replace };
            var replaced = replace ? (await api.Declarations(companyId)).Where(x => x.Status == DeclarationStatuses.Created && x.FormCode == request.Kind && x.IsOnDemand == request.OnDemand).ToArray() : [];
            JpkLedgerGenerated result;
            try { result = await GeneratedJpk.Pending(() => api.GenerateJpkLedger(companyId, request), report); }
            catch (ApiException error) when (error.Code == "jpk_ledger_unsent_exists") { question = error.Message; return; }
            catch (ApiException) { operation = null; throw; }
            operation = null;
            var removed = await GeneratedJpk.RemoveReplaced(api, companyId, companyName, replaced);
            var path = await GeneratedJpk.Save(companyName, result.FileName, result.ContentBase64);
            await GeneratedJpk.WritePath(api, companyId, result.Declaration, path, report);
            resultText = $"Wytworzono {result.Declaration.DocumentNumber}: {path}. Plik jest w tabeli RAPORTY → Deklaracje ze statusem „Wytworzony”." + removed
                + (request.OnDemand ? " Wyślij go przez bramkę MF albo przekaż na nośniku — nie pocztą elektroniczną." : "");
            report(resultText);
            Accept(await api.JpkLedgerPreview(companyId, request with { Fingerprint = null, OperationId = null, ReplaceUnsent = false }));
        });
        return question;
    }

    // --- Dane kontrahentów z kartoteki ---

    public bool CanFill => canEdit && preview is not null && kind.Code != JpkLedgerKinds.Assets;
    public async Task FillCounterparties()
    {
        if (!CanFill || Period is not { } period || Confirm is not { } ask) return;
        if (!await ask("Uzupełnić z kartoteki puste pola kontrahentów (kraj, nazwa, adres) we wpisach tego okresu? Program wpisze dane na dzień dokumentu. Wypełnionych pól nie zmieni, zamknięte miesiące pominie.")) return;
        await run(async () =>
        {
            var result = await api.FillJpkCounterparties(companyId, new(kind.Code, period.From, period.To, Guid.NewGuid()));
            await Read();
            report($"Uzupełnione wpisy: {result.Filled}." + (result.Left > 0 ? $" Wpisy, w których nadal czegoś brakuje: {result.Left}." : "")
                + (result.ClosedMonths.Length > 0 ? $" Pominięte zamknięte miesiące: {string.Join(", ", result.ClosedMonths)}." : ""));
        });
    }

    // Żądanie wydruku podsumowania — z tych samych danych co podgląd.
    public JpkLedgerRequest? PrintRequest => preview is null || changed ? null : Request(preview.Input);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
