using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §5: wiersz tabeli księgi (TableCatalog.KpirEntries). Sumy „razem” liczy program (KpirEntryDraft).
public sealed record KpirEntryRow(KpirEntryItem Item, OwnValue[]? Own = null) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Lp" => Item.Lp == 0 ? null : Item.Lp,
        "Period" => ClosedPeriodAreas.Month(Item.Entry.Period),
        "EventDate" => Item.Entry.EventDate,
        "KsefNumber" => Item.Entry.KsefNumber,
        "ProofNumber" => Item.Entry.ProofNumber,
        "CounterpartyCountryCode" => Item.Entry.CounterpartyCountryCode,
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
        _ when OwnColumns.Is(column) => OwnColumns.Cell(Own, column),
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
    public const string InventoriesTableId = "KpirInventories";
    public static readonly TextChoice[] Views = [new("Entries", "Księga"), new("Pending", "Dokumenty do ujęcia"), new("Inventories", "Spisy z natury")];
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
    private readonly OwnFieldTable own; // ADR-089: pola własne wpisów księgi
    private readonly OwnFieldTable ownInventory; // i spisów z natury
    private KpirEntryRow[] all = [];
    private KpirEntryRow[] rows = [];
    private KpirPendingRow[] pendingAll = [];
    private KpirPendingRow[] pendingRows = [];
    private KpirEntryRow? current;
    private KpirPendingRow? currentPending;
    private KpirMonthResponse? month;
    private TextChoice view = Views[0];
    // ADR-082 §8: spisy z natury lat okresu, formularz otwartego spisu i spisy roku do podsumowania księgi.
    private KpirInventoryRow[] inventoryAll = [];
    private KpirInventoryRow[] inventoryRows = [];
    private KpirInventoryRow? currentInventory;
    private KpirInventoryEditor? inventory;
    private KpirInventorySummary[] yearInventories = [];
    private bool deleteArmed;
    public event PropertyChangedEventHandler? PropertyChanged;

    public KpirViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, DateOnly? today = null)
    {
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report);
        own = new(api, companyId, OwnFieldPlaces.Kpir);
        ownInventory = new(api, companyId, OwnFieldPlaces.Inventory);
        Period = new TablePeriodState([TablePeriods.KpirPeriod], TablePeriods.KpirPeriod, Reload, _ => { },
            (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
    }

    public bool CanEdit => canEdit;
    public TablePeriodState Period { get; }
    public TextChoice View { get => view; set { if (value is null || value.Code == view.Code) return; view = value; ChangedAll(); _ = Reload(); } }
    public bool ShowEntries => view.Code == "Entries";
    public bool ShowPending => view.Code == "Pending";
    public bool IsInventoryView => view.Code == "Inventories";
    public bool ShowInventories => IsInventoryView && inventory is null;
    public bool ShowInventoryEditor => IsInventoryView && inventory is not null;
    public string CurrentTableId => view.Code switch
    {
        "Pending" => PendingTableId,
        "Inventories" => inventory is null ? InventoriesTableId : KpirInventoryEditor.ItemsTableId,
        _ => TableId
    };

    public KpirEntryRow[] Rows => rows;
    public KpirPendingRow[] PendingRows => pendingRows;
    // Lista po wymianie wierszy czyści swoje zaznaczenie — wiersz nadal widoczny zostaje wskazany.
    // Zaznaczenie zmienia tylko szczegóły i kolumnę operacji (WatchScreen) — nie odświeża całego ekranu (ADR-109).
    public KpirEntryRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } if (Held(value?.Item.DocumentId, () => Current = rows.FirstOrDefault(x => x.Item.Id == value!.Item.Id))) return; current = value; Changed(); Follow(); } }
    // Wpis wskazany na innym ekranie (uwaga do pliku JPK, ADR-088).
    public void ShowEntry(int id)
    {
        if (rows.FirstOrDefault(x => x.Item.Id == id) is { } row) Current = row;
        else report("Nie widać tego wpisu — sprawdź miesiące i autofiltr tabeli.");
    }
    public KpirPendingRow? CurrentPending { get => currentPending; set { if (value is null && pendingRows.Contains(currentPending)) { Changed(); return; } if (Held(value?.Item.DocumentId, () => CurrentPending = pendingRows.FirstOrDefault(x => x.Item.DocumentId == value!.Item.DocumentId))) return; currentPending = value; Changed(); Follow(); } }
    public bool CanWithdraw => canEdit && ShowEntries && current is not null;
    public bool CanBook => canEdit && ShowPending && pendingAll.Any(x => x.Selected);
    public int? DocumentToOpen => ShowEntries ? current?.Item.DocumentId : currentPending?.Item.DocumentId;
    // ADR-092 §11.28: „Poprzedni / Następny dokument” w formularzu otwartym z tego widoku.
    public DocumentListSource DocumentList => ShowEntries
        ? new(() => rows.Select(x => (int?)x.Item.DocumentId), id => { if (current?.Item.DocumentId != id && rows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) Current = row; })
        : new(() => pendingRows.Select(x => (int?)x.Item.DocumentId), id => { if (currentPending?.Item.DocumentId != id && pendingRows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) CurrentPending = row; });
    // Spisy z natury nie mają dokumentów — lista zajmuje cały ekran.
    public bool ShowsDetails => !IsInventoryView;

    // ADR-092 krok 6: pod listą dokument zaznaczonego wiersza.
    public LinkedDocumentViewModel? Linked { get; init; }
    private void Follow() => Linked?.Follow(ShowEntries ? current : ShowPending ? currentPending : null, DocumentToOpen, $"{view.Code}|{Period.Value}");
    private bool Held(int? documentId, Action again, [CallerMemberName] string? name = null)
    {
        if (documentId is null || Linked?.Holds(documentId, again) != true) return false;
        _ = LinkedDocumentViewModel.Later(() => Changed(name));
        return true;
    }

    // Liczby przy miesiącach: dokumenty do ujęcia.
    private MonthCounter? months;
    private MonthCounter Months => months ??= new(() => Period, (from, to) => api.KpirPendingMonths(companyId, from, to), () => Changed(nameof(MonthCounts)));
    public DocumentMonthCount[] MonthCounts => Months.Items;
    public Task MonthCounting => Months.Counting;
    public bool CanOpenDocument => DocumentToOpen is not null;
    public string[] EditableColumns => !canEdit ? [] :
        ["Period", "EventDate", "ProofNumber", "CounterpartyCountryCode", "CounterpartyTaxId", "CounterpartyName", "CounterpartyAddress", "Description", "FreeText",
         "ResearchDescription", "Notes", .. AmountColumns.Keys, .. own.Columns];
    private TableDefinition Table => own.With(TableCatalog.KpirEntries);

    public string ListStatus => ShowEntries && all.Length == 0 ? $"Brak wpisów w księdze ({Period.Label})." : "";
    public string InventoryStatus => inventoryAll.Length == 0
        ? $"Brak spisów z natury w latach okresu ({Period.Label}). Spis sporządza się m.in. na 1 stycznia, na koniec roku podatkowego, na dzień rozpoczęcia i likwidacji działalności."
        : InventoryYears();
    public string PendingStatus => pendingAll.Length == 0 ? $"Wszystkie dokumenty ({Period.Label}) są w księdze albo nie mają pozycji z kolumną księgi." : "";
    public string? Notice => month?.Notice;
    public bool HasNotice => ShowEntries && !string.IsNullOrEmpty(month?.Notice);
    // ADR-082 §11: sumy okresu i od początku roku — wprost z odpowiedzi serwera (KpirTotals), program po tej stronie niczego nie dodaje.
    private AmountTable? totals;
    public AmountTable? Totals => ShowEntries ? totals : null;
    public string TotalsInventory => ShowEntries && month is not null ? InventoryLine(Period.To / 100) : "";

    // Spis z natury na początek i koniec roku (§20 ust. 2: na początek — spis na 1 stycznia albo na 31 grudnia roku poprzedniego).
    private string InventoryLine(int year)
    {
        if (yearInventories.Length == 0) return "";
        var opening = KpirInventoryRules.Opening(year, yearInventories);
        var closing = KpirInventoryRules.Closing(year, yearInventories);
        return $"Spis z natury {year}: na początek roku " + (opening is { } o ? $"{DocumentText.Amount(o.Total)} zł ({DocumentText.Date(o.Date, "")})" : "brak")
            + " · na koniec roku " + (closing is { } c ? $"{DocumentText.Amount(c.Total)} zł" : "brak");
    }

    private string InventoryYears()
    {
        var all = inventoryAll.Select(x => x.Item).ToList();
        return string.Join(" · ", Enumerable.Range(Period.From / 100, Period.To / 100 - Period.From / 100 + 1).Select(year =>
        {
            var opening = KpirInventoryRules.Opening(year, all);
            var closing = KpirInventoryRules.Closing(year, all);
            return $"{year}: na początek roku " + (opening is { } o ? DocumentText.Amount(o.Total) + " zł" : "brak") + ", na koniec roku " + (closing is { } c ? DocumentText.Amount(c.Total) + " zł" : "brak");
        }));
    }

    public string CountText => view.Code switch
    {
        "Pending" => TableCounts.Text("Dokumenty do ujęcia", TableCounts.Local(pendingRows.Length, pendingAll.Length), 0, false)
            + (pendingAll.Count(x => x.Selected) is var n && n > 0 ? $" · zaznaczone: {n}" : ""),
        "Inventories" when inventory is { } e => TableCounts.Text("Pozycje spisu", TableCounts.Local(e.ItemRows.Length, e.ItemCount), 0, false),
        "Inventories" => TableCounts.Text("Spisy z natury", TableCounts.Local(inventoryRows.Length, inventoryAll.Length), 0, false),
        _ => TableCounts.Text("Wpisy", TableCounts.Local(rows.Length, all.Length), 0, false)
    };
    public string CountHint => view.Code switch
    {
        "Pending" => TableCounts.Hint("Dokumenty do ujęcia w księdze", $"w okresie {Period.Label}", "autofiltr", TableCounts.Local(pendingRows.Length, pendingAll.Length), false),
        "Inventories" when inventory is { } e => TableCounts.Hint("Pozycje spisu z natury", "w otwartym spisie", "autofiltr", TableCounts.Local(e.ItemRows.Length, e.ItemCount), false),
        "Inventories" => TableCounts.Hint("Spisy z natury", $"w latach okresu {Period.Label}", "autofiltr", TableCounts.Local(inventoryRows.Length, inventoryAll.Length), false),
        _ => TableCounts.Hint("Wpisy księgi", $"w okresie {Period.Label}", "autofiltr", TableCounts.Local(rows.Length, all.Length), false)
    };

    // Grupy jak we wzorze księgi. Kolumna wolna i B+R są tylko wtedy, gdy mają kwotę. Numer kolumny księgi podaje dymek, ten sam co w nagłówku tabeli.
    public static AmountTable TotalsOf(KpirMonthResponse response)
    {
        KpirTotals[] sums = [response.Month, response.YearToDate];
        AmountColumn Column(string label, string id, Func<KpirTotals, decimal> amount, bool isTotal = false)
        {
            var column = TableCatalog.KpirEntries.Columns.Single(x => x.Id == id);
            return new(label, (column.Label == label ? "" : column.Label + ". ") + column.Hint, [.. sums.Select(amount)], isTotal, column.Label);
        }
        AmountColumn[] rare = [Column("Kolumna wolna", "FreeAmount", x => x.FreeAmount), Column("Koszty B+R", "ResearchAmount", x => x.ResearchAmount)];
        AmountColumn[][] groups =
        [
            [Column("Sprzedaż", "SalesRevenue", x => x.SalesRevenue), Column("Pozostałe", "OtherRevenue", x => x.OtherRevenue), Column("Razem przychód", "TotalRevenue", x => x.TotalRevenue, true)],
            [Column("Zakup towarów", "PurchaseGoods", x => x.PurchaseGoods), Column("Koszty uboczne", "IncidentalCosts", x => x.IncidentalCosts)],
            [Column("Wynagrodzenia", "Salaries", x => x.Salaries), Column("Pozostałe", "OtherExpenses", x => x.OtherExpenses), Column("Razem wydatki", "TotalExpenses", x => x.TotalExpenses, true)],
            [.. rare.Where(x => x.Values.Any(v => v != 0))]
        ];
        return new([TablePeriods.ShortLabel(response.Period, response.To ?? response.Period), "Od początku roku"], [.. groups.Where(x => x.Length > 0)],
            $"Sumy wszystkich wpisów (bez autofiltru): wybranego okresu i od początku roku do {ClosedPeriodAreas.Month(response.To ?? response.Period)}.");
    }

    public Task Load() => Reload();
    public Task Refresh() => Reload();

    // Okno zamknięte albo z inną firmą — czekający odczyt listy przestaje czekać (LatestRead).
    public Func<bool>? Abandoned { get; init; }
    private LatestRead? latest;
    private Task Reload() => (latest ??= new(run, () => (view.Code, Period.Value), Read, Abandoned)).Run();

    // Po zmianie dokumentu albo jego ewidencji w szczegółach: lista odświeża się w tle, a zaznaczenie, ptaszki i wyniki zostają.
    // Odpowiedź dla listy, którą w tym czasie wczytano od nowa, jest pomijana.
    private int reads;
    public async Task DocumentChanged()
    {
        var read = ++reads;
        try
        {
            if (ShowEntries)
            {
                var response = await api.KpirMonth(companyId, Period.From, Period.To);
                if (read != reads) return;
                Accept(response);
            }
            else if (ShowPending)
            {
                var items = await api.KpirPending(companyId, Period.From, Period.To);
                if (read != reads) return;
                var ticked = pendingAll.Where(x => x.Selected).Select(x => x.Item.DocumentId).ToHashSet();
                AcceptPending(items, pendingAll.Where(x => x.Result is not null).ToDictionary(x => x.Item.DocumentId, x => x.Result!));
                foreach (var row in pendingAll) if (ticked.Contains(row.Item.DocumentId)) row.Selected = true;
            }
        }
        catch (Exception error) when (QuietRead.Failed(error)) { report("Zmianę zapisano, ale lista się nie odświeżyła — użyj „Odśwież”."); }
        Months.Count();
    }
    // Lista wczytana od nowa albo zmieniona na tym ekranie.
    private void Loaded() { Linked?.Refresh(); Months.Count(); }

    private async Task Read()
    {
        reads++;
        if (ShowEntries)
        {
            var response = await api.KpirMonth(companyId, Period.From, Period.To);
            // Spis z natury roku do podsumowania; starsze API bez spisów — podsumowanie bez tej linii.
            try { yearInventories = await api.KpirInventories(companyId, Period.To / 100, Period.To / 100); }
            catch (NotSupportedException) { yearInventories = []; }
            await own.Read();
            Accept(response);
        }
        else if (ShowPending) AcceptPending(await api.KpirPending(companyId, Period.From, Period.To), new Dictionary<int, string>());
        else if (inventory is null)
        {
            var list = await api.KpirInventories(companyId, Period.From / 100, Period.To / 100);
            await ownInventory.Read();
            AcceptInventories(list);
        }
        Loaded();
    }

    private void AcceptInventories(IEnumerable<KpirInventorySummary> items)
    {
        var id = currentInventory?.Item.Id;
        inventoryAll = [.. items.Select(x => new KpirInventoryRow(x, ownInventory.Of(x.Id)))];
        currentInventory = inventoryAll.FirstOrDefault(x => x.Item.Id == id);
        deleteArmed = false;
        ArrangeInventoryRows();
    }

    private void ArrangeInventoryRows()
    {
        inventoryRows = LocalTable.Apply(inventoryAll, ownInventory.With(TableCatalog.KpirInventories), sort?.Invoke(InventoriesTableId) ?? [], filters?.Invoke(InventoriesTableId) ?? [],
            (row, column) => row.Cell(column));
        ChangedAll();
    }

    public Task ArrangeInventories()
    {
        if (inventory is { } editor) editor.ArrangeItems(); else ArrangeInventoryRows();
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse InventoryColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(inventoryAll, ownInventory.With(TableCatalog.KpirInventories), column, others, search, (row, id) => row.Cell(id));

    // ADR-089 §12: na liście spisów edytuje się pola własne; treść spisu — w jego formularzu.
    public string[] InventoryColumns => canEdit ? ownInventory.Columns : [];
    public Task WriteInventoryCell(KpirInventoryRow row, string column, string? text) => !InventoryColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if (!await ownInventory.Write(row.Item.Id, column, text)) return;
        AcceptInventories(inventoryAll.Select(x => x.Item));
        report("Zapisano pole własne spisu z natury.");
    });

    // ADR-082 §8: spisy z natury — lista, formularz spisu, usunięcie (dwa kliknięcia; stan sprzed usunięcia w historii zmian).
    public KpirInventoryRow[] InventoryRows => inventoryRows;
    public KpirInventoryRow? CurrentInventory { get => currentInventory; set { currentInventory = value; deleteArmed = false; ChangedAll(); } }
    public KpirInventoryEditor? Inventory => inventory;
    public bool CanOpenInventory => ShowInventories && currentInventory is not null;
    public bool CanDeleteInventory => canEdit && ShowInventories && currentInventory is not null;
    public bool DeleteArmed => deleteArmed;

    public Task NewInventory() => !canEdit ? Task.CompletedTask : run(async () =>
    {
        var year = Period.To / 100;
        var date = new DateOnly(year, 12, 31);
        string? owner = null;
        // Właściciel zakładu (firma) — dane firmy (kontrahent 0) z kartoteki na dzień spisu; do poprawienia w formularzu.
        try { owner = (await api.DocumentPartyViews(companyId, new DocumentPartyViewsRequest([OwnCompanyData.ContractorId], date))).FirstOrDefault()?.Name; }
        catch (Exception error) when (error is ApiException or NotSupportedException or HttpRequestException) { }
        Open(new KpirInventoryEditor(api, companyId, canEdit, run, report, null, new KpirInventoryDraft(date, KpirInventoryReasons.YearEnd, owner, Items: []), sort, filters));
        report("Nowy spis z natury — sprawdź datę i okazję, wpisz pozycje i zapisz.");
    });

    public Task OpenInventory() => currentInventory is not { } row ? Task.CompletedTask : run(async () =>
        Open(new KpirInventoryEditor(api, companyId, canEdit, run, report, await api.KpirInventory(companyId, row.Item.Id), null, sort, filters)));

    private void Open(KpirInventoryEditor editor)
    {
        inventory = editor;
        editor.PropertyChanged += (_, _) => { Changed(nameof(Inventory)); Changed(nameof(CountText)); };
        if (!IsInventoryView) view = Views[2];
        ChangedAll();
    }

    public bool InventoryChanged => inventory?.IsChanged == true;

    // Zamknięcie formularza (bez pytania — o niezapisane zmiany pyta wywołujący) i odczyt listy od nowa.
    public Task CloseInventory()
    {
        inventory = null;
        ChangedAll();
        return Reload();
    }

    public Task DeleteInventory() => !CanDeleteInventory || currentInventory is not { } row ? Task.CompletedTask : run(async () =>
    {
        if (!deleteArmed)
        {
            deleteArmed = true;
            ChangedAll();
            report($"Usunąć {row}? Kliknij „Potwierdź usunięcie spisu”. Stan spisu zostanie w historii zmian.");
            return;
        }
        await api.DeleteKpirInventory(companyId, row.Item.Id, row.Item.RowVersion);
        currentInventory = null;
        AcceptInventories(await api.KpirInventories(companyId, Period.From / 100, Period.To / 100));
        report($"Usunięto {row}.");
    });

    private void Accept(KpirMonthResponse response)
    {
        var id = current?.Item.Id;
        month = response;
        totals = TotalsOf(response);
        all = [.. response.Entries.Select(x => new KpirEntryRow(x, own.Of(x.Id)))];
        Arrange(id);
    }

    private void Arrange(int? id)
    {
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = all.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
    }

    public Task Arrange()
    {
        Arrange(current?.Item.Id);
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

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
        // „Odznacz” dotyczy wszystkich, także ukrytych przez filtr — „Do księgi” bierze każdy zaznaczony wiersz.
        foreach (var row in value ? pendingRows : pendingAll) row.Selected = value;
        ChangedAll();
    }

    // „Do księgi” zaznaczonych dokumentów: serwer zapisuje propozycję programu dla każdego dokumentu osobno, a dokument
    // z uwagą wymagającą decyzji (brak kategorii, waluta, brak ewidencji VAT…) pomija z powodem — widać go w kolumnie „Stan”.
    public Task BookSelected() => !CanBook ? Task.CompletedTask : run(async () =>
    {
        var chosen = pendingAll.Where(x => x.Selected).Select(x => x.Item).ToArray();
        var saved = 0;
        var results = new Dictionary<int, string>();
        foreach (var part in chosen.Chunk(KpirBatchLimit))
        {
            var response = await api.KpirBatch(companyId, new KpirBatchRequest([.. part.Select(x => x.DocumentId)],
                [.. part.Where(x => x.RowVersion is not null).Select(x => new PendingDocumentSeen(x.DocumentId, x.RowVersion!))]));
            saved += response.Saved;
            foreach (var skipped in response.Skipped) results[skipped.DocumentId] = "pominięty — " + skipped.Reason;
        }
        AcceptPending(await api.KpirPending(companyId, Period.From, Period.To), results);
        Loaded();
        report(results.Count == 0 ? $"Do księgi: zapisano {saved} dok."
            : $"Do księgi: zapisano {saved} dok., pominięto {results.Count} — powód w kolumnie „Stan”.");
    });

    public const int KpirBatchLimit = 500;

    public Task Withdraw() => !CanWithdraw || current is not { } row ? Task.CompletedTask : run(async () =>
    {
        await api.WithdrawKpirEntry(companyId, row.Item.Id, row.Item.RowVersion);
        current = null;
        Accept(await api.KpirMonth(companyId, Period.From, Period.To));
        Loaded();
        report($"Wycofano z księgi: {row}. Dokument zostaje.");
    });

    // Edycja w komórce: zapis całego wpisu z jednym zmienionym polem i wersją wiersza; konflikt — odświeżenie i komunikat.
    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(KpirEntryRow row, string column, string? text) => !canEdit || !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if (OwnColumns.Is(column)) { await WriteOwn(row, column, text); return; }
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
        Loaded();
        report(column == "Period" && !all.Any(x => x.Item.Id == row.Item.Id)
            ? $"Wpis przeniesiony do miesiąca {ClosedPeriodAreas.Month(entry.Period)}." : "Zapisano zmianę wpisu księgi.");
    });

    // ADR-089: pole własne zapisuje się osobno — wpis księgi i jego wersja się nie zmieniają.
    private async Task WriteOwn(KpirEntryRow row, string column, string? text)
    {
        try { if (!await own.Write(row.Item.Id, column, text)) return; }
        catch (ApiException error) when (error.Code == OwnFieldTable.ConflictCode) { await Read(); throw; }
        all = [.. all.Select(x => x with { Own = own.Of(x.Item.Id) })];
        Arrange(current?.Item.Id);
        report("Zapisano pole własne wpisu księgi.");
    }

    public static KpirEntryDraft Changed(KpirEntryDraft entry, string column, string? text)
    {
        var value = DocumentText.Text(text);
        if (AmountColumns.TryGetValue(column, out var field)) return entry.WithAmount(field, DocumentText.Decimal(value, "Kwota"));
        return column switch
        {
            "Period" => entry with { Period = CompanyTaxSettingsViewModel.ParseMonth(value) ?? throw new ArgumentException("Miesiąc księgi: wpisz miesiąc, np. 11.2026.") },
            "EventDate" => entry with { EventDate = ParseDate(value) ?? throw new ArgumentException("Data zdarzenia: wpisz datę dd.mm.rrrr.") },
            "ProofNumber" => entry with { ProofNumber = value },
            "CounterpartyCountryCode" => entry with { CounterpartyCountryCode = CounterpartyCountries.IsValid(value) ? CounterpartyCountries.Normalize(value) : throw new ArgumentException(CounterpartyCountries.Error) },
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
    private void ChangedAll() { Changed(string.Empty); Follow(); }
}
