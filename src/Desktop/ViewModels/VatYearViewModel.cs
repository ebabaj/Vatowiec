using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-108: miesiąc, podsumowanie kwartału albo suma roku (TableCatalog.VatYear). Range — miesiące, z których jest wiersz.
public sealed class VatYearTableRow : ITableRowValues
{
    private readonly Func<string, object?> cell;

    public VatYearTableRow(VatYearRow row)
    {
        Row = row;
        Range = row.IsQuarter ? (row.Period - 2, row.Period) : (row.Period, row.Period);
        Name = row.IsQuarter ? $"{row.Period % 100 / 3}. kwartał {row.Period / 100}" : ClosedPeriodAreas.Month(row.Period);
        var period = new PeriodCell(row.Period * 10 + (row.IsQuarter ? 5 : 0), Name);
        cell = column => column switch
        {
            "Period" => period,
            "DeclaredOutputTax" => row.Declaration?.OutputTax,
            "DeclaredInputTax" => row.Declaration?.InputTax,
            "PreviousSurplus" => row.Declaration?.PreviousSurplus,
            "TaxDue" => row.Declaration?.TaxDue,
            "Refund" => row.Declaration?.Refund,
            "CarryForward" => row.Declaration?.CarryForward,
            "State" => VatYearStates.Label(row.State) + (row.NeedsReview ? row.IsSubmitted ? " — sprawdź korektę" : " — nieaktualny" : ""),
            "Number" => row.Declaration?.Number,
            "Note" => row.Note,
            _ => Amount(row.Current, column)
        };
    }

    public VatYearTableRow(int year, VatYearTotal total)
    {
        Total = total;
        Range = (year * 100 + 1, year * 100 + 12);
        Name = $"Razem {year}";
        var period = new PeriodCell(int.MaxValue, Name);
        cell = column => column switch
        {
            "Period" => period,
            "DeclaredOutputTax" => total.OutputTax,
            "DeclaredInputTax" => total.InputTax,
            "TaxDue" => total.TaxDue,
            "Refund" => total.Refund,
            "Note" => total.Note,
            _ => Amount(total.Current, column)
        };
    }

    public VatYearRow? Row { get; }
    public VatYearTotal? Total { get; }
    public (int From, int To) Range { get; }
    public string Name { get; }
    public bool IsTotal => Total is not null;
    public bool IsSummary => IsTotal || Row?.IsQuarter == true;
    public object? Cell(string column) => cell(column);
    public override string ToString() => Name;

    private static object? Amount(VatYearAmounts? x, string column) => column switch
    {
        "SalesNet" => x?.SalesNet,
        "AcquisitionsNet" => x?.AcquisitionsNet,
        "OutputTax" => x?.OutputTax,
        "PurchasesNet" => x?.PurchasesNet,
        "InputTax" => x?.InputTax,
        "Difference" => x?.Difference,
        _ => null
    };
}

// ADR-108: RAPORTY → „Zestawienie roczne VAT”. Kwoty liczy serwer (VatYearSummary); ekran je układa, a pod tabelą opisuje zaznaczony okres.
public sealed class VatYearViewModel : INotifyPropertyChanged, ICountedTable
{
    public const string TableId = "VatYear";

    private readonly IVatowiecApiClient api;
    private readonly Guid companyId;
    private readonly Func<TableSort[]>? sort;
    private readonly Func<TableFilter[]>? filters;
    private readonly LatestRead reading;
    private VatYearResponse? result;
    private VatYearTableRow[] all = [], rows = [];
    private VatYearTableRow? current, total;
    private (int From, int To) wanted;
    private int year;
    public event PropertyChangedEventHandler? PropertyChanged;

    public VatYearViewModel(IVatowiecApiClient api, Guid companyId, Func<Func<Task>, Task> run, Func<TableSort[]>? sort = null, Func<TableFilter[]>? filters = null,
        DateOnly? today = null, (int Year, (int From, int To) Range)? choice = null)
    {
        (this.api, this.companyId, this.sort, this.filters) = (api, companyId, sort, filters);
        // Jak na ekranach rocznych: w styczniu ogląda się jeszcze rok, który się skończył.
        var last = TablePeriods.Of((today ?? DateOnly.FromDateTime(DateTime.Today)).AddMonths(-1));
        (year, wanted) = choice ?? (last / 100, (last, last));
        Years = [year];
        reading = new(run, () => year, async () => Accept(await api.VatYear(companyId, year)), () => Abandoned?.Invoke() == true);
    }

    public Func<bool>? Abandoned { get; init; }
    public int[] Years { get; private set; }
    public int Year { get => year; set { if (value == 0 || value == year) return; year = value; ChangedAll(); _ = Load(); } }
    public (int Year, (int From, int To) Range) Choice => (year, current?.Range ?? wanted);

