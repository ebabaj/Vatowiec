using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-084 §11.7: wszystkie miesiące roku na ekranie zaliczek, także przy rozliczeniu kwartalnym. Zaliczka, wpłata i zapis należą do okresu
// rozliczenia (IncomeTaxRow): przy miesięcznych jest nim miesiąc, przy kwartalnych — wyróżnione podsumowanie po trzecim miesiącu.
public sealed partial class IncomeTaxViewModel
{
    private static readonly string[] PeriodColumns = ["PeriodRevenue", "PeriodCosts", "PeriodOtherRevenue", "PeriodOtherCosts", "PeriodIncome"];

    public bool IsQuarterly => data?.Mode == AdvancePaymentModes.Quarterly;

    private IncomeTaxTableRow[] PeriodRows(IncomeTaxYearResponse response)
    {
        var quarterly = response.Mode == AdvancePaymentModes.Quarterly;
        IncomeTaxMonthSummary[] MonthsOf(int period) => [.. response.Months.Where(x => x.Period <= period && x.Period > period - (quarterly ? 3 : 1))];
        // Starszy serwer nie podaje miesięcy — zostają same okresy rozliczenia.
        if (response.Months.Length == 0) return [.. response.Periods.Select(x => PeriodRow(x, [], quarterly))];
        var rows = new List<IncomeTaxTableRow>();
        foreach (var month in response.Months)
        {
            var settled = response.Periods.FirstOrDefault(x => x.Values.Period == month.Period);
            if (quarterly || settled is null) rows.Add(MonthRow(month));
            if (settled is not null) rows.Add(PeriodRow(settled, MonthsOf(month.Period), quarterly));
        }
        return [.. rows];
    }

    private IncomeTaxTableRow MonthRow(IncomeTaxMonthSummary month) => new(Periods, month, column => column switch
    {
        "Period" => new PeriodCell(month.Period * 10, ClosedPeriodAreas.Month(month.Period)),
        "Share" => Shares([month]),
        "State" => StateOf(month),
        "Revenue" => month.ToDate?.Revenue,
        "Costs" => month.ToDate?.Costs,
        "OtherRevenue" => month.ToDate?.OtherRevenue,
        "OtherCosts" => month.ToDate?.OtherCosts,
        "InventoryDifference" => month.ToDate?.InventoryDifference,
        "Income" => month.ToDate?.Income,
        _ => PeriodAmount(month.Values, column)
    });

    private static object? PeriodAmount(IncomeTaxMonthAmounts? x, string column) => column switch
    {
        "PeriodRevenue" => x?.Revenue,
        "PeriodCosts" => x?.Costs,
        "PeriodOtherRevenue" => x?.OtherRevenue,
        "PeriodOtherCosts" => x?.OtherCosts,
        "PeriodIncome" => x?.Income,
        _ => null
    };

    private static IncomeTaxMonthAmounts Sum(IncomeTaxMonthSummary[] months) => months.Select(x => x.Values).OfType<IncomeTaxMonthAmounts>().Aggregate(
        new IncomeTaxMonthAmounts(0, 0, 0, 0, 0, 0), (sum, x) => new(sum.Revenue + x.Revenue, sum.Costs + x.Costs, sum.OtherRevenue + x.OtherRevenue, sum.OtherCosts + x.OtherCosts, 0, sum.Income + x.Income));

    // Udział zmieniony w trakcie kwartału — oba, po kolei.
    private static string? Shares(IncomeTaxMonthSummary[] months) =>
        months.Where(x => x.Values is not null).Select(x => OwnerTaxRules.ShareText(x.ShareNumerator, x.ShareDenominator)).Distinct().ToArray() is { Length: > 0 } shares ? string.Join(", ", shares) : null;

    private string StateOf(IncomeTaxMonthSummary month) => month.State switch
    {
        IncomeTaxMonthStates.NoTurnover => "bez obrotów",
        IncomeTaxMonthStates.Later => "jeszcze nie rozliczany",
        IncomeTaxMonthStates.OtherForm => $"poza zaliczkami: {IncomeTaxForms.Label(month.Form!)}",
        IncomeTaxMonthStates.NoForm => "nie ustalono formy opodatkowania",
        IncomeTaxMonthStates.NoShare => "bez udziału w firmie",
        _ => IsQuarterly ? $"zaliczka za {QuarterName(month.Period)}" : ""
    };

    private static int QuarterEnd(int period) => period / 100 * 100 + (period % 100 + 2) / 3 * 3;
    private static string QuarterName(int period) => PeriodName(QuarterEnd(period), AdvancePaymentModes.Quarterly);

    // --- Zaznaczony miesiąc bez własnej zaliczki ---

    private IncomeTaxMonthSummary? SelectedMonth => IsPeriods ? current?.Item as IncomeTaxMonthSummary : null;
    public IncomeTaxTableRow? QuarterRow => SelectedMonth is { } month && IsQuarterly ? rows.FirstOrDefault(x => x.Item is IncomeTaxRow row && row.Values.Period == QuarterEnd(month.Period)) : null;

    public void ShowQuarter()
    {
        if (QuarterRow is not { } quarter) return;
        Current = quarter;
        TableRows.Select(rows, quarter);
    }

