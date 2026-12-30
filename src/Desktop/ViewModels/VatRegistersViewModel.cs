using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Wiersz tabeli ewidencji: wartości komórek z kodów pól JPK (kolumny kwot zależą od strony).
public sealed record VatEntryTableRowView(VatEntryTableItem Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        VatEntryTable.JpkLp => Item.JpkLp,
        "Period" => Item.Period,
        "RegisterName" => Item.VatRegisterName,
        "KindSymbol" => Item.KindSymbol,
        "DocumentNumber" => Item.DocumentNumber,
        "SaleDate" => Item.SaleDate,
        "ReceivedDate" => Item.ReceivedDate,
        "IssueDate" => Item.IssueDate,
        "CounterpartyName" => Item.CounterpartyName,
        "CounterpartyTaxId" => Item.CounterpartyTaxId,
        VatEntryTable.TaxTotal => Item.TaxTotal,
        VatEntryTable.RateNet => Item.RateNet,
        VatEntryTable.RateVat => Item.RateVat,
        VatEntryTable.Markers => string.Join(" ", Item.Markers),
        "EventKind" => VatEntryEventKinds.Label(Item.EventKind),
        "ExportToJpk" => Item.ExportToJpk,
        "ManualChanged" => Item.ManualChanged,
        "ImportLineNumber" => Item.ImportLineNumber,
        "Notes" => Item.Notes,
        _ when OwnColumns.Is(column) => OwnColumns.Cell(Item.OwnValues, column),
        "KsefNumber" => Item.KsefNumber,
        "KsefAssignedAt" => Item.KsefAssignedAt,
        "KsefMarker" => Item.KsefMarker,
        "InternalNumber" => Item.InternalNumber,
        "InvoiceNumber" => Item.InvoiceNumber,
        "DocumentDescription" => Item.DocumentDescription,
        "CurrencyCode" => Item.CurrencyCode,
        "DocumentTotal" => Item.DocumentTotal,
        "ExchangeRate" => Item.ExchangeRate,
        "CounterpartyCode" => Item.CounterpartyCode,
        "CounterpartyCountry" => Item.CounterpartyCountry,
        "ExclusionReason" => VatEntryText.Exclusion(Item.ExclusionReason),
        "DeductionPercent" => Item.DeductionPercent,
        "ProportionYear" => Item.ProportionYear,
        "ProportionPercent" => Item.ProportionPercent,
        "ReduceNetAmount" => Item.ReduceNetAmount,
        "MarginPurchaseValue" => Item.MarginPurchaseValue,
        "MarginNote" => Item.MarginNote,
        "PaymentDueDate" => Item.PaymentDueDate,
        "PaidDate" => Item.PaidDate,
        "RelatedEntryId" => Item.RelatedEntryId,
        "Id" => Item.Id,
        "DocumentId" => Item.DocumentId,
        "ManualChangedAt" => Item.ManualChangedAt,
        "CreatedAt" => Item.CreatedAt,
        "UpdatedAt" => Item.UpdatedAt,
        _ => Item.Amounts.Where(a => a.Field == column).Select(a => (decimal?)a.Amount).FirstOrDefault()
    };
}

// Dokument listy pomocniczej (poza ewidencją / ujęty częściowo) z zaznaczeniem do „Do ewidencji”.
internal interface IVatBatchRow
{
    bool Selected { get; set; }
    string? Result { get; set; }
}

public sealed class VatPendingRow(VatPendingDocument item) : EditorRow, ITableRowValues, IVatBatchRow
{
    private bool selected;
    private string? result;
    public VatPendingDocument Item { get; } = item;
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public string Name => Item.Number ?? $"dokument {Item.DocumentId}";
    // Wynik „Do ewidencji” dla wielu dokumentów (zapisano / pominięto z powodem).
    public string? Result { get => result; set => Set(ref result, value); }
    public object? Cell(string column) => column switch
    {
        "KindSymbol" => Item.KindSymbol,
        "Number" => Item.Number,
        "IssueDate" => Item.IssueDate,
        "PeriodDate" => Item.PeriodDate,
        "CounterpartyName" => Item.CounterpartyName,
        "TotalAmount" => Item.TotalAmount,
        "CurrencyCode" => Item.CurrencyCode,
        "State" => result ?? VatCoverageStates.Label(Item.State),
        "MissingNet" => Item.MissingNet,
        "MissingVat" => Item.MissingVat,
        _ => null
    };
}

// §7.11: podpowiedź ulgi na złe długi / korekty niezapłaconego zakupu z zaznaczeniem do wpisu zbiorczego.
public sealed class VatBadDebtRow(VatBadDebtCandidate item) : EditorRow, ITableRowValues, IVatBatchRow
{
    private bool selected;
    private string? result;
    public VatBadDebtCandidate Item { get; } = item;
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public string Name => Item.Number ?? $"dokument {Item.DocumentId}";
    public string? Result { get => result; set => Set(ref result, value); }
    public object? Cell(string column) => column switch
    {
        "KindSymbol" => Item.KindSymbol,
        "Number" => Item.Number,
        "IssueDate" => Item.IssueDate,
        "CounterpartyName" => Item.CounterpartyName,
        "TotalAmount" => Item.TotalAmount,
        "CurrencyCode" => Item.CurrencyCode,
        "DueDate" => Item.DueDate,
        "Day90" => Item.Day90,
        "Vat" => Item.Vat,
        "State" => result ?? (Item.Day90 > DateOnly.FromDateTime(DateTime.Today) ? "90. dzień jeszcze nie minął" : "do decyzji: niezapłacona?"),
        _ => null
    };
}