    public VatYearTableRow[] Rows => rows;
    public VatYearTableRow? Current
    {
        get => current;
        set
        {
            if (value is null && rows.Contains(current)) { Changed(); return; } // lista po wymianie wierszy czyści zaznaczenie
            current = value;
            ChangedAll();
        }
    }

    public string CountText
    {
        get
        {
            if (result is null) return "";
            var months = rows.Count(x => !x.IsSummary);
            return TableCounts.Text("Miesiące", TableCounts.Local(months, all.Count(x => !x.IsSummary)), months, false) + (rows.Count(x => x.Row?.IsQuarter == true) is > 0 and var quarters ? $" · kwartały: {quarters}" : "");
        }
    }
    public string CountHint => result is null ? "" : TableCounts.Hint("Miesiące", $"{year} r.", "autofiltr", TableCounts.Local(rows.Count(x => !x.IsSummary), all.Count(x => !x.IsSummary)), false);

    // --- Opis zaznaczonego okresu: ewidencja z tej chwili i deklaracja zawsze osobno ---

    private static string Money(decimal value) => DocumentText.Amount(value) + " zł";
    private static string Part(string label, decimal? value) => value is { } x ? $" · {label} {Money(x)}" : "";
    public string CurrentText => (current?.Row?.Current ?? current?.Total?.Current) is not { } x ? ""
        : $"{current!.Name} — ewidencja teraz: VAT należny {Money(x.OutputTax)} · VAT naliczony {Money(x.InputTax)} · różnica {Money(x.Difference)}";
    public string DeclarationText => current?.Row is not { Declaration: { } x } row ? ""
        : $"{(row.State == VatYearStates.Legacy ? "Rozliczenie ze starego programu" : $"Deklaracja {x.Number}".TrimEnd())} ({VatYearStates.Label(row.State)})" + Part("VAT należny", x.OutputTax) + Part("VAT naliczony", x.InputTax)
            + Part("nadwyżka z poprzedniego okresu", x.PreviousSurplus) + Part("do zapłaty", x.TaxDue) + Part("do zwrotu", x.Refund) + Part("do przeniesienia", x.CarryForward);
    public string OutsideText => current?.Row is not { } row || row.Receipts + row.Outside == 0 ? ""
        : "Poza sumami: " + string.Join(", ", new[] { row.Receipts > 0 ? $"faktury do paragonów (FP) — {row.Receipts}" : "", row.Outside > 0 ? $"wiersze, które nie trafiają do JPK — {row.Outside}" : "" }.Where(x => x.Length > 0)) + ".";
    public string Note => current?.Row?.Note ?? current?.Total?.Note ?? "";
    public bool NeedsReview => current?.Row?.NeedsReview == true;
    public string[] Remarks => result?.Remarks ?? [];

    // --- Odczyt ---

    public Task Load() => reading.Run();

    private void Accept(VatYearResponse response)
    {
        if (current is not null) wanted = current.Range;
        // Ten sam miesiąc także po zmianie roku.
        if (wanted.From / 100 != response.Year) wanted = (response.Year * 100 + wanted.From % 100, response.Year * 100 + wanted.To % 100);
        result = response;
        all = [.. response.Rows.Select(x => new VatYearTableRow(x))];
        total = new(response.Year, response.Total);
        // Wymiana listy czyści wybór w ComboBox, więc zmienia się tylko z nowymi latami.
        if (!response.Years.SequenceEqual(Years)) Years = response.Years;
        current = null;
        _ = Arrange();
    }

    // „Razem” nie bierze udziału w sortowaniu ani filtrze: to zawsze cały rok, na końcu tabeli.
    public Task Arrange()
    {
        if (current is not null) wanted = current.Range;
        rows = [.. LocalTable.Apply(all, TableCatalog.VatYear, sort?.Invoke() ?? [], filters?.Invoke() ?? [], (row, column) => row.Cell(column)), .. total is null ? Array.Empty<VatYearTableRow>() : [total]];
        current = rows.FirstOrDefault(x => x.Range == wanted) ?? rows.FirstOrDefault();
        ChangedAll();
        TableRows.Select(rows, current);
        return Task.CompletedTask;
    }

    public TableColumnValuesResponse ColumnValues(string column, string? search, TableFilter[] others) =>
        LocalTable.Values(all, TableCatalog.VatYear, column, others, search, (row, id) => row.Cell(id));

    // Arkusz: „Razem” jest wierszem sumy pliku, a nie jednym z jego wierszy.
    public static (IReadOnlyDictionary<string, decimal>? Totals, string Label) SheetTotals(TableColumn[] columns, object[] rows) =>
        rows.OfType<VatYearTableRow>().FirstOrDefault(x => x.IsTotal) is not { } total ? (null, "")
            : (columns.Where(x => total.Cell(x.Id) is decimal).ToDictionary(x => x.Id, x => (decimal)total.Cell(x.Id)!), total.Name);

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    private void ChangedAll() => Changed(string.Empty);
}
