using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §5: wiersz tabeli księgi (TableCatalog.KpirEntries). Sumy „razem” liczy program (KpirEntryDraft).
public sealed record KpirEntryRow(KpirEntryItem Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Lp" => Item.Lp == 0 ? null : Item.Lp,
        "Period" => ClosedPeriodAreas.Month(Item.Entry.Period),
        "EventDate" => Item.Entry.EventDate,
        "KsefNumber" => Item.Entry.KsefNumber,
        "ProofNumber" => Item.Entry.ProofNumber,
        "CounterpartyTaxId" => Item.Entry.CounterpartyTaxId,
        "CounterpartyName" => Item.Entry.CounterpartyName,
        "CounterpartyAddress" => Item.Entry.CounterpartyAddress,
        "Description" => Item.Entry.Description,
        "TotalRevenue" => Item.Entry.TotalRevenue,
        "TotalExpenses" => Item.Entry.TotalExpenses,
        "FreeText" => Item.Entry.FreeText,
        "ResearchDescription" => Item.Entry.ResearchDescription,
        "Notes" => Item.Entry.Notes,
        "EntryKind" => KpirEntryKinds.Label(Item.Entry.EntryKind),
        "DocumentKind" => Item.DocumentKind,
        _ when KpirViewModel.AmountColumns.TryGetValue(column, out var field) => Item.Entry.Amount(field),
        _ => null
    };

    public override string ToString() => $"Lp. {Item.Lp} ({Item.Entry.ProofNumber ?? "bez numeru"})";
}

// ADR-082 §5: dokument zakresu miesięcy bez wpisu w księdze; zaznaczenie do wpisu zbiorczego i wynik „Do księgi”.
public sealed class KpirPendingRow(KpirPendingDocument item) : EditorRow, ITableRowValues
{
    private bool selected;
    private string? result;
    public KpirPendingDocument Item { get; } = item;
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public string Name => Item.Number ?? $"dokument {Item.DocumentId}";
    public string? Result { get => result; set => Set(ref result, value); }

    public object? Cell(string column) => column switch
    {
        "KindSymbol" => Item.KindSymbol,
        "Number" => Item.Number,
        "IssueDate" => Item.IssueDate,
        "Date" => Item.Date,
        "Direction" => Item.Direction switch { "Sale" => "Sprzedaż", "Purchase" => "Zakup", "Internal" => "Wewnętrzny", _ => Item.Direction },
        "CounterpartyName" => Item.CounterpartyName,
        "NetAmount" => Item.NetAmount,
        "GrossAmount" => Item.GrossAmount,
        "State" => result,
        _ => null
    };
}