    // Księga, z której wynika wiersz: okres rozliczenia — od początku roku, sam miesiąc — tylko ten miesiąc.
    public (int From, int To)? LedgerRange => Row?.Values.Period is { } period ? (period / 100 * 100 + 1, period)
        : SelectedMonth is { Values: not null } month ? (month.Period, month.Period) : null;

    private string MonthTitle => SelectedMonth is { } month ? $"Kwoty za {ClosedPeriodAreas.Month(month.Period)}" : "";

    private IncomeTaxStep[] MonthSteps
    {
        get
        {
            if (SelectedMonth is not { Values: { } values, ToDate: { } toDate } month) return [];
            var steps = new List<IncomeTaxStep>();
            if (month.ShareNumerator != month.ShareDenominator) steps.Add(new("Udział podatnika", OwnerTaxRules.ShareText(month.ShareNumerator, month.ShareDenominator)));
            Add(values, "", "za miesiąc");
            Add(toDate, " od początku roku", "od początku roku");
            return [.. steps];

            void Add(IncomeTaxMonthAmounts x, string suffix, string result)
            {
                steps.Add(new("Przychody z księgi" + suffix, Zloty(x.Revenue)));
                steps.Add(new("Koszty z księgi" + suffix, "− " + Zloty(x.Costs)));
                if (x.OtherRevenue != 0) steps.Add(new("Inne przychody i dane otwarcia" + suffix, Zloty(x.OtherRevenue)));
                if (x.OtherCosts != 0) steps.Add(new("Inne koszty i dane otwarcia" + suffix, "− " + Zloty(x.OtherCosts)));
                if (x.InventoryDifference != 0) steps.Add(new("Różnica spisów z natury", Zloty(x.InventoryDifference)));
                steps.Add(new((x.Income < 0 ? "Strata " : "Dochód ") + result, Zloty(x.Income), true));
            }
        }
    }

    private string MonthInfo => SelectedMonth is not { } month ? "" : month.State switch
    {
        IncomeTaxMonthStates.OtherForm => $"W tym miesiącu forma opodatkowania to „{IncomeTaxForms.Label(month.Form!)}” — miesiąc nie wchodzi do zaliczek liczonych na tym ekranie.",
        IncomeTaxMonthStates.NoForm => "Na ten miesiąc nie ustalono formy opodatkowania (Ustawienia firmy → Podatki).",
        IncomeTaxMonthStates.Later => "Tego miesiąca jeszcze się nie rozlicza.",
        IncomeTaxMonthStates.NoShare => "W tym miesiącu podatnik nie ma udziału w firmie (karta własnej firmy → Kontakty → Właściciel).",
        _ when QuarterRow is not null => $"Zaliczkę wpłaca się za {QuarterName(month.Period)}. Jej obliczenie pokazuje operacja „Obliczenie kwartału” albo zaznaczenie wiersza kwartału.",
        _ => ""
    };

    // --- Wpłata w wierszu miesiąca: komórka mówi, gdzie ją wpisać ---

    private Func<object, string, string?>? cellLock;
    public Func<object, string, string?> CellLock => cellLock ??= PaymentLock;

    private string? PaymentLock(object row, string column) => row is not IncomeTaxTableRow { Item: IncomeTaxMonthSummary month } || column is not ("Paid" or "PaidOn" or "PaymentNotes") ? null
        : IsQuarterly && month.State is not (IncomeTaxMonthStates.OtherForm or IncomeTaxMonthStates.NoForm)
            ? all.Any(x => x.Item is IncomeTaxRow quarter && quarter.Values.Period == QuarterEnd(month.Period))
                ? $"Zaliczkę wpłaca się za kwartał — wpisz ją w wierszu „{QuarterName(month.Period)}”."
                : $"{QuarterName(month.Period)} nie jest jeszcze rozliczany."
        : $"Za {ClosedPeriodAreas.Month(month.Period)} nie ma zaliczki: {(StateOf(month) is { Length: > 0 } state ? state : "obliczenie jest wstrzymane")}.";

    // --- Liczba wierszy i suma w arkuszu: kwartał nie liczy się drugi raz ---

    public override string CountText
    {
        get
        {
            if (!IsPeriods || data?.Months is not { Length: > 0 }) return base.CountText;
            var quarters = rows.Count(x => x.IsSummary);
            return TableCounts.Text("Miesiące", TableCounts.Local(rows.Length - quarters, all.Count(x => !x.IsSummary)), rows.Length - quarters, false) + (quarters > 0 ? $" · kwartały: {quarters}" : "");
        }
    }

    // Suma kwot „za okres”: miesiące, a gdy filtr zostawił same kwartały — kwartały. Kwoty narastająco i zaliczek się nie sumuje.
    public static (IReadOnlyDictionary<string, decimal>? Totals, string Label) SheetTotals(TableColumn[] columns, object[] rows)
    {
        var shown = columns.Where(x => PeriodColumns.Contains(x.Id)).ToArray();
        IncomeTaxTableRow[] all = [.. rows.OfType<IncomeTaxTableRow>()], months = [.. all.Where(x => !x.IsSummary)];
        return shown.Length == 0 ? (null, "") : months.Length > 0 ? (TableSheets.Sum(shown, months), "Razem (miesiące)") : (TableSheets.Sum(shown, all), "Razem (kwartały)");
    }
}
