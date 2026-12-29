using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §11.7: zestawienie 12 miesięcy jest zgodne z księgą i z obliczeniem zaliczek — miesięcznych i kwartalnych. Kwoty fikcyjne.
public sealed class IncomeTaxMonthsTests
{
    private static readonly IncomeTaxOwner Single = new(1, "Jan Fikcyjny", []);
    private static IncomeTaxFirmTerms[] Firm(string mode, int from = 202601) => [new(from, IncomeTaxForms.Scale, mode)];

    // Nierówne kwoty, strata w marcu, luty i maj bez obrotów.
    private static readonly IncomeTaxMonth[] Book =
    [
        new(202601, 20_000.01m, 5_000.50m), new(202603, 1_000.10m, 9_000.33m), new(202604, 40_000.07m, 10_000.01m),
        new(202606, 33_333.33m, 11_111.11m), new(202607, 50_000m, 20_000m)
    ];

    private static IncomeTaxSource Source(string mode, IncomeTaxOwner[]? owners = null, IncomeTaxFirmTerms[]? firm = null, int last = 202607, int contact = 1,
        IncomeTaxAdjustmentAmount[]? adjustments = null, KpirInventorySummary[]? inventories = null, IncomeTaxMonth[]? book = null, bool yearEnd = false) =>
        new(2026, last, contact, owners ?? [Single], firm ?? Firm(mode), book ?? Book, [], adjustments ?? [], [], 0, inventories ?? [], [new(202601, 2024, 90_000)], yearEnd);

