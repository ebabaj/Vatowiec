using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-085 §5: wiersz ewidencji przychodów (TableCatalog.RevenueEntries). „Ogółem” liczy program.
public sealed record RevenueEntryRow(RevenueEntryItem Item, OwnValue[]? Own = null) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Lp" => Item.Lp == 0 ? null : Item.Lp,
        "Period" => ClosedPeriodAreas.Month(Item.Entry.Period),
        "EntryDate" => Item.Entry.EntryDate,
        "RevenueDate" => Item.Entry.RevenueDate,
        "KsefNumber" => Item.Entry.KsefNumber,
        "ProofNumber" => Item.Entry.ProofNumber,
        "CounterpartyCountryCode" => Item.Entry.CounterpartyCountryCode,
        "CounterpartyTaxId" => Item.Entry.CounterpartyTaxId,
        "Total" => Item.Entry.Total,
        RevenueRecordRules.OtherRates => RevenueRecordRules.OtherRatesText(Item.Entry.Amounts),
        "Notes" => Item.Entry.Notes,
        "EntryKind" => KpirEntryKinds.Label(Item.Entry.EntryKind),
        "DocumentKind" => Item.DocumentKind,
        _ when RevenueRecordRules.RateColumns.TryGetValue(column, out var rate) => Item.Entry.Amount(rate),
        _ when OwnColumns.Is(column) => OwnColumns.Cell(Own, column),
        _ => null
    };

    public override string ToString() => $"Lp. {Item.Lp} ({Item.Entry.ProofNumber ?? "bez numeru"})";
}

// Dokument zakresu miesięcy bez wpisu; zaznaczenie do wpisu zbiorczego, stawki z propozycji i wynik „Do ewidencji”.
public sealed class RevenuePendingRow(RevenuePendingDocument item) : EditorRow, ITableRowValues
{
    private bool selected;
    public RevenuePendingDocument Item { get; } = item;
    public bool Selected { get => selected; set => Set(ref selected, value); }
    public string Name => Item.Number ?? $"dokument {Item.DocumentId}";
    public string? Result { get; init; }

    public object? Cell(string column) => column switch
    {
        "KindSymbol" => Item.KindSymbol,
        "Number" => Item.Number,
        "IssueDate" => Item.IssueDate,
        "Date" => Item.Date,
        "CounterpartyName" => Item.CounterpartyName,
        "NetAmount" => Item.NetAmount,
        "GrossAmount" => Item.GrossAmount,
        "Rates" => Item.Rates.Length == 0 ? null : RevenueRecordRules.RatesText(Item.Rates) + (Item.DefaultRate ? " (stawka podstawowa)" : ""),
        "State" => Result ?? Item.Problem,
        _ => null
    };
}