// ADR-069 §8: DOKUMENTY → Rejestry VAT. Wybór rejestru („Cała sprzedaż”, „Cały zakup” albo jeden rejestr), miesiące
// ewidencji, wspólna tabela (sortowanie i autofiltr na serwerze, porcje przy przewijaniu), sumy całego wyniku z serwera,
// Lp. JPK robocza. Edycja w komórkach: miesiąc, kwoty pól K i uwagi (zapis wiersza z wersją; ręczna zmiana kwot
// oznacza wiersz „do sprawdzenia”, §7.1). Lista pomocnicza: dokumenty poza ewidencją i ujęte częściowo z „Do ewidencji”
// dla zaznaczonych (propozycja programu bez zmian — dokumenty z uwagami programu są pomijane do decyzji w dokumencie).
public sealed class VatRegistersViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
    string? choice = null, Action<string>? choiceSaved = null, Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null,
    DateOnly? today = null, Func<bool>? refuseChange = null) : INotifyPropertyChanged, ICountedTable
{
    public const int Chunk = MainViewModel.TableChunk;
    public const string PendingTableId = "VatPendingDocuments";
    public const string BadDebtTableId = "VatBadDebtCandidates";
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    private static readonly TextChoice WholeSale = new(VatRegisterSides.Sale, "Cała sprzedaż"), WholePurchase = new(VatRegisterSides.Purchase, "Cały zakup");
    private TextChoice[] registers = [WholeSale, WholePurchase];
    private Dictionary<string, string> codes = [];
    private TextChoice register = WholeSale;
    private TablePeriodState? period;
    private VatEntryTableRowView? current;
    private VatEntryTotals? totals;
    private int? allEntries;
    private VatPendingRow[] pendingAll = [];
    private VatBadDebtRow[] badDebtAll = [];
    private bool onlyJpk, hasMore, showPending, showBadDebts;
    private string? loadedKey;

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanEdit { get; } = canEdit;
    // Pytanie serwera o zmianę miesiąca z wysłanym JPK (ADR-092 §4.4).
    public Func<string, Task<bool>>? Confirm { get; set; }
    private RefusedChoice? choices;
    private RefusedChoice Choices => choices ??= new(refuseChange, name => Changed(name));
    public TextChoice[] Registers => registers;
    public TextChoice Register
    {
        get => Choices.Shown(register);
        set
        {
            if (value is null || value.Code == register.Code) return;
            if (Choices.Refuses(value)) return;
            var sideChanged = Side(value) != Side(register);
            register = value; Changed(); Changed(nameof(TableId)); Changed(nameof(IsSale)); Changed(nameof(IsPurchase));
            if (codes.TryGetValue(value.Code!, out var saved)) choiceSaved?.Invoke(saved);
            _ = sideChanged ? Reload() : Show();
        }
    }
    public bool IsSale => Side(register) == VatRegisterSides.Sale;
    public bool IsPurchase => !IsSale;
    public string TableId => VatEntryTable.TableId(Side(register));
    public TablePeriodState Period => period ??= new TablePeriodState([TablePeriods.VatPeriod], TablePeriods.VatPeriod, Reload, _ => { },
        (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
    public bool StartsOnlyJpk { init => onlyJpk = value; }
    public bool OnlyJpk { get => Choices.Shown(onlyJpk); set { if (onlyJpk == value) return; if (Choices.Refuses(value)) return; onlyJpk = value; Changed(); _ = Show(); } }
    public ObservableCollection<VatEntryTableRowView> Rows { get; } = [];
    public VatEntryTableRowView? Current
    {
        get => current;
        set
        {
            if (Held(value?.Item.DocumentId, () => Current = Rows.FirstOrDefault(x => x.Item.Id == value!.Item.Id))) return;
            current = value; Changed(); Changed(nameof(HasCurrent)); Changed(nameof(CanWithdraw)); Changed(nameof(CanOpenDocument)); Follow();
        }
    }

    // ADR-092 krok 6: pod listą dokument zaznaczonego wiersza — w każdym widoku.
    public LinkedDocumentViewModel? Linked { get; init; }
    private object? CurrentRow => showPending ? currentPending : showBadDebts ? currentBadDebt : current;
    private void Follow() => Linked?.Follow(CurrentRow, DocumentToOpen, $"{register.Code}|{View.Code}|{Period.Value}", "Wiersz bez dokumentu", "Wiersz ewidencji nie jest powiązany z dokumentem — jego miesiąc, kwoty i uwagi zmienisz w tabeli.");
    private bool Held(int? documentId, Action again, [CallerMemberName] string? name = null)
    {
        if (documentId is null || Linked?.Holds(documentId, again) != true) return false;
        _ = LinkedDocumentViewModel.Later(() => Changed(name));
        return true;
    }

    // Liczby przy miesiącach: dokumenty strony rejestru do ujęcia w ewidencji.
    private MonthCounter? months;
    private MonthCounter Months => months ??= new(() => Period, (from, to) => api.VatPendingMonths(companyId, new(Side(register), from, to)), () => Changed(nameof(MonthCounts)));
    public DocumentMonthCount[] MonthCounts => Months.Items;
    public Task MonthCounting => Months.Counting;

    // Po zmianie dokumentu albo jego ewidencji w szczegółach: lista odświeża się w tle, a wiersze, zaznaczenie i wyniki zostają na miejscu.
    // Odpowiedź dla listy, którą w tym czasie wczytano od nowa, jest pomijana.
    private int reads;
    public async Task DocumentChanged()
    {
        var read = ++reads;
        var value = Period.Value;
        try
        {
            if (showPending)
            {
                var items = await api.VatPending(companyId, new(Side(register), value.From, value.To));
                if (read != reads) return;
                var before = pendingAll.DistinctBy(x => x.Item.DocumentId).ToDictionary(x => x.Item.DocumentId);
                var id = currentPending?.Item.DocumentId;
                pendingAll = [.. items.Select(x => { var row = Wrap(x, before.GetValueOrDefault(x.DocumentId)?.Result); row.Selected = before.GetValueOrDefault(x.DocumentId)?.Selected == true; return row; })];
                currentPending = pendingAll.FirstOrDefault(x => x.Item.DocumentId == id);
                await ArrangePending();
            }
            else if (showBadDebts)
            {
                var items = await api.VatBadDebtCandidates(companyId, new(Side(register), value.From, value.To));
                if (read != reads) return;
                var before = badDebtAll.DistinctBy(x => (x.Item.DocumentId, x.Item.DueDate)).ToDictionary(x => (x.Item.DocumentId, x.Item.DueDate));
                var key = currentBadDebt is { } b ? (b.Item.DocumentId, b.Item.DueDate) : default;
                badDebtAll = [.. items.Select(x => { var old = before.GetValueOrDefault((x.DocumentId, x.DueDate)); var row = WrapBadDebt(x, old?.Result); row.Selected = old?.Selected == true; return row; })];
                currentBadDebt = badDebtAll.FirstOrDefault(x => (x.Item.DocumentId, x.Item.DueDate) == key);
                await ArrangeBadDebts();
            }
            else
            {
                var request = Request();
                var count = Math.Max(Rows.Count, Chunk);
                var fresh = new List<VatEntryTableItem>();
                var more = true;
                while (more && fresh.Count < count)
                {
                    var found = await api.SearchVatEntries(companyId, request with { Offset = fresh.Count, Limit = Chunk + 1 });
                    more = found.Length > Chunk;
                    fresh.AddRange(found.Take(Chunk));
                }
                var sums = await api.VatEntryTotals(companyId, request);
                int? every = allEntries is null ? null : (await api.VatEntryTotals(companyId, request with { OnlyJpk = false, Filters = null })).Rows;
                if (read != reads) return;
                var id = current?.Item.Id;
                QuietRead.Sync(Rows, [.. fresh.Select(x => new VatEntryTableRowView(x))], (a, b) => JsonSerializer.Serialize(a.Item) == JsonSerializer.Serialize(b.Item));
                totals = sums; allEntries = every; hasMore = more;
                current = Rows.FirstOrDefault(x => x.Item.Id == id);
                ChangedAll();
            }
        }
        catch (Exception error) when (QuietRead.Failed(error)) { report("Zmianę zapisano, ale lista się nie odświeżyła — użyj „Odśwież”."); }
        Follow();
        Months.Count();
    }
    // Lista wczytana od nowa.
    private void Loaded() { Follow(); Linked?.Refresh(); Months.Count(); }
    public bool HasCurrent => current is not null;
    public bool CanWithdraw => CanEdit && current is not null;
    public bool HasMore => hasMore;
    // ADR-079 §10: pod tabelą tylko brak wierszy (i sumy); liczba wierszy — na pasku stanu okna.
    public string ListStatus => Rows.Count == 0 ? $"Brak wierszy ewidencji ({Period.Label})." : "";
    public VatEntryTotals? Totals => totals;
    public string TotalsText
    {
        get
        {
            if (totals is not { } t) return "";
            var parts = new List<string> { $"Wierszy ewidencji: {t.Rows}", $"w tym do pliku JPK: {t.JpkRows}" };
            parts.AddRange(t.Amounts.Where(a => a.Amount != 0).Select(a => $"{VatEntryTable.Label(a.Field)}: {a.Amount.ToString("N2", Polish)}"));
            // Miesiące sprzed JPK_V7 nie mają pól JPK — pokazujemy kwoty według stawek.
            if (t.Amounts.Length == 0 && (t.RateNet != 0 || t.RateVat != 0))
                parts.AddRange([$"netto według stawek: {t.RateNet.ToString("N2", Polish)}", $"VAT według stawek: {t.RateVat.ToString("N2", Polish)}"]);
            else parts.Add($"{(IsSale ? "VAT należny" : "VAT naliczony")}: {t.TaxTotal.ToString("N2", Polish)}");
            return string.Join(" · ", parts);
        }
    }

    // Lista pomocnicza zamiast tabeli wierszy.
    public bool ShowPending
    {
        get => showPending;
        set { if (showPending == value) return; if (Choices.Refuses(value)) return; showPending = value; if (value) showBadDebts = false; ChangedModes(); _ = Show(); }
    }
    // §7.11: lista podpowiedzi ulgi na złe długi (sprzedaż) albo korekty niezapłaconego zakupu (zakup).
    public bool ShowBadDebts
    {
        get => showBadDebts;
        set { if (showBadDebts == value) return; if (Choices.Refuses(value)) return; showBadDebts = value; if (value) showPending = false; ChangedModes(); _ = Show(); }
    }
    private void ChangedModes() { Changed(nameof(ShowPending)); Changed(nameof(ShowBadDebts)); Changed(nameof(ShowEntries)); Changed(nameof(CanOpenDocument)); Changed(nameof(View)); }
    // ADR-079 §10: widok ekranu w pasku filtrów (jedna lista zamiast przełączników) — ewidencja albo lista pomocnicza.
    public static readonly TextChoice[] Views = [new("Entries", "Ewidencja"), new("Pending", "Dokumenty do ujęcia"), new("BadDebts", "Złe długi (90. dzień)")];
    public TextChoice View
    {
        get => Choices.Shown(showPending ? Views[1] : showBadDebts ? Views[2] : Views[0]);
        set
        {
            if (value is null || value.Code == View.Code) return;
            if (Choices.Refuses(value)) return;
            if (value.Code == "Pending") ShowPending = true;
            else if (value.Code == "BadDebts") ShowBadDebts = true;
            else if (showPending) ShowPending = false;
            else ShowBadDebts = false;
        }
    }
    public bool ShowEntries => !showPending && !showBadDebts;
    public VatPendingRow[] PendingRows { get; private set; } = [];
    private VatPendingRow? currentPending;
    public VatPendingRow? CurrentPending
    {
        get => currentPending;
        set
        {
            if (value is null && PendingRows.Contains(currentPending)) { Changed(); return; }
            if (Held(value?.Item.DocumentId, () => CurrentPending = PendingRows.FirstOrDefault(x => x.Item.DocumentId == value!.Item.DocumentId))) return;
            currentPending = value; Changed(); Changed(nameof(CanOpenDocument)); Follow();
        }
    }
    // „Pokaż dokument”: wskazany wiersz ewidencji albo dokument z listy pomocniczej.
    public int? DocumentToOpen => showPending ? currentPending?.Item.DocumentId : showBadDebts ? currentBadDebt?.Item.DocumentId : current?.Item.DocumentId;
    public bool CanOpenDocument => DocumentToOpen is not null;
    // ADR-092 §11.28: „Poprzedni / Następny dokument” w formularzu otwartym z tego widoku; dokument z kilkoma wierszami jest raz.
    public DocumentListSource DocumentList => showPending
        ? new(() => PendingRows.Select(x => (int?)x.Item.DocumentId), id => { if (currentPending?.Item.DocumentId != id && PendingRows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) CurrentPending = row; })
        : showBadDebts
        ? new(() => BadDebtRows.Select(x => (int?)x.Item.DocumentId), id => { if (currentBadDebt?.Item.DocumentId != id && BadDebtRows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) CurrentBadDebt = row; })
        : new(() => Rows.Select(x => (int?)x.Item.DocumentId), id => { if (current?.Item.DocumentId != id && Rows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) Current = row; }, () => hasMore, LoadMore);
    public bool CanRegisterSelected => CanEdit && pendingAll.Any(x => x.Selected);
    public string PendingStatus => pendingAll.Length == 0 ? $"Wszystkie dokumenty ({(IsSale ? "sprzedaż" : "zakup")}, {Period.Label}) są ujęte w ewidencji albo rozpatrzone." : "";

    // ADR-079 §10: liczba wierszy widoku na pasku stanu (ewidencja — z sum serwera, listy pomocnicze — w pamięci).
    private string SideText => IsSale ? "sprzedaż" : "zakup";
    public string CountText => showPending ? TableCounts.Text("Dokumenty do ujęcia", TableCounts.Local(PendingRows.Length, pendingAll.Length), 0, false) + Marked(pendingAll)
        : showBadDebts ? TableCounts.Text("Faktury (90. dzień)", TableCounts.Local(BadDebtRows.Length, badDebtAll.Length), 0, false) + Marked(badDebtAll)
        : TableCounts.Text("Wiersze ewidencji", EntryCount, Rows.Count, hasMore);
    public string CountHint => showPending ? TableCounts.Hint($"Dokumenty do ujęcia ({SideText})", $"w okresie {Period.Label}", "autofiltr", TableCounts.Local(PendingRows.Length, pendingAll.Length), false)
        : showBadDebts ? TableCounts.Hint($"Faktury ({SideText}) z 90. dniem od terminu płatności", $"w okresie {Period.Label}", "autofiltr", TableCounts.Local(BadDebtRows.Length, badDebtAll.Length), false)
        : TableCounts.Hint($"Wiersze ewidencji ({register.Label})", $"w okresie {Period.Label}", "tylko do pliku JPK, autofiltr", EntryCount, hasMore);
    private TableCountResponse? EntryCount => totals is { } t ? new(t.Rows, allEntries ?? t.Rows) : null;
    private static string Marked(IEnumerable<IVatBatchRow> rows) => rows.Count(x => x.Selected) is > 0 and var n ? $" · zaznaczone: {n}" : "";

    private static string Side(TextChoice choice) => choice.Code!.StartsWith(VatRegisterSides.Purchase, StringComparison.Ordinal) ? VatRegisterSides.Purchase : VatRegisterSides.Sale;
    private static int? RegisterId(TextChoice choice) => choice.Code!.Split(':') is [_, var id] && int.TryParse(id, CultureInfo.InvariantCulture, out var value) ? value : null;

    public Task Load() => run(async () =>
    {
        try
        {
            var rows = await api.DocumentDictionaryRows(companyId, "VatRegisters");
            var list = new List<TextChoice> { WholeSale, WholePurchase };
            codes = new() { [WholeSale.Code!] = WholeSale.Code!, [WholePurchase.Code!] = WholePurchase.Code! };
            foreach (var row in rows.Where(x => x.Values.GetValueOrDefault("Kind") is VatRegisterSides.Sale or VatRegisterSides.Purchase)
                         .OrderBy(x => x.Values.GetValueOrDefault("Kind") == VatRegisterSides.Purchase).ThenBy(x => x.Id))
            {
                var kind = row.Values["Kind"]!;
                var code = $"{kind}:{row.Id}";
                var name = row.Values.GetValueOrDefault("Name") ?? row.Values.GetValueOrDefault("Code") ?? $"#{row.Id}";
                list.Add(new(code, (kind == VatRegisterSides.Sale ? "Sprzedaż — " : "Zakup — ") + name + (row.Values.GetValueOrDefault("IsActive") == "false" ? " (nieaktywny)" : "")));
                if (row.Values.GetValueOrDefault("Code") is { } registerCode) codes[code] = "Code:" + registerCode;
            }
            registers = [.. list];
            var remembered = choice is null ? null : codes.FirstOrDefault(x => x.Value == choice).Key;
            // Najpierw lista, potem rejestr: pole wyboru po podmianie listy odsyła dotychczasową pozycję. Gdyby rejestr był już zmieniony,
            // powiązanie uznałoby go za pokazany i pole zostałoby przy „Cała sprzedaż”, a tabela czytałaby zapamiętany zakup.
            Changed(nameof(Registers));
            register = registers.FirstOrDefault(x => x.Code == remembered) ?? WholeSale;
            Changed(nameof(Register));
        }
        catch (ApiException ex) when (ex.StatusCode is not (401 or 403)) { KeepSide(); }
        catch (NotSupportedException) { KeepSide(); }
        ChangedAll();
        await ReadRows(0);
        ChangedAll();
        Loaded();
    });

    // Bez słownika rejestrów zostaje przynajmniej wybrana strona: „Rejestr zakupów” nie może pokazać sprzedaży.
    private void KeepSide() => register = choice == WholePurchase.Code ? WholePurchase : register;

    // Okno zamknięte albo z inną firmą — czekający odczyt listy przestaje czekać (LatestRead).
    public Func<bool>? Abandoned { get; init; }
    private LatestRead? latest;
    public Task Show() => (latest ??= new(run, () => (showPending, showBadDebts, Side(register), Period.Value, JsonSerializer.Serialize(Request())), ReadView, Abandoned)).Run();
    private async Task ReadView()
    {
        if (showPending) { await ReadPending(); return; }
        if (showBadDebts) { await ReadBadDebts(); return; }
        await ReadRows(0); ChangedAll(); Loaded();
    }
    private Task Reload() => Show();

    // Powrót z dokumentu otwartego z rejestru (uwaga właściciela 2026-12-13): świeże dane — dokument mógł się zmienić —
    // w tym samym rejestrze, okresie i widoku, z tym samym wskazanym wierszem i zaznaczeniami listy pomocniczej.
    public async Task Refresh()
    {
        var (entry, entryDocument, count) = (current?.Item.Id, (int?)current?.Item.DocumentId, Rows.Count);
        var pending = currentPending?.Item.DocumentId;
        var ticked = pendingAll.Where(x => x.Selected).Select(x => x.Item.DocumentId).ToHashSet();
        var badDebt = currentBadDebt is { } b ? (b.Item.DocumentId, b.Item.DueDate) : default((int, DateOnly)?);
        var badTicked = badDebtAll.Where(x => x.Selected).Select(x => (x.Item.DocumentId, x.Item.DueDate)).ToHashSet();
        await Show();
        // Tyle wierszy, ile było wczytanych — wiersz z dalszej porcji nadal da się zaznaczyć. Nieudany odczyt przerywa.
        for (var before = -1; ShowEntries && hasMore && Rows.Count < count && Rows.Count > before;) { before = Rows.Count; await LoadMore(); }
        foreach (var row in pendingAll) if (ticked.Contains(row.Item.DocumentId)) row.Selected = true;
        foreach (var row in badDebtAll) if (badTicked.Contains((row.Item.DocumentId, row.Item.DueDate))) row.Selected = true;
        // Zapis dokumentu mógł zastąpić jego wiersze nowymi — wtedy zaznacza się pierwszy wiersz tego dokumentu.
        if (entry is { } id && (Rows.FirstOrDefault(r => r.Item.Id == id) ?? Rows.FirstOrDefault(r => r.Item.DocumentId == entryDocument)) is { } entryRow) Current = entryRow;
        if (pending is { } document && PendingRows.FirstOrDefault(r => r.Item.DocumentId == document) is { } pendingRow) CurrentPending = pendingRow;
        if (badDebt is { } key && BadDebtRows.FirstOrDefault(r => (r.Item.DocumentId, r.Item.DueDate) == key) is { } badDebtRow) CurrentBadDebt = badDebtRow;
    }
    // Wiersz wskazany na liście dokumentów: lista doczytuje się aż do niego. false — nie ma go wśród wierszy (np. ukrywa go autofiltr).
    public async Task<bool> ShowEntry(int id)
    {
        await run(async () =>
        {
            while (hasMore && Rows.All(x => x.Item.Id != id)) await ReadRows(Rows.Count);
            ChangedAll();
        });
        if (Rows.FirstOrDefault(x => x.Item.Id == id) is not { } row) return false;
        Current = row;
        return true;
    }
    public Task LoadMore() => hasMore && ShowEntries ? run(async () => { await ReadRows(Rows.Count); ChangedAll(); }) : Task.CompletedTask;

    public VatEntrySearchRequest Request(TableFilter[]? others = null, bool forValues = false)
    {
        var columnFilters = forValues ? others : filters?.Invoke(TableId);
        var order = sort?.Invoke(TableId);
        return new(Side(register), RegisterId(register), Period.Value, onlyJpk, order is { Length: > 0 } ? order : null,
            columnFilters is { Length: > 0 } ? columnFilters : null);
    }

    public Task<TableColumnValuesResponse> ColumnValues(string column, string? search, TableFilter[] others) =>
        api.VatEntryColumnValues(companyId, new(Request(others, true), column, search));

    private readonly TableChunks<VatEntryTableItem> chunks = new(x => x.Id, x => x.RowVersion);
    private VatEntrySearchRequest? totalsRequest;
    public bool IsShifted => chunks.Shifted;
    // Sumy są osobnym zapytaniem po wierszach: ktoś mógł zmienić wiersz między nimi. Czytamy więc ponownie najpierw wiersze (także jedną
    // porcję), a potem sumy — dopiero zgodność obu mówi, że pokazane wiersze i suma opisują ten sam stan.
    public async Task<bool> IsCurrent() => await chunks.IsCurrent(Rows.Select(x => x.Item), always: true) &&
        (totals is null || totalsRequest is null || JsonSerializer.Serialize(await api.VatEntryTotals(companyId, totalsRequest)) == JsonSerializer.Serialize(totals));

    private async Task ReadRows(int start)
    {
        reads++;
        var request = Request();
        var key = JsonSerializer.Serialize(request);
        if (key != loadedKey || start != Rows.Count) start = 0;
        Task<VatEntryTableItem[]> Page(int offset, int limit) => api.SearchVatEntries(companyId, request with { Offset = offset, Limit = limit });
        var next = chunks.Accept(await Page(TableChunks.Offset(start), Chunk + 1), start, Rows.Select(x => x.Item), Page);
        var shown = start == 0 ? current?.Item.Id : null;
        if (start == 0)
        {
            Rows.Clear(); current = null;
            totals = await api.VatEntryTotals(companyId, totalsRequest = request);
            // Wszystkie wiersze rejestru w okresie (bez „tylko do pliku JPK” i autofiltru) — do „M z T” na pasku stanu.
            allEntries = request.OnlyJpk || request.Filters is { Length: > 0 }
                ? (await api.VatEntryTotals(companyId, request with { OnlyJpk = false, Filters = null })).Rows : null;
        }
        foreach (var item in next) Rows.Add(new VatEntryTableRowView(item));
        if (shown is { } same) current = Rows.FirstOrDefault(x => x.Item.Id == same);
        hasMore = chunks.More; loadedKey = key;
    }

    private async Task ReadTotals() { totals = await api.VatEntryTotals(companyId, totalsRequest = Request()); Changed(nameof(TotalsText)); }

    // ---- Edycja w komórkach ----
    // ADR-089 §12: kolumny pól własnych z widoku tabeli.
    public Func<string, TableColumn[]>? Own { get; init; }
    private TableColumn[] OwnTable => Own?.Invoke(IsSale ? VatEntryTable.SaleTableId : VatEntryTable.PurchaseTableId) ?? [];
    public string[] EditableColumns => !CanEdit ? [] : ["Period", "Notes", .. VatEntryTable.Fields(IsSale), .. OwnTable.Select(x => x.Id)];

    private readonly CellEdits edits = new(run, report);
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(VatEntryTableRowView row, string column, string? text) => !CanEdit ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        var e = row.Item;
        var before = TableFilters.Canonical(row.Cell(column)) ?? "";
        if ((text ?? "").Trim() == before) return;
        if (OwnColumns.Is(column)) { await WriteOwn(row, column, text); return; }
        var period = e.Period;
        var amounts = e.Amounts.ToList();
        var notes = e.Notes;
        if (column == "Period")
            period = DocumentVatRegisterViewModel.ParsePeriod(text) ?? throw new ArgumentException("Miesiąc: wpisz RRRR-MM, np. 2026-11.");
        else if (column == "Notes") notes = DocumentText.Text(text);
        else
        {
            var value = DocumentText.Decimal(text, column);
            if (amounts.SingleOrDefault(a => a.Field == column)?.Amount == value) return;
            amounts.RemoveAll(a => a.Field == column);
            if (value is { } amount && amount != 0) amounts.Add(new VatRegisterAmountItem(column, amount));
        }
        if (period == e.Period && column == "Period") return;
        if (await DocumentQuestions.Ask(x => api.VatEntryUpdate(companyId, e.Id, new VatEntryUpdateRequest(e.RowVersion, period, e.VatRegisterId, e.SaleDate,
            [.. amounts.OrderBy(a => JpkV7Fields.Order(a.Field))], e.Markers, e.ExportToJpk, e.ExclusionReason, notes, Agreement: x)), Confirm) is not { } saved)
        {
            report(DocumentQuestions.Declined);
            return;
        }
        var manual = false;
        if (saved.Entries.FirstOrDefault(x => x.Id == e.Id) is { } updated)
        {
            manual = updated.ManualChangedAtUtc is not null;
            var item = e with
            {
                Period = updated.Period,
                Amounts = updated.Amounts,
                Notes = updated.Notes,
                ManualChanged = updated.ManualChangedAtUtc is not null,
                RowVersion = updated.RowVersion ?? e.RowVersion,
                TaxTotal = Tax(IsSale, updated.Amounts)
            };
            var index = Rows.IndexOf(row);
            var replaced = new VatEntryTableRowView(item);
            if (index >= 0) TableRows.Replace(Rows, index, replaced);
            if (current == row) Current = replaced;
        }
        else throw new JsonException("Odpowiedź nie zawiera zapisywanego wiersza.");
        Linked?.Refresh();
        try { await ReadTotals(); }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException or ApiException { StatusCode: not (401 or 403) })
        {
            report("Zapisano zmianę wiersza. Nie udało się odświeżyć sum — odśwież tabelę.");
            return;
        }
        report(column == "Period" ? $"Wiersz przeniesiony do miesiąca {VatRegisterText.Period(period)}. Lp. JPK przeliczy się po odświeżeniu."
            : column == "Notes" ? "Zapisano uwagę wiersza."
            : manual ? "Zapisano kwotę wiersza. Wiersz jest oznaczony jako zmieniony ręcznie — dokument jest „do sprawdzenia”." : "Zapisano kwotę wiersza.");
    });

    // Pole własne zapisuje się osobno — wiersz ewidencji i jego wersja się nie zmieniają.
    private async Task WriteOwn(VatEntryTableRowView row, string column, string? text)
    {
        if (OwnTable.FirstOrDefault(x => x.Id == column) is not { } own || await OwnFieldTable.Write(api, companyId, OwnFieldPlaces.VatEntry, row.Item.Id, own, row.Item.OwnValues, text) is not { } values) return;
        var (index, replaced) = (Rows.IndexOf(row), new VatEntryTableRowView(row.Item with { OwnValues = values }));
        if (index >= 0) TableRows.Replace(Rows, index, replaced);
        if (current == row) Current = replaced;
        report("Zapisano pole własne wiersza ewidencji.");
    }

    private static decimal Tax(bool sale, IEnumerable<VatRegisterAmountItem> amounts)
    {
        var list = amounts.ToList();
        decimal Sum(IEnumerable<string> fields) => list.Where(a => fields.Contains(a.Field)).Sum(a => a.Amount);
        return sale ? Sum(JpkV7Fields.SaleTaxPlus) - Sum(JpkV7Fields.SaleTaxMinus) : Sum(JpkV7Fields.PurchaseTax);
    }

    public Task Withdraw() => current is not { } row || !CanEdit ? Task.CompletedTask : run(async () =>
    {
        if (await DocumentQuestions.Ask(x => api.VatEntryWithdraw(companyId, row.Item.Id, row.Item.RowVersion, x), Confirm) is null) { report(DocumentQuestions.Declined); return; }
        report($"Wiersz dokumentu {row.Item.DocumentNumber} wycofano z ewidencji. Dokument zostaje; zmiana jest w historii.");
        await ReadRows(0);
        ChangedAll();
        Loaded();
    });

    // ---- Lista pomocnicza i „Do ewidencji” dla wielu dokumentów ----
    public Task LoadPending() => run(ReadPending);
    private async Task ReadPending()
    {
        reads++;
        var value = Period.Value;
        pendingAll = [.. (await api.VatPending(companyId, new(Side(register), value.From, value.To))).Select(x => Wrap(x, null))];
        currentPending = pendingAll.FirstOrDefault(x => x.Item.DocumentId == currentPending?.Item.DocumentId);
        await ArrangePending();
        Loaded();
    }

    private VatPendingRow Wrap(VatPendingDocument item, string? result)
    {
        var row = new VatPendingRow(item) { Result = result };
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(VatPendingRow.Selected)) { Changed(nameof(CanRegisterSelected)); Changed(nameof(CountText)); } };
        return row;
    }

    public Task ArrangePending()
    {
        PendingRows = LocalTable.Apply(pendingAll, TableCatalog.VatPendingDocuments, sort?.Invoke(PendingTableId) ?? [], filters?.Invoke(PendingTableId) ?? [],
            (row, column) => row.Cell(column));
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse PendingColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(pendingAll, TableCatalog.VatPendingDocuments, column, others, search, (row, id) => row.Cell(id));

    public void SelectAllPending(bool value)
    {
        foreach (var row in PendingRows) row.Selected = value;
        ChangedAll();
    }

    // Propozycja programu dla każdego zaznaczonego dokumentu (rejestr z rodzaju dokumentu, miesiąc podpowiedziany) —
    // zapis tylko po tej stronie listy. Pomijany jest tylko dokument bez wierszy albo z uwagą wymagającą decyzji
    // (VatEntryProposal.Blocking); uwagi informacyjne (np. miesiąc według zasad ogólnych) trafiają do kolumny „Stan”.
    public Task RegisterSelected() => !CanRegisterSelected ? Task.CompletedTask : run(async () =>
    {
        var side = Side(register);
        var selected = pendingAll.Where(x => x.Selected).ToList();
        var confirm = DocumentQuestions.Once(Confirm);
        await Batch("Do ewidencji", selected, async (row, writing) =>
        {
            var proposal = await api.VatEntryPropose(companyId, row.Item.DocumentId, new VatEntryProposalRequest());
            var entries = proposal.Entries.Where(x => x.Register == side).ToArray();
            if (entries.Length == 0)
            {
                row.Result = row.Item.State == VatCoverageStates.Unknown
                    ? "pominięty — dokument jest już w ewidencji (wiersze z importu JPK); jeśli to cały dokument, użyj „Rozpatrzono w całości”"
                    : "pominięty — program nie ma czego wpisać: " + string.Join(" ", proposal.Warnings);
                return false;
            }
            var blocking = proposal.Blocking ?? proposal.Warnings;
            if (blocking.Length > 0) { row.Result = "pominięty — wymaga decyzji: " + string.Join(" ", blocking); return false; }
            writing();
            if (!await SaveEntries(row.Item.DocumentId, proposal, entries, confirm)) { row.Result = NotAgreed; return false; }
            row.Result = $"zapisano ({entries.Length} {(entries.Length == 1 ? "wiersz" : "wierszy")})" +
                (proposal.Warnings.Length > 0 ? "; uwagi: " + string.Join(" ", proposal.Warnings) : "");
            return true;
        });
        await ShowResults();
    });

    // „Rozpatrzono w całości” dla zaznaczonych dokumentów po stronie listy — ta sama decyzja co w zakładce dokumentu.
    public Task ReviewSelected() => !CanRegisterSelected ? Task.CompletedTask : run(async () =>
    {
        var side = Side(register);
        var selected = pendingAll.Where(x => x.Selected).ToList();
        await Batch("Rozpatrzono w całości", selected, async (row, writing) =>
        {
            writing();
            await api.VatCoverageReview(companyId, row.Item.DocumentId, side, new VatCoverageRequest("Rozpatrzono zbiorczo (ekran Rejestry VAT)."));
            row.Result = "rozpatrzono w całości";
            return true;
        });
        await ShowResults();
    });

    // Nowe obiekty wierszy — komórka „Stan” pokazuje wynik (tabela przebudowuje wiersz po zmianie wartości).
    private Task ShowResults()
    {
        pendingAll = [.. pendingAll.Select(x => { var row = Wrap(x.Item, x.Result); row.Selected = x.Selected; return row; })];
        currentPending = pendingAll.FirstOrDefault(x => x.Item.DocumentId == currentPending?.Item.DocumentId);
        ArrangePending();
        Loaded();
        return Task.CompletedTask;
    }

    // ---- §7.11: złe długi — podpowiedzi według 90. dnia od terminu płatności ----
    public VatBadDebtRow[] BadDebtRows { get; private set; } = [];
    private VatBadDebtRow? currentBadDebt;
    public VatBadDebtRow? CurrentBadDebt
    {
        get => currentBadDebt;
        set
        {
            if (value is null && BadDebtRows.Contains(currentBadDebt)) { Changed(); return; }
            if (Held(value?.Item.DocumentId, () => CurrentBadDebt = BadDebtRows.FirstOrDefault(x => (x.Item.DocumentId, x.Item.DueDate) == (value!.Item.DocumentId, value.Item.DueDate)))) return;
            currentBadDebt = value; Changed(); Changed(nameof(CanOpenDocument)); Follow();
        }
    }
    public bool CanApplyBadDebts => CanEdit && badDebtAll.Any(x => x.Selected);
    public string BadDebtActionText => IsSale ? "Ulga na złe długi (zaznaczone)" : "Korekta niezapłaconych zakupów (zaznaczone)";
    public string BadDebtStatus => badDebtAll.Length == 0
        ? $"Brak faktur ({(IsSale ? "sprzedaż" : "zakup")}), których 90. dzień od terminu płatności przypada w: {Period.Label}."
        : "Zaznacz tylko niezapłacone faktury — program nie wie o zapłatach.";

    public Task LoadBadDebts() => run(ReadBadDebts);
    private async Task ReadBadDebts()
    {
        reads++;
        var value = Period.Value;
        badDebtAll = [.. (await api.VatBadDebtCandidates(companyId, new(Side(register), value.From, value.To))).Select(x => WrapBadDebt(x, null))];
        currentBadDebt = SameBadDebt();
        await ArrangeBadDebts();
        Loaded();
    }

    private VatBadDebtRow WrapBadDebt(VatBadDebtCandidate item, string? result)
    {
        var row = new VatBadDebtRow(item) { Result = result };
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(VatBadDebtRow.Selected)) { Changed(nameof(CanApplyBadDebts)); Changed(nameof(CountText)); } };
        return row;
    }

    public Task ArrangeBadDebts()
    {
        BadDebtRows = LocalTable.Apply(badDebtAll, TableCatalog.VatBadDebtCandidates, sort?.Invoke(BadDebtTableId) ?? [], filters?.Invoke(BadDebtTableId) ?? [],
            (row, column) => row.Cell(column));
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse BadDebtColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(badDebtAll, TableCatalog.VatBadDebtCandidates, column, others, search, (row, id) => row.Cell(id));

    public void SelectAllBadDebts(bool value)
    {
        foreach (var row in BadDebtRows) row.Selected = value;
        ChangedAll();
    }

    // Dla każdej zaznaczonej faktury (rata — jej termin) propozycja programu i zapis bez zmian: miesiąc 90. dnia, cała kwota.
    // Pomijane są tylko propozycje z uwagą wymagającą decyzji (np. 90. dzień jeszcze nie minął, 3 lata od wystawienia).
    public Task ApplyBadDebts() => !CanApplyBadDebts ? Task.CompletedTask : run(async () =>
    {
        var kind = IsSale ? VatEntryEventKinds.BadDebt : VatEntryEventKinds.DebtorCorr;
        var selected = badDebtAll.Where(x => x.Selected).ToList();
        var confirm = DocumentQuestions.Once(Confirm);
        await Batch("Korekty złych długów", selected, async (row, writing) =>
        {
            var proposal = await api.VatBadDebtPropose(companyId, row.Item.DocumentId, new VatBadDebtRequest(kind, null, row.Item.DueDate, null, null, null));
            if (proposal.Entries.Length == 0 || (proposal.Blocking?.Length ?? 0) > 0)
            {
                row.Result = "pominięty — " + string.Join(" ", proposal.Blocking is { Length: > 0 } b ? b : proposal.Warnings);
                return false;
            }
            writing();
            if (!await SaveEntries(row.Item.DocumentId, proposal, proposal.Entries, confirm)) { row.Result = NotAgreed; return false; }
            var entry = proposal.Entries[0];
            row.Result = $"zapisano w miesiącu {VatRegisterText.Period(entry.Period)}: " + string.Join(", ", entry.Amounts.Select(a => $"{VatEntryTable.Label(a.Field)} {DocumentText.Amount(a.Amount)}"));
            return true;
        });
        badDebtAll = [.. badDebtAll.Select(x => { var row = WrapBadDebt(x.Item, x.Result); row.Selected = x.Selected; return row; })];
        currentBadDebt = SameBadDebt();
        await ArrangeBadDebts();
        Loaded();
    });
    private VatBadDebtRow? SameBadDebt() => badDebtAll.FirstOrDefault(x => (x.Item.DocumentId, x.Item.DueDate) == (currentBadDebt?.Item.DocumentId, currentBadDebt?.Item.DueDate));

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);

    private const string NotAgreed = "pominięty — ewidencja tego miesiąca jest wysłana, a zmiany nie zatwierdzono";

    private async Task<bool> SaveEntries(int documentId, VatEntryProposal proposal, VatEntryDraft[] entries, Func<string, Task<bool>>? confirm)
    {
        var operation = Guid.NewGuid();
        return await DocumentQuestions.Ask(x => api.VatEntrySave(companyId, documentId,
            new VatEntrySaveRequest(operation, proposal.DocumentRowVersion, entries, proposal.RegisterState, x)), confirm) is not null;
    }

    private async Task Batch<T>(string title, List<T> selected, Func<T, Action, Task<bool>> apply) where T : IVatBatchRow
    {
        int saved = 0, skipped = 0, errors = 0, unknown = 0, done = 0;
        ApiException? access = null;
        foreach (var row in selected)
        {
            if (++done % 20 == 0) report($"{title} — {done} z {selected.Count}…");
            var writing = false;
            try
            {
                if (!await apply(row, () => writing = true)) { skipped++; continue; }
                row.Selected = false;
                saved++;
            }
            catch (ApiException ex) when (ex.StatusCode is >= 400 and < 500 and not 408)
            {
                errors++;
                row.Result = "błąd — " + ex.Message;
                if (ex.StatusCode is 401 or 403) { access = ex; break; }
            }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or ApiException or TimeoutException)
            {
                if (writing)
                {
                    unknown++;
                    row.Selected = false;
                    row.Result = "wynik nieustalony — sprawdź ewidencję przed ponowieniem";
                }
                else
                {
                    errors++;
                    row.Result = "błąd pobierania propozycji — nie rozpoczęto zapisu";
                }
                break;
            }
        }
        foreach (var row in selected.Skip(done)) row.Result = "niewykonane";
        var summary = $"{title} — zapisano {saved}, pominięto {skipped}, błędy {errors}, wynik nieustalony {unknown}, niewykonane {selected.Count - done}.";
        if (access is not null) throw new ApiException(access.StatusCode, $"{summary} {access.Message}") { Code = access.Code };
        report(summary);
    }
}
