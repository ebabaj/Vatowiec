using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-102: dokument miesiąca w kontroli zgodności (TableCatalog.LedgerVat).
public sealed record LedgerVatTableRow(LedgerVatRow Item) : ITableRowValues
{
    public object? Cell(string column) => column switch
    {
        "Number" => Item.Number,
        "IssueDate" => Item.IssueDate,
        "Counterparty" => Item.Counterparty,
        "Ledger" => Item.Ledger,
        "Vat" => Item.Vat,
        "Difference" => Item.Difference,
        "State" => LedgerVatStates.Label(Item.State),
        "Reason" => Item.Reason,
        _ => null
    };
    public override string ToString() => Item.Number ?? (Item.DocumentId is { } id ? $"dokument {id}" : "wpis bez dokumentu");
}

// ADR-102: RAPORTY → „Księga a VAT”. Porównanie i przyczyny różnic liczy serwer; ekran pokazuje różnice miesiąca, a pod nimi dokument, w którym poprawia się dane.
public sealed class LedgerVatViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "LedgerVat";

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly Action<string> report;
    private readonly Func<TableSort[]>? sort;
    private readonly Func<TableFilter[]>? filters;
    private readonly LatestRead reading;
    private readonly MonthCounter months;
    private LedgerVatResponse? result;
    private LedgerVatTableRow[] all = [], rows = [];
    private LedgerVatTableRow? current;
    private bool showsConsistent;
    private int reads;
    public event PropertyChangedEventHandler? PropertyChanged;

    public LedgerVatViewModel(IVatowiecApiClient api, Guid companyId, Func<Func<Task>, Task> run, Action<string> report, Func<TableSort[]>? sort = null,
        Func<TableFilter[]>? filters = null, DateOnly? today = null, (int From, int To)? period = null)
    {
        (this.api, this.companyId, this.report, this.sort, this.filters) = (api, companyId, report, sort, filters);
        Period = new TablePeriodState([TablePeriods.VatPeriod], TablePeriods.VatPeriod, () => reading!.Run(), _ => { }, (today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
        // Porównanie dotyczy jednego miesiąca: z zakresu wybranego na innym ekranie bierzemy ostatni.
        if (period is { } p) Period.Preset(p.To, p.To);
        reading = new(run, () => Period.From, Read, () => Abandoned?.Invoke() == true);
        months = new(() => Period, (from, to) => api.LedgerVatMonths(companyId, from, to), () => Changed(nameof(MonthCounts)));
    }

    public Func<bool>? Abandoned { get; init; }
    public LinkedDocumentViewModel? Linked { get; init; }
    public TablePeriodState Period { get; }
    public DocumentMonthCount[] MonthCounts => months.Items;
    public Task MonthCounting => months.Counting;

    // Zgodne są ukryte, żeby lista pokazywała same różnice.
    public bool ShowsConsistent { get => showsConsistent; set { if (showsConsistent == value) return; showsConsistent = value; _ = Arrange(); } }
    private LedgerVatTableRow[] Listed => showsConsistent ? all : [.. all.Where(x => x.Item.State != LedgerVatStates.Consistent)];
    public LedgerVatTableRow[] Rows => rows;
    public LedgerVatTableRow? Current
    {
        get => current;
        set
        {
            if (value is null && rows.Contains(current)) { Changed(); return; } // lista po wymianie wierszy czyści zaznaczenie
            if (ReferenceEquals(value, current)) return;
            if (value?.Item.DocumentId is { } id && Linked?.Holds(id, () => Current = rows.FirstOrDefault(x => x.Item.Key == value.Item.Key)) == true)
            {
                _ = LinkedDocumentViewModel.Later(() => Changed(nameof(Current)));
                return;
            }
            current = value;
            Follow();
            ChangedAll();
        }
    }
    public int? DocumentToOpen => current?.Item.DocumentId;
    public DocumentListSource DocumentList => new(() => rows.Select(x => x.Item.DocumentId),
        id => { if (current?.Item.DocumentId != id && rows.FirstOrDefault(x => x.Item.DocumentId == id) is { } row) Current = row; });
    private void Follow() => Linked?.Follow(current, DocumentToOpen, Period.Value.ToString()!, "Wpis bez dokumentu", "Wpis ewidencji przychodów nie jest powiązany z dokumentem — zmienisz go na ekranie Ewidencja przychodów.");

    public string CountText => result is null ? "" : TableCounts.Text("Dokumenty", TableCounts.Local(rows.Length, all.Length), rows.Length, false);
    public string CountHint => result is null ? "" : TableCounts.Hint("Dokumenty", "miesiąca", "autofiltr albo „Pokaż także zgodne”", TableCounts.Local(rows.Length, all.Length), false);

    // --- Podsumowanie ---

    private static string Money(decimal value) => DocumentText.Amount(value) + " zł";
    private int Count(string state) => all.Count(x => x.Item.State == state);
    public int ToCheck => Count(LedgerVatStates.Check);
    public bool HasToCheck => ToCheck > 0;
    public string Summary => result is not { } x || x.Remarks.Length > 0 && all.Length == 0 ? "" : all.Length == 0 ? $"{TablePeriods.MonthLabel(x.Period)}: nie ma przychodów ani sprzedaży w ewidencji VAT."
        : $"{TablePeriods.MonthLabel(x.Period)}: przychód {Money(x.Ledger)} · sprzedaż w ewidencji VAT {Money(x.Vat)} · różnica {Money(x.Ledger - x.Vat)}";
    public string Verdict => result is null || all.Length == 0 ? "" : ToCheck > 0 ? $"Do sprawdzenia: {ToCheck}. Różnice wyjaśnione przez program: {Count(LedgerVatStates.Explained)}."
        : Count(LedgerVatStates.Explained) is > 0 and var n ? $"Zgodne. Program wyjaśnił wszystkie różnice: {n}." : "Zgodne — każdy dokument ma tę samą kwotę w przychodach i w ewidencji VAT.";
    public string PurchasesText => result is { Purchases: not 0 } x ? $"W deklaracji VAT po stronie sprzedaży są też nabycia, od których VAT nalicza firma (np. z UE i import usług): {Money(x.Purchases)}. To nie jest przychód." : "";
    public string[] Remarks => result?.Remarks ?? [];
    public bool HasRemarks => Remarks.Length > 0;
    public string Reason => current?.Item.Reason ?? "";

    // --- Odczyt ---

    public Task Load() => reading.Run();

    private async Task Read()
    {
        reads++;
        Accept(await api.LedgerVat(companyId, Period.From));
        Linked?.Refresh();
        months.Count();
    }

    // Po zmianie dokumentu w szczegółach lista odświeża się w tle, a dokument zostaje otwarty.
    public async Task DocumentChanged()
    {
        var read = ++reads;
        try
        {
            var response = await api.LedgerVat(companyId, Period.From);
            if (read != reads) return;
            Accept(response);
        }
        catch (Exception error) when (QuietRead.Failed(error)) { report("Zmianę zapisano, ale lista się nie odświeżyła — użyj „Odśwież”."); }
        months.Count();
    }

    private void Accept(LedgerVatResponse response)
    {
        var isMoved = result?.Period != response.Period;
        result = response;
        all = [.. response.Rows.Select(x => new LedgerVatTableRow(x))];
        if (isMoved) current = null;
        _ = Arrange();
    }

    public Task Arrange()
    {
        var key = current?.Item.Key;
        rows = LocalTable.Apply(Listed, TableCatalog.LedgerVat, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column));
        current = all.FirstOrDefault(x => x.Item.Key == key);
        if (current is null && key is null) current = rows.FirstOrDefault();
        Follow();
        ChangedAll();
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(Listed, TableCatalog.LedgerVat, column, others, search, (row, id) => row.Cell(id));

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => Changed(string.Empty);
}