// ADR-085 §5: DOKUMENTY → Ewidencja przychodów. Widok „Ewidencja” (wpisy miesięcy, sumy według stawek, edycja w komórkach, wpis bez
// dokumentu) i „Dokumenty do ujęcia” (wpis zbiorczy zaznaczonych). Odczyt ViewDocuments, zmiany EditDocuments; zamknięty okres PIT
// i formę opodatkowania sprawdza serwer.
public sealed class RevenueViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "RevenueEntries";
    public const string PendingTableId = "RevenuePendingDocuments";
    public const int BatchLimit = 500;
    public static readonly TextChoice[] Views = [new("Entries", "Ewidencja"), new("Pending", "Dokumenty do ujęcia")];

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly bool canEdit;
    private readonly Func<Func<Task>, Task> run;
    private readonly Action<string> report;
    private readonly Func<string, TableSort[]>? sort;
    private readonly Func<string, TableFilter[]>? filters;
    private readonly CellEdits edits;
    private readonly OwnFieldTable own; // ADR-089: pola własne wpisów ewidencji
    private RevenueEntryRow[] all = [], rows = [];
    private RevenuePendingRow[] pendingAll = [], pendingRows = [];
    private RevenueEntryRow? current;
    private RevenuePendingRow? currentPending;
    private RevenueMonthResponse? month;
    private TextChoice view = Views[0];
    private LedgerDraftRow<RevenueEntryDraft>? newEntry;
    private Guid operationId;
    public event PropertyChangedEventHandler? PropertyChanged;

    public RevenueViewModel(IVatowiecApiClient api, Guid companyId, bool canEdit, Func<Func<Task>, Task> run, Action<string> report,
        Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null, DateOnly? today = null)
    {
        this.api = api; this.companyId = companyId; this.canEdit = canEdit; this.run = run; this.report = report; this.sort = sort; this.filters = filters;
        edits = new(run, report);
        own = new(api, companyId, OwnFieldPlaces.Revenue);
        Period = new TablePeriodState([TablePeriods.RevenuePeriod], TablePeriods.RevenuePeriod, Reload, _ => { },
            (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
    }

    public bool CanEdit => canEdit;
    public TablePeriodState Period { get; }
    public TextChoice View { get => view; set { if (value is null || value.Code == view.Code) return; view = value; ChangedAll(); _ = Reload(); } }
    public bool ShowEntries => view.Code == "Entries";
    public bool ShowPending => view.Code == "Pending";
    public string CurrentTableId => ShowPending ? PendingTableId : TableId;

    public RevenueEntryRow[] Rows => rows;
    public RevenuePendingRow[] PendingRows => pendingRows;
    // Lista po wymianie wierszy czyści swoje zaznaczenie — wiersz nadal widoczny zostaje wskazany.
    public RevenueEntryRow? Current { get => current; set { if (value is null && rows.Contains(current)) { Changed(); return; } if (Held(value?.Item.DocumentId, () => Current = rows.FirstOrDefault(x => x.Item.Id == value!.Item.Id))) return; current = value; Changed(); Follow(); } }
    // Wpis wskazany na innym ekranie (uwaga do pliku JPK, ADR-088).
    public void ShowEntry(int id)
    {
        if (rows.FirstOrDefault(x => x.Item.Id == id) is { } row) Current = row;
        else report("Nie widać tego wpisu — sprawdź miesiące i autofiltr tabeli.");
    }
    public RevenuePendingRow? CurrentPending { get => currentPending; set { if (value is null && pendingRows.Contains(currentPending)) { Changed(); return; } if (Held(value?.Item.DocumentId, () => CurrentPending = pendingRows.FirstOrDefault(x => x.Item.DocumentId == value!.Item.DocumentId))) return; currentPending = value; Changed(); Follow(); } }
    public bool CanWithdraw => canEdit && ShowEntries && current is not null;
    public bool CanBook => canEdit && ShowPending && pendingAll.Any(x => x.Selected);
    public bool CanPrint => Period.From / 100 == Period.To / 100 && Period.From >= RevenueRecordRules.FirstPeriod;
    public int? DocumentToOpen => ShowEntries ? current?.Item.DocumentId : currentPending?.Item.DocumentId;
    // ADR-092 §11.28: „Poprzedni / Następny dokument” w formularzu otwartym z tego widoku.
    public DocumentListSource DocumentList => ShowEntries
        ? new(() => rows.Select(x => x.Item.DocumentId), id => { if (current?.Item.DocumentId != id && rows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) Current = row; })
        : new(() => pendingRows.Select(x => (int?)x.Item.DocumentId), id => { if (currentPending?.Item.DocumentId != id && pendingRows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) CurrentPending = row; });

    // ADR-092 krok 6: pod listą dokument zaznaczonego wiersza (wpis bez dokumentu — opis).
    public LinkedDocumentViewModel? Linked { get; init; }
    private void Follow() => Linked?.Follow(ShowEntries ? current : currentPending, DocumentToOpen, $"{view.Code}|{Period.Value}", "Wpis bez dokumentu", "Wpis ewidencji nie jest powiązany z dokumentem — zmienisz go w tabeli.");
    private bool Held(int? documentId, Action again, [CallerMemberName] string? name = null)
    {
        if (documentId is null || Linked?.Holds(documentId, again) != true) return false;
        _ = LinkedDocumentViewModel.Later(() => Changed(name));
        return true;
    }

    // Liczby przy miesiącach: dokumenty do ujęcia.
    private MonthCounter? months;
    private MonthCounter Months => months ??= new(() => Period, (from, to) => api.RevenuePendingMonths(companyId, from, to), () => Changed(nameof(MonthCounts)));
    public DocumentMonthCount[] MonthCounts => Months.Items;
    public Task MonthCounting => Months.Counting;
    public string[] EditableColumns => !canEdit ? [] : ["Period", "EntryDate", "RevenueDate", "ProofNumber", "CounterpartyCountryCode", "CounterpartyTaxId", "Notes", .. RevenueRecordRules.RateColumns.Keys, RevenueRecordRules.OtherRates, .. own.Columns];
    private TableDefinition Table => own.With(TableCatalog.RevenueEntries);

    public string ListStatus => all.Length == 0 ? $"Brak wpisów w ewidencji przychodów ({Period.Label})." : "";
    public string PendingStatus => pendingAll.Length == 0 ? $"Wszystkie dokumenty sprzedaży ({Period.Label}) są w ewidencji przychodów."
        : "Stawka podstawowa dotyczy pozycji bez stawki w kategorii księgowej — sprawdź kolumnę „Stawki” przed zapisem.";
    public string? Notice => month?.Notice;
    public bool HasNotice => ShowEntries && !string.IsNullOrEmpty(month?.Notice);
    public string TotalsText => month is not { } m || !ShowEntries ? "" : Totals(Period.From == Period.To ? "Miesiąc" : "Okres", m.Month)
        + Environment.NewLine + Totals($"Od początku roku do {ClosedPeriodAreas.Month(Period.To)}", m.YearToDate);

    private static string Totals(string label, LumpSumAmount[] amounts) =>
        $"{label}: przychód {DocumentText.Amount(amounts.Sum(x => x.Amount))} zł" + string.Concat(amounts.Select(x => $" · {RevenueRecordRules.RateText(x.Rate)} {DocumentText.Amount(x.Amount)}"));

    private string CountName => ShowPending ? "Dokumenty do ujęcia" : "Wpisy";
    private TableCountResponse Count => ShowPending ? TableCounts.Local(pendingRows.Length, pendingAll.Length) : TableCounts.Local(rows.Length, all.Length);
    public string CountText => TableCounts.Text(CountName, Count, 0, false) + (ShowPending && pendingAll.Count(x => x.Selected) is > 0 and var n ? $" · zaznaczone: {n}" : "");
    public string CountHint => TableCounts.Hint(CountName, $"w okresie {Period.Label}", "autofiltr", Count, false);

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
                var response = await api.RevenueMonth(companyId, Period.From, Period.To);
                if (read != reads) return;
                Accept(response);
            }
            else if (ShowPending)
            {
                var items = await api.RevenuePending(companyId, Period.From, Period.To);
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
        if (ShowPending) AcceptPending(await api.RevenuePending(companyId, Period.From, Period.To), new Dictionary<int, string>());
        else
        {
            var response = await api.RevenueMonth(companyId, Period.From, Period.To);
            await own.Read();
            Accept(response);
        }
        Loaded();
    }

    private void Accept(RevenueMonthResponse response)
    {
        month = response;
        all = [.. response.Entries.Select(x => new RevenueEntryRow(x, own.Of(x.Id)))];
        _ = Arrange();
    }

    public Task Arrange()
    {
        var id = current?.Item.Id;
        rows = LocalTable.Apply(all, Table, sort?.Invoke(TableId) ?? [], filters?.Invoke(TableId) ?? [], (row, column) => row.Cell(column));
        current = all.FirstOrDefault(x => x.Item.Id == id);
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, Table, column, others, search, (row, id) => row.Cell(id));

    private void AcceptPending(IEnumerable<RevenuePendingDocument> items, IReadOnlyDictionary<int, string> results)
    {
        var id = currentPending?.Item.DocumentId;
        pendingAll = [.. items.Select(x => Wrap(x, results.GetValueOrDefault(x.DocumentId)))];
        currentPending = pendingAll.FirstOrDefault(x => x.Item.DocumentId == id);
        _ = ArrangePending();
    }

    private RevenuePendingRow Wrap(RevenuePendingDocument item, string? result)
    {
        var row = new RevenuePendingRow(item) { Result = result };
        row.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(RevenuePendingRow.Selected)) { Changed(nameof(CanBook)); Changed(nameof(CountText)); } };
        return row;
    }

    public Task ArrangePending()
    {
        pendingRows = LocalTable.Apply(pendingAll, TableCatalog.RevenuePendingDocuments, sort?.Invoke(PendingTableId) ?? [], filters?.Invoke(PendingTableId) ?? [],
            (row, column) => row.Cell(column));
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse PendingColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(pendingAll, TableCatalog.RevenuePendingDocuments, column, others, search, (row, id) => row.Cell(id));

    // „Zaznacz wszystkie” — wiersze widoczne po filtrach, bez wstrzymanych (i tak zostałyby pominięte); „Odznacz” — wszystkie.
    public void SelectAllPending(bool value)
    {
        foreach (var row in value ? pendingRows : pendingAll) row.Selected = value && row.Item.Problem is null;
        ChangedAll();
    }

    // Serwer zapisuje propozycję każdego dokumentu osobno; dokument z uwagą wymagającą decyzji pomija z powodem (kolumna „Stan”).
    public Task BookSelected() => !CanBook ? Task.CompletedTask : run(async () =>
    {
        int saved = 0, withDefault = 0;
        var results = new Dictionary<int, string>();
        foreach (var part in pendingAll.Where(x => x.Selected).Select(x => x.Item).ToArray().Chunk(BatchLimit))
        {
            var response = await api.RevenueBatch(companyId, new RevenueBatchRequest([.. part.Select(x => x.DocumentId)],
                [.. part.Where(x => x.RowVersion is not null).Select(x => new PendingDocumentSeen(x.DocumentId, x.RowVersion!, x.Rates))]));
            saved += response.Saved; withDefault += response.WithDefaultRate;
            foreach (var skipped in response.Skipped) results[skipped.DocumentId] = "pominięty — " + skipped.Reason;
        }
        AcceptPending(await api.RevenuePending(companyId, Period.From, Period.To), results);
        Loaded();
        report($"Do ewidencji: zapisano {saved} dok." + (withDefault > 0 ? $" (w tym {withDefault} ze stawką podstawową firmy)" : "")
            + (results.Count > 0 ? $", pominięto {results.Count} — powód w kolumnie „Stan”." : ""));
    });

    public Task Withdraw() => !CanWithdraw || current is not { } row ? Task.CompletedTask : run(async () =>
    {
        await api.WithdrawRevenueEntry(companyId, row.Item.Id, row.Item.RowVersion);
        current = null;
        await Read();
        report($"Wycofano z ewidencji: {row}." + (row.Item.DocumentId is null ? " Poprzednie dane są w historii zmian." : " Dokument zostaje."));
    });

    // --- Wpis bez dokumentu (raport kasy, dowód wewnętrzny) — panel pod tabelą ---

    public LedgerDraftRow? NewEntry => newEntry;
    public bool IsAdding => newEntry is not null;
    public bool HasDraft => newEntry?.IsChanged == true;

    public void StartAdding()
    {
        if (!canEdit || IsAdding) return;
        if (!ShowEntries) View = Views[0];
        var last = TablePeriods.Next(Period.To).AddDays(-1);
        newEntry = new(DocumentRevenueViewModel.Definition, DocumentRevenueViewModel.Definition.Manual(last), null, true);
        operationId = Guid.NewGuid();
        ChangedAll();
    }

    public void CancelAdding() { newEntry = null; ChangedAll(); }

    public Task Add() => newEntry is not { } entry || !canEdit ? Task.CompletedTask : run(async () =>
    {
        var draft = entry.Valid();
        await api.CreateRevenueEntry(companyId, new RevenueCreateRequest(operationId, draft));
        newEntry = null;
        await Read();
        report($"Zapisano wpis w ewidencji przychodów za {ClosedPeriodAreas.Month(draft.Period)}.");
    });

    // --- Edycja w komórce: zapis całego wpisu z jednym zmienionym polem i wersją wiersza ---

    public IReadOnlyDictionary<string, TableCellState> CellStates => edits.States;

    public Task WriteCell(RevenueEntryRow row, string column, string? text) => !EditableColumns.Contains(column) ? Task.CompletedTask :
        edits.Write(row, column, text, () => Changed(nameof(CellStates)), async () =>
    {
        if (OwnColumns.Is(column)) { await WriteOwn(row, column, text); return; }
        if ((text ?? "").Trim() == (TableFilters.Canonical(row.Cell(column)) ?? "")) return;
        var entry = Changed(row.Item.Entry, column, text);
        try { await api.UpdateRevenueEntry(companyId, row.Item.Id, new RevenueUpdateRequest(row.Item.RowVersion, entry)); }
        catch (ApiException error) when (error.Code == "revenue_entry_conflict")
        {
            await Read();
            throw;
        }
        await Read(); // Lp. i sumy zależą od całej ewidencji
        report(column == "Period" && !all.Any(x => x.Item.Id == row.Item.Id)
            ? $"Wpis przeniesiony do miesiąca {ClosedPeriodAreas.Month(entry.Period)}." : "Zapisano zmianę wpisu ewidencji.");
    });

    // ADR-089: pole własne zapisuje się osobno — wpis ewidencji i jego wersja się nie zmieniają.
    private async Task WriteOwn(RevenueEntryRow row, string column, string? text)
    {
        try { if (!await own.Write(row.Item.Id, column, text)) return; }
        catch (ApiException error) when (error.Code == OwnFieldTable.ConflictCode) { await Read(); throw; }
        all = [.. all.Select(x => x with { Own = own.Of(x.Item.Id) })];
        await Arrange();
        report("Zapisano pole własne wpisu ewidencji.");
    }

    public static RevenueEntryDraft Changed(RevenueEntryDraft entry, string column, string? text)
    {
        var value = DocumentText.Text(text);
        if (RevenueRecordRules.RateColumns.TryGetValue(column, out var rate)) return entry.WithAmount(rate, DocumentText.Decimal(value, "Przychód " + RevenueRecordRules.RateText(rate)));
        return column switch
        {
            "Period" => entry with { Period = CompanyTaxSettingsViewModel.ParseMonth(value) ?? throw new ArgumentException("Miesiąc ewidencji: wpisz miesiąc, np. 11.2026.") },
            "RevenueDate" => entry with { RevenueDate = KpirViewModel.ParseDate(value) ?? throw new ArgumentException("Data uzyskania przychodu: wpisz datę dd.mm.rrrr.") },
            "EntryDate" => entry with { EntryDate = KpirViewModel.ParseDate(value) ?? throw new ArgumentException("Data wpisu: wpisz datę dd.mm.rrrr.") },
            "ProofNumber" => entry with { ProofNumber = value },
            "CounterpartyCountryCode" => entry with { CounterpartyCountryCode = CounterpartyCountries.IsValid(value) ? CounterpartyCountries.Normalize(value) : throw new ArgumentException(CounterpartyCountries.Error) },
            "CounterpartyTaxId" => entry with { CounterpartyTaxId = value },
            "Notes" => entry with { Notes = value },
            RevenueRecordRules.OtherRates => entry.WithOtherRates(value),
            _ => throw new ArgumentException("Tej kolumny nie można zmienić.")
        };
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    private void ChangedAll() { Changed(string.Empty); Follow(); }
}