    private static (IncomeTaxMonthSummary[] Months, IncomeTaxPeriod[] Periods, string? Problem) Year(IncomeTaxSource source)
    {
        var (problem, input) = IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, source);
        var periods = input is null ? [] : IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input);
        var months = IncomeTaxMonths.Build(source, periods);
        Assert.Equal(IncomeTaxSetup.MonthsOf(source.Year), months.Select(x => x.Period)); // zawsze 12 miesięcy
        return (months, periods, problem);
    }

    // Każdy okres zaliczki ma dokładnie te kwoty, które dają jego miesiące.
    private static void AgreesWithPeriods(IncomeTaxMonthSummary[] months, IncomeTaxPeriod[] periods)
    {
        Assert.NotEmpty(periods);
        foreach (var x in periods)
        {
            var counted = months.Where(m => m.Period <= x.Period && m.Values is not null).ToArray();
            Assert.Equal((x.Revenue, x.Costs, x.OtherRevenue, x.OtherCosts), (counted.Sum(m => m.Values!.Revenue), counted.Sum(m => m.Values!.Costs),
                counted.Sum(m => m.Values!.OtherRevenue), counted.Sum(m => m.Values!.OtherCosts)));
            Assert.Equal(x.Income, counted.Sum(m => m.Values!.Income) + x.InventoryDifference);
            if (counted[^1].Period == x.Period) Assert.Equal((x.Income, x.InventoryDifference), (counted[^1].ToDate!.Income, counted[^1].ToDate!.InventoryDifference));
        }
    }

    [Theory]
    [InlineData(AdvancePaymentModes.Monthly, 7)]
    [InlineData(AdvancePaymentModes.Quarterly, 3)]
    [InlineData(AdvancePaymentModes.Simplified, 7)]
    public void MonthsAreTheSame_ForEveryAdvanceMode_AndAgreeWithBook(string mode, int settled)
    {
        var (months, periods, problem) = Year(Source(mode));
        Assert.Null(problem);
        Assert.Equal(settled, periods.Length);
        AgreesWithPeriods(months, periods);
        foreach (var month in months.Where(x => x.Period <= 202607))
        {
            var book = Book.SingleOrDefault(x => x.Period == month.Period) ?? new(month.Period, 0, 0);
            Assert.Equal((book.Revenue, book.Costs, book.Revenue - book.Costs), (month.Values!.Revenue, month.Values.Costs, month.Values.Income));
        }
        Assert.Equal(-8_000.23m, months[2].Values!.Income); // strata miesiąca, a od początku roku dochód
        Assert.Equal(6_999.28m, months[2].ToDate!.Income);
        Assert.Equal([IncomeTaxMonthStates.NoTurnover, IncomeTaxMonthStates.NoTurnover], new[] { months[1].State, months[4].State });
        Assert.Equal((0m, months[0].ToDate!.Income), (months[1].Values!.Income, months[1].ToDate!.Income));
        Assert.All(months.Where(x => x.Period > 202607), x => Assert.Equal((IncomeTaxMonthStates.Later, null, null), (x.State, x.Values, x.ToDate)));
        Assert.Equal(Year(Source(AdvancePaymentModes.Monthly)).Months, months);
    }

    // Trzech wspólników po 1/3, od kwietnia udziały się zmieniają: zaokrąglenia miesięcy nie zmieniają kwoty okresu.
    [Theory]
    [InlineData(AdvancePaymentModes.Monthly)]
    [InlineData(AdvancePaymentModes.Quarterly)]
    public void SharesOfPartners_ChangedDuringYear(string mode)
    {
        IncomeTaxOwner Partner(int id, int numerator, int denominator) => new(id, "Wspólnik " + id, [new(202601, 1, 3), new(202604, numerator, denominator)]);
        IncomeTaxOwner[] owners = [Partner(1, 1, 2), Partner(2, 1, 2), Partner(3, 0, 1)];
        foreach (var owner in owners)
        {
            var (months, periods, problem) = Year(Source(mode, owners, contact: owner.ContactId));
            Assert.Null(problem);
            AgreesWithPeriods(months, periods);
            Assert.Equal((1, 3), (months[2].ShareNumerator, months[2].ShareDenominator));
        }
        var third = Year(Source(mode, owners, contact: 3)).Months;
        Assert.Equal((IncomeTaxMonthStates.NoShare, 0m, third[2].ToDate!.Income), (third[3].State, third[3].Values!.Income, third[3].ToDate!.Income));
        Assert.InRange(Year(Source(mode, owners)).Months[3].Values!.Revenue, 20_000.03m, 20_000.04m); // połowa kwietnia
    }

    // Ryczałt do marca, od kwietnia skala: cały rok jest widoczny, a zaliczki obejmują tylko miesiące skali.
    [Theory]
    [InlineData(AdvancePaymentModes.Monthly)]
    [InlineData(AdvancePaymentModes.Quarterly)]
    public void FormChangedDuringYear(string mode)
    {
        IncomeTaxFirmTerms[] firm = [new(202601, IncomeTaxForms.LumpSum, null), new(202604, IncomeTaxForms.Scale, mode)];
        var (months, periods, _) = Year(Source(mode, firm: firm, book: [.. Book.Where(x => x.Period >= 202604)]));
        Assert.All(months[..3], x => Assert.Equal((IncomeTaxMonthStates.OtherForm, IncomeTaxForms.LumpSum, null), (x.State, x.Form, x.Values)));
        Assert.Equal(30_000.06m, months[3].ToDate!.Income);
        AgreesWithPeriods(months, periods);

        // Ustawienie dopiero od kwietnia — wcześniejszych miesięcy program nie dopisuje do żadnej formy.
        Assert.All(Year(Source(mode, firm: Firm(mode, 202604), book: [.. Book.Where(x => x.Period >= 202604)])).Months[..3], x => Assert.Equal((IncomeTaxMonthStates.NoForm, null), (x.State, x.Values)));
        // Skala zmieniona na podatek liniowy wstrzymuje zaliczki, ale miesiące nadal widać.
        var (blocked, none, problem) = Year(Source(mode, firm: [.. Firm(mode), new(202605, IncomeTaxForms.Linear, mode)]));
        Assert.NotNull(problem);
        Assert.Empty(none);
        Assert.Equal(Year(Source(mode)).Months.Select(x => x.ToDate), blocked.Select(x => x.ToDate));
    }

    // Dane otwarcia i kwoty spoza firmy należą do miesiąca, w którym je wpisano; różnica spisów — tylko do okresu zakończonego spisem.
    [Fact]
    public void AdjustmentsAndInventories()
    {
        KpirInventorySummary Inventory(DateOnly date, string reason, decimal total) => new(date.DayNumber, date, reason, null, 1, total, 0, total, null, "");
        KpirInventorySummary[] inventories = [Inventory(new(2026, 1, 1), KpirInventoryReasons.YearStart, 1_000), Inventory(new(2026, 3, 31), KpirInventoryReasons.Monthly, 4_000), Inventory(new(2026, 5, 31), KpirInventoryReasons.Monthly, 500)];
        IncomeTaxAdjustmentAmount[] adjustments = [new(202602, TaxAdjustmentKinds.OtherRevenue, 700), new(202604, TaxAdjustmentKinds.OpeningCosts, 300)];
        var (months, periods, _) = Year(Source(AdvancePaymentModes.Monthly, adjustments: adjustments, inventories: inventories));
        AgreesWithPeriods(months, periods);
        Assert.Equal((IncomeTaxMonthStates.Counted, 700m, 700m), (months[1].State, months[1].Values!.OtherRevenue, months[1].Values!.Income));
        Assert.Equal((3_000m, 0m, -500m), (months[2].ToDate!.InventoryDifference, months[3].ToDate!.InventoryDifference, months[4].ToDate!.InventoryDifference));
        Assert.Equal((-8_000.23m, 0m), (months[2].Values!.Income, months[2].Values!.InventoryDifference));
        // Przy kwartalnych spis z maja nie kończy okresu, więc go nie ma — jak w obliczeniu zaliczki.
        (months, periods, _) = Year(Source(AdvancePaymentModes.Quarterly, adjustments: adjustments, inventories: inventories));
        AgreesWithPeriods(months, periods);
        Assert.Equal((3_000m, 0m), (months[2].ToDate!.InventoryDifference, months[4].ToDate!.InventoryDifference));
    }

    [Fact]
    public void WithoutTaxpayer_NothingIsShown() =>
        Assert.Empty(IncomeTaxMonths.Build(Source(AdvancePaymentModes.Monthly, contact: 99), []));
}