// ADR-082 §5: DOKUMENTY → Księga przychodów i rozchodów. Widok „Księga” (wpisy zakresu miesięcy, sumy, edycja w komórkach)
// i „Dokumenty do ujęcia” (wpis zbiorczy zaznaczonych). Odczyt ViewDocuments, zmiany EditDocuments; zamknięty okres PIT
// i formę opodatkowania bez księgi sprawdza serwer.
public sealed class KpirViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "KpirEntries";
    public const string PendingTableId = "KpirPendingDocuments";
    public static readonly TextChoice[] Views = [new("Entries", "Księga"), new("Pending", "Dokumenty do ujęcia")];
    private static readonly string[] DateFormats = ["yyyy-MM-dd", "dd.MM.yyyy", "d.M.yyyy", "dd-MM-yyyy"];

    // Kolumny kwot → pole wpisu księgi.
    public static readonly IReadOnlyDictionary<string, string> AmountColumns = new Dictionary<string, string>
    {
        ["SalesRevenue"] = IncomeTaxRules.SalesRevenue,
        ["OtherRevenue"] = IncomeTaxRules.OtherRevenue,
        ["PurchaseGoods"] = IncomeTaxRules.PurchaseGoods,
        ["IncidentalCosts"] = IncomeTaxRules.IncidentalCosts,
        ["Salaries"] = IncomeTaxRules.Salaries,
        ["OtherExpenses"] = IncomeTaxRules.OtherExpenses,
        ["FreeAmount"] = IncomeTaxRules.FreeColumn,
        ["ResearchAmount"] = IncomeTaxRules.Research
    };

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly CellEdits edits;
    private KpirEntryRow[] all = [];
    private KpirEntryRow[] rows = [];
    private KpirPendingRow[] pendingAll = [];
    private KpirPendingRow[] pendingRows = [];
    private KpirEntryRow? current;
    private KpirPendingRow? currentPending;
    private KpirMonthResponse? month;
    private TextChoice view = Views[0];
    public event PropertyChangedEventHandler? PropertyChanged;

    public KpirViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, DateOnly? today = null)
    {
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report);
        Period = new TablePeriodState([TablePeriods.KpirPeriod], TablePeriods.KpirPeriod, Reload, _ => { },
            (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
    }

    public bool CanEdit => canEdit;
    public TablePeriodState Period { get; }
    public TextChoice View { get => view; set { if (value is null || value.Code == view.Code) return; view = value; ChangedAll(); _ = Reload(); } }
    public bool ShowEntries => view.Code == "Entries";
    public bool ShowPending => !ShowEntries;
    public string CurrentTableId => ShowEntries ? TableId : PendingTableId;

    public KpirEntryRow[] Rows => rows;
    public KpirPendingRow[] PendingRows => pendingRows;
    public KpirEntryRow? Current { get => current; set { current = value; ChangedAll(); } }
    public KpirPendingRow? CurrentPending { get => currentPending; set { currentPending = value; ChangedAll(); } }
    public bool CanWithdraw => canEdit && ShowEntries && current is not null;
    public bool CanBook => canEdit && ShowPending && pendingAll.Any(x => x.Selected);
    public int? DocumentToOpen => ShowEntries ? current?.Item.DocumentId : currentPending?.Item.DocumentId;
    public bool CanOpenDocument => DocumentToOpen is not null;
    public string[] EditableColumns => !canEdit ? [] :
        ["Period", "EventDate", "ProofNumber", "CounterpartyTaxId", "CounterpartyName", "CounterpartyAddress", "Description", "FreeText",
         "ResearchDescription", "Notes", .. AmountColumns.Keys];

    public string ListStatus => all.Length == 0 ? $"Brak wpisów w księdze ({Period.Label})." : "";
    public string PendingStatus => pendingAll.Length == 0 ? $"Wszystkie dokumenty ({Period.Label}) są w księdze albo nie mają pozycji z kolumną księgi." : "";
    public string? Notice => month?.Notice;
    public bool HasNotice => ShowEntries && !string.IsNullOrEmpty(month?.Notice);
    public string TotalsText => month is not { } m || !ShowEntries ? "" : Totals(Period.From == Period.To ? "Miesiąc" : "Okres", m.Month)
        + Environment.NewLine + Totals($"Od początku roku do {ClosedPeriodAreas.Month(Period.To)}", m.YearToDate);

    public string CountText => ShowPending
        ? TableCounts.Text("Dokumenty do ujęcia", TableCounts.Local(pendingRows.Length, pendingAll.Length), 0, false)
            + (pendingAll.Count(x => x.Selected) is var n && n > 0 ? $" · zaznaczone: {n}" : "")
        : TableCounts.Text("Wpisy", TableCounts.Local(rows.Length, all.Length), 0, false);
    public string CountHint => ShowPending
        ? TableCounts.Hint("Dokumenty do ujęcia w księdze", $"w okresie {Period.Label}", "autofiltr", TableCounts.Local(pendingRows.Length, pendingAll.Length), false)
        : TableCounts.Hint("Wpisy księgi", $"w okresie {Period.Label}", "autofiltr", TableCounts.Local(rows.Length, all.Length), false);

    private static string Totals(string label, KpirTotals t) =>
        $"{label}: przychód {DocumentText.Amount(t.TotalRevenue)} zł (sprzedaż {DocumentText.Amount(t.SalesRevenue)}, pozostałe {DocumentText.Amount(t.OtherRevenue)})"
        + $" · zakup towarów {DocumentText.Amount(t.PurchaseGoods)} · koszty uboczne {DocumentText.Amount(t.IncidentalCosts)}"
        + $" · wydatki {DocumentText.Amount(t.TotalExpenses)} zł (wynagrodzenia {DocumentText.Amount(t.Salaries)}, pozostałe {DocumentText.Amount(t.OtherExpenses)})"
        + (t.FreeAmount != 0 ? $" · kolumna wolna {DocumentText.Amount(t.FreeAmount)}" : "")
        + (t.ResearchAmount != 0 ? $" · B+R {DocumentText.Amount(t.ResearchAmount)}" : "");

    public Task Load() => Reload();
    public Task Refresh() => Reload();

    private Task Reload() => run(Read);

    private async Task Read()
    {
        if (ShowEntries) Accept(await api.KpirMonth(companyId, Period.From, Period.To));
        else AcceptPending(await api.KpirPending(companyId, Period.From, Period.To), new Dictionary<int, string>());
    }

    private void Accept(KpirMonthResponse response)
    {
        var id = current?.Item.Id;
        month = response;
        all = [.. response.Entries.Select(x => new KpirEntryRow(x))];
        Arrange(id);
    }

    private void Arrange(int? id)
    {
        rows = LocalTable.Apply(all, TableCatalog.KpirEntries, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = all.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
    }

    public Task Arrange()
    {
        Arrange(current?.Item.Id);
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.KpirEntries, column, others, search, (row, id) => row.Cell(id));

    private void AcceptPending(IEnumerable<KpirPendingDocument> items, IReadOnlyDictionary<int, string> results)
    {
        var id = currentPending?.Item.DocumentId;
        pendingAll = [.. items.Select(x => Wrap(x, results.GetValueOrDefault(x.DocumentId)))];
        currentPending = pendingAll.FirstOrDefault(x => x.Item.DocumentId == id);
        ArrangePendingRows();
    }

    private KpirPendingRow Wrap(KpirPendingDocument item, string? result)
    {
        var row = new KpirPendingRow(item) { Result = result };
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(KpirPendingRow.Selected)) { Changed(nameof(CanBook)); Changed(nameof(CountText)); } };
        return row;
    }

    private void ArrangePendingRows()
    {
        pendingRows = LocalTable.Apply(pendingAll, TableCatalog.KpirPendingDocuments, sort?.Invoke(PendingTableId) ?? [], filters?.Invoke(PendingTableId) ?? [],
            (row, column) => row.Cell(column));
        ChangedAll();
    }

    public Task ArrangePending()
    {
        ArrangePendingRows();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse PendingColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(pendingAll, TableCatalog.KpirPendingDocuments, column, others, search, (row, id) => row.Cell(id));

    public void SelectAllPending(bool value)
    {
        foreach (var row in pendingRows) row.Selected = value;
        ChangedAll();
    }

    // „Do księgi” zaznaczonych dokumentów: serwer zapisuje propozycję programu dla każdego dokumentu osobno, a dokument
    // z uwagą wymagającą decyzji (brak kategorii, waluta, brak ewidencji VAT…) pomija z powodem — widać go w kolumnie „Stan”.
    public Task BookSelected() => !CanBook ? Task.CompletedTask : run(async () =>
    {
        var chosen = pendingAll.Where(x => x.Selected).Select(x => x.Item.DocumentId).ToArray();
        var saved = 0;
        var results = new Dictionary<int, string>();
        foreach (var part in chosen.Chunk(KpirBatchLimit))
        {
            var response = await api.KpirBatch(companyId, new KpirBatchRequest(part));
            saved += response.Saved;
            foreach (var skipped in response.Skipped) results[skipped.DocumentId] = "pominięty — " + skipped.Reason;
        }
        AcceptPending(await api.KpirPending(companyId, Period.From, Period.To), results);
        report(results.Count == 0 ? $"Do księgi: zapisano {saved} dok."
            : $"Do księgi: zapisano {saved} dok., pominięto {results.Count} — powód w kolumnie „Stan”.");
    });

    public const int KpirBatchLimit = 500;

    public Task Withdraw() => !CanWithdraw || current is not { } row ? Task.CompletedTask : run(async () =>
    {
        await api.WithdrawKpirEntry(companyId, row.Item.Id, row.Item.RowVersion);
        current = null;
        Accept(await api.KpirMonth(companyId, Period.From, Period.To));
        report($"Wycofano z księgi: {row}. Dokument zostaje.");
    });

    // Edycja w komórce: zapis całego wpisu z jednym zmienionym polem i wersją wiersza; konflikt — odświeżenie i komunikat.
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(KpirEntryRow row, string column, string? text) => !canEdit || !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        var before = TableFilters.Canonical(row.Cell(column)) ?? "";
        if ((text ?? "").Trim() == before) return;
        var entry = Changed(row.Item.Entry, column, text);
        try { await api.UpdateKpirEntry(companyId, row.Item.Id, new KpirUpdateRequest(row.Item.RowVersion, entry)); }
        catch (ApiException error) when (error.Code == "kpir_entry_conflict")
        {
            await Read();
            throw;
        }
        // Lp. i sumy zależą od całej księgi — odczyt zakresu od nowa.
        Accept(await api.KpirMonth(companyId, Period.From, Period.To));
        report(column == "Period" && !all.Any(x => x.Item.Id == row.Item.Id)
            ? $"Wpis przeniesiony do miesiąca {ClosedPeriodAreas.Month(entry.Period)}." : "Zapisano zmianę wpisu księgi.");
    });

    public static KpirEntryDraft Changed(KpirEntryDraft entry, string column, string? text)
    {
        var value = DocumentText.Text(text);
        if (AmountColumns.TryGetValue(column, out var field)) return entry.WithAmount(field, DocumentText.Decimal(value, "Kwota"));
        return column switch
        {
            "Period" => entry with { Period = CompanyTaxSettingsViewModel.ParseMonth(value) ?? throw new ArgumentException("Miesiąc księgi: wpisz miesiąc, np. 11.2026.") },
            "EventDate" => entry with { EventDate = ParseDate(value) ?? throw new ArgumentException("Data zdarzenia: wpisz datę dd.mm.rrrr.") },
            "ProofNumber" => entry with { ProofNumber = value },
            "CounterpartyTaxId" => entry with { CounterpartyTaxId = value },
            "CounterpartyName" => entry with { CounterpartyName = value },
            "CounterpartyAddress" => entry with { CounterpartyAddress = value },
            "Description" => entry with { Description = value },
            "FreeText" => entry with { FreeText = value },
            "ResearchDescription" => entry with { ResearchDescription = value },
            "Notes" => entry with { Notes = value },
            _ => throw new ArgumentException("Tej kolumny nie można zmienić.")
        };
    }

    public static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact((text ?? "").Trim(), DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() => Changed(string.Empty);
}
