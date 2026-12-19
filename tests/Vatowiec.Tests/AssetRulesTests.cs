using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-087: klasyfikacja KŚT, Wykaz stawek, zestawy „Środki trwałe” i plan amortyzacji z przykładami z §4.1.
public sealed class AssetRulesTests
{
    private static TaxRuleSet Set(int period) => TaxRuleBook.BuiltIn.For(AssetRules.Form, period)!;

    [Fact]
    public void Classification_IsCompleteAndRatesPointToIt()
    {
        Assert.Equal((10, 56, 308), (FixedAssetClasses.All.Count(x => x.Symbol.Length == 1), FixedAssetClasses.All.Count(x => x.Symbol.Length == 2), FixedAssetClasses.All.Count(x => x.Symbol.Length == 3)));
        Assert.All(FixedAssetClasses.All.Where(x => x.Symbol.Length > 1), x => Assert.NotNull(FixedAssetClasses.Find(x.Symbol[..^1])));
        Assert.Equal(143, FixedAssetClasses.StatutoryRates.Length);
        Assert.All(FixedAssetClasses.StatutoryRates, x => Assert.NotNull(FixedAssetClasses.Find(x.Symbol)));
        Assert.True(FixedAssetClasses.IsKind(" 741 "));
        Assert.False(FixedAssetClasses.IsKind("74"));
        Assert.Contains(FixedAssetClasses.Search("741"), x => x.Name.StartsWith("Samochody osobowe", StringComparison.Ordinal));
    }

    // Najdokładniejsza pozycja Wykazu: rodzaj przed grupą; dwie pozycje jednego symbolu — wybór użytkownika.
    [Theory]
    [InlineData("741", new[] { 20.0 })]
    [InlineData("431", new[] { 7.0 })]
    [InlineData("803", new[] { 14.0 })]
    [InlineData("805", new[] { 10.0 })]
    [InlineData("800", new[] { 20.0 })] // grupa 8
    [InlineData("103", new[] { 10.0 })]
    public void Rates_MostSpecificSymbol(string symbol, double[] rates) =>
        Assert.Equal(rates.Select(x => (decimal)x), FixedAssetClasses.Rates(Set(202601), symbol).Select(x => x.Rate));

    [Fact]
    public void Rates_TwoPositionsOfSymbolAndNoneOutsideList()
    {
        Assert.Equal(2, FixedAssetClasses.Rates(Set(202601), "662").Length);
        Assert.Equal([10m], FixedAssetClasses.Rates(Set(202601), "010").Select(x => x.Rate));
        Assert.Empty(FixedAssetClasses.Rates(Set(202601), "030")); // grunty
        Assert.Empty(FixedAssetClasses.Rates(Set(202001), "741")); // zestaw 2019–2025 nie ma Wykazu
    }

    [Fact]
    public void Sets_LimitsOfPeriodAndMissingYears()
    {
        Assert.Null(TaxRuleBook.BuiltIn.For(AssetRules.Form, 201812));
        Assert.Null(TaxRuleBook.BuiltIn.For(AssetRules.Form, 202801));
        Assert.Equal([150_000m, 100_000m, 100_000m], new[] { 202512, 202601, 202701 }.Select(x => Set(x).Constant(AssetRules.OtherCar)!.Value));
        Assert.Equal([null, 213_000m, 219_000m], new[] { 202512, 202601, 202701 }.Select(x => Set(x).Constant(AssetRules.DeMinimis)));
    }

    [Fact]
    public void Validator_AssetSetHasOnlyNumbersAndKnownSymbols()
    {
        string[] Problems(Func<TaxRuleSet, TaxRuleSet> change) => [.. TaxRuleValidator.Validate(change(Set(202701))).Select(x => x.ToString())];
        Assert.Empty(Problems(x => x));
        Assert.Contains(Problems(x => x with { Rates = [.. x.Rates, new(10, "Moje", Symbol: "999")] }), x => x.Contains("symbol KŚT"));
        Assert.Contains(Problems(x => x with { Steps = [new("A", TaxRuleActions.Deduct, "1")] }), x => x.Contains("tylko parametry i stawki"));
        Assert.Contains(Problems(x => x with { Parameters = [.. x.Parameters.Where(p => p.Name != AssetRules.OtherCar)] }), x => x.Contains(AssetRules.OtherCar));
        Assert.Contains(Problems(x => x with { Parameters = [.. x.Parameters, new("moj", "przychod * 2")] }), x => x.Contains("nieznana nazwa"));
        Assert.Contains(Problems(x => x with { Parameters = [.. x.Parameters, new("moj", "1 / 0")] }), x => x.Contains("liczbę nieujemną"));
    }

    // --- Plan amortyzacji (§4.1) ---

    private static AssetTerms Linear(decimal rate, int from = 202601) => new(from, DepreciationMethods.Linear, rate);
    private static AssetPlan Plan(decimal value, AssetTerms terms, int entry = 202601, DepreciationChange[]? changes = null, DepreciationPause[]? pauses = null,
        DepreciationBooked[]? booked = null, DepreciationEnd? end = null, decimal? car = null, decimal subsidy = 0) =>
        DepreciationCalculator.Calculate(new(entry, value, [terms], changes, pauses, booked, end, car, subsidy));
    private static decimal Year(AssetPlan plan, int year) => plan.Rows.Where(x => x.Period / 100 == year).Sum(x => x.Amount);

    [Fact]
    public void Linear_FromNextMonthUntilValue()
    {
        var plan = Plan(36_000, Linear(20));
        Assert.Equal((60, 202602, 203101), (plan.Rows.Length, plan.Rows[0].Period, plan.Rows[^1].Period));
        Assert.All(plan.Rows, x => Assert.Equal((600m, 600m), (x.Amount, x.Cost)));
        Assert.Equal((36_000m, 0m), (plan.Rows[^1].Total, plan.Rows[^1].Net));
    }

    [Fact]
    public void Linear_LastWriteOffBalances()
    {
        var plan = Plan(13_050, Linear(14, 201906), 201906);
        Assert.Equal((86, 201907, 202608), (plan.Rows.Length, plan.Rows[0].Period, plan.Rows[^1].Period));
        Assert.All(plan.Rows[..85], x => Assert.Equal(152.25m, x.Amount));
        Assert.Equal(108.75m, plan.Rows[^1].Amount);
    }

    [Fact]
    public void Declining_SwitchesToLinear()
    {
        var plan = Plan(48_000, new(202603, DepreciationMethods.Declining, 20, 2), 202603);
        Assert.Equal([14_400m, 13_440m, 9_600m, 9_600m, 960m], Enumerable.Range(2026, 5).Select(x => Year(plan, x)));
    }

    [Fact]
    public void Car_CostOnlyToLimit()
    {
        var plan = Plan(200_000, Linear(20), car: 100_000);
        Assert.Equal((3_333.33m, 1_666.67m), (plan.Rows[0].Amount, plan.Rows[0].Cost));
        Assert.Equal((200_000m, 100_000m, 60), (plan.Rows.Sum(x => x.Amount), plan.Rows.Sum(x => x.Cost), plan.Rows.Length));
        // Samochód w granicach limitu jest kosztem w całości.
        Assert.All(Plan(90_000, Linear(20), car: 100_000).Rows, x => Assert.Equal(x.Amount, x.Cost));
    }

    [Fact]
    public void Improvement_RaisesWriteOffFromNextMonth()
    {
        var plan = Plan(60_000, Linear(14), 202512, changes: [new(202801, 15_000)]);
        Assert.Equal((700m, 875m), (plan.Rows[23].Amount, plan.Rows[24].Amount));
        Assert.Equal(202801, plan.Rows[24].Period);
        Assert.Equal((24 + 66 + 1, 450m, 75_000m), (plan.Rows.Length, plan.Rows[^1].Amount, plan.Rows[^1].Total));
    }

    // Stawka indywidualna: okres w miesiącach wychodzi dokładnie, grosze wyrównuje ostatnia rata.
    [Theory]
    [InlineData(7_000, 36, 194.44, 194.60)]
    [InlineData(10_000, 30, 333.33, 333.43)]
    public void Individual_ExactNumberOfMonths(int value, int months, double first, double last)
    {
        var plan = Plan(value, new(202601, DepreciationMethods.Individual, Months: months));
        Assert.Equal((months, (decimal)first, (decimal)last), (plan.Rows.Length, plan.Rows[0].Amount, plan.Rows[^1].Amount));
    }

    [Fact]
    public void Frequency_QuarterlyAndYearlyCoverOnlyMonthsInRegister()
    {
        var quarterly = Plan(36_000, Linear(20) with { Frequency = DepreciationFrequencies.Quarterly }, 202601);
        Assert.Equal([(202603, 1_200m), (202606, 1_800m)], quarterly.Rows[..2].Select(x => (x.Period, x.Amount)));
        var yearly = Plan(36_000, Linear(20) with { Frequency = DepreciationFrequencies.Yearly }, 202610);
        Assert.Equal([(202612, 1_200m), (202712, 7_200m)], yearly.Rows[..2].Select(x => (x.Period, x.Amount)));
        Assert.Equal(36_000m, yearly.Rows.Sum(x => x.Amount));
    }

    [Fact]
    public void OneOff_WholeValueOrRestFromNextYear()
    {
        var whole = Plan(8_000, new(202605, DepreciationMethods.OneOff, OneOffLimit: OneOffLimits.LowValue, OneOffPeriod: 202606), 202605);
        Assert.Equal((202606, 8_000m), whole.Rows.Select(x => (x.Period, x.Amount)).Single());
        var part = Plan(250_000, new(202605, DepreciationMethods.OneOff, 20, OneOffLimit: OneOffLimits.DeMinimis, OneOffAmount: 213_000, RestMethod: DepreciationMethods.Linear), 202605);
        Assert.Equal([(202605, 213_000m), (202701, 4_166.67m)], part.Rows[..2].Select(x => (x.Period, x.Amount)));
        Assert.Equal(250_000m, part.Rows.Sum(x => x.Amount));
        Assert.Contains("reszty wartości", Assert.Single(Plan(250_000, new(202605, DepreciationMethods.OneOff, 20, OneOffAmount: 213_000), 202605).Blocking));
    }

    [Fact]
    public void MissingData_WithholdsPlan()
    {
        Assert.Equal(["Uzupełnij wartość początkową.", "Podaj stawkę amortyzacji."], Plan(0, new(202601, DepreciationMethods.Linear)).Blocking);
        Assert.Contains("liczbę miesięcy", Assert.Single(Plan(1_000, new(202601, DepreciationMethods.Individual)).Blocking));
        Assert.Empty(Plan(50_000, new(202601, DepreciationMethods.None)).Rows);
    }

    [Fact]
    public void PausesAndSeason_SkipMonths()
    {
        var plan = Plan(36_000, Linear(20), pauses: [new(202604, 202606)]);
        Assert.Equal([202602, 202603, 202607], plan.Rows[..3].Select(x => x.Period));
        Assert.Equal(60, plan.Rows.Length);
        var open = Plan(36_000, Linear(20), pauses: [new(202604, null)]);
        Assert.Equal(2, open.Rows.Length);
        Assert.Contains("wstrzymane", Assert.Single(open.Info));
        // Sezon maj–wrzesień: roczna kwota na 5 miesięcy albo 1/12 w każdym miesiącu sezonu.
        var season = Linear(20) with { SeasonFrom = 5, SeasonTo = 9, SeasonFullRate = true };
        Assert.Equal((202605, 1_440m), Plan(36_000, season).Rows.Select(x => (x.Period, x.Amount)).First());
        Assert.Equal(600m, Plan(36_000, season with { SeasonFullRate = false }).Rows[0].Amount);
    }

    [Fact]
    public void Sale_LastWriteOffInMonthAndResidual()
    {
        var plan = Plan(36_000, Linear(20), end: new(202606, AssetEventKinds.Sale));
        Assert.Equal((6, 202606, AssetWriteOffKinds.Residual), (plan.Rows.Length, plan.Rows[^1].Period, plan.Rows[^1].Kind));
        Assert.Equal((33_000m, 33_000m, 36_000m), (plan.Rows[^1].Amount, plan.Rows[^1].Cost, plan.Rows[^1].Total));
        // Cele prywatne i wyjątki z art. 23: część niezamortyzowana bez kosztu.
        Assert.Equal(0m, Plan(36_000, Linear(20), end: new(202606, AssetEventKinds.PrivateUse)).Rows[^1].Cost);
        Assert.Equal(0m, Plan(36_000, Linear(20), end: new(202606, AssetEventKinds.Liquidation, true)).Rows[^1].Cost);
        // Samochód: limit minus odpisy w kosztach — 100 000 − 5 × 1 666,67 (art. 24 ust. 2a).
        var car = Plan(200_000, Linear(20), end: new(202606, AssetEventKinds.Sale), car: 100_000);
        Assert.Equal((183_333.35m, 91_666.67m, 100_000m), (car.Rows[^1].Amount, car.Rows[^1].Cost, car.Rows.Sum(x => x.Cost)));
        // Grunt: bez odpisów, przy sprzedaży wydatek jest kosztem.
        Assert.Equal((50_000m, 50_000m), Plan(50_000, new(202601, DepreciationMethods.None), end: new(202606, AssetEventKinds.Sale)).Rows.Select(x => (x.Amount, x.Cost)).Single());
    }

    [Fact]
    public void Opening_IsAcceptedAndPlanContinues()
    {
        var plan = Plan(13_050, Linear(14, 201906), 201906, booked: [new(202412, AssetWriteOffKinds.Opening, 10_048.50m, 10_048.50m)]);
        Assert.Equal((202501, 152.25m, 202608, 108.75m), (plan.Rows[1].Period, plan.Rows[1].Amount, plan.Rows[^1].Period, plan.Rows[^1].Amount));
        Assert.Equal((0m, 0m), (plan.Difference, plan.CostDifference));
    }

    [Fact]
    public void Booked_StayAndDifferenceIsShown()
    {
        DepreciationBooked[] booked = [new(202602, AssetWriteOffKinds.Regular, 600, 600), new(202603, AssetWriteOffKinds.Regular, 600, 600)];
        var same = Plan(36_000, Linear(20), booked: booked);
        Assert.Equal((0m, 60, true, false), (same.Difference, same.Rows.Length, same.Rows[1].Booked, same.Rows[2].Booked));
        // Faktura korygująca zmniejsza wartość od początku: 2 × 100 zł za dużo.
        var corrected = Plan(36_000, Linear(20), changes: [new(202601, -6_000)], booked: booked);
        Assert.Equal((-200m, -200m, 500m), (corrected.Difference, corrected.CostDifference, corrected.Rows[2].Amount));
        Assert.Equal(30_000m, corrected.Rows[^1].Total);
        // Korekta wyrównuje różnicę.
        Assert.Equal(0m, Plan(36_000, Linear(20), changes: [new(202601, -6_000)], booked: [.. booked, new(202603, AssetWriteOffKinds.Correction, -200, -200)]).Difference);
    }

    // Ryczałt: odpis bez kosztu zmniejsza to, co zostało; po powrocie do księgi koszt liczy się od następnego miesiąca.
    [Fact]
    public void LumpSumMonths_ReduceRestWithoutCost()
    {
        var plan = Plan(36_000, Linear(20), booked: [.. Enumerable.Range(2, 11).Select(m => new DepreciationBooked(202600 + m, AssetWriteOffKinds.Regular, 600, 0))]);
        Assert.Equal((202701, 600m, 600m), (plan.Rows[11].Period, plan.Rows[11].Amount, plan.Rows[11].Cost));
        Assert.Equal((36_000m, 29_400m), (plan.Rows.Sum(x => x.Amount), plan.Rows.Sum(x => x.Cost)));
    }

    // Zaokrąglenia kosztu samochodu nie narastają ponad limit także wtedy, gdy każdy miesiąc był zatwierdzony osobno.
    [Fact]
    public void Car_CostRoundingStaysWithinLimitWhenBooked()
    {
        var booked = new List<DepreciationBooked>();
        for (var i = 0; i < 60; i++)
        {
            var row = Plan(200_000, Linear(20), booked: [.. booked], car: 100_000).Rows.First(x => !x.Booked);
            booked.Add(new(row.Period, row.Kind, row.Amount, row.Cost));
        }
        Assert.Equal((200_000m, 100_000m), (booked.Sum(x => x.Amount), booked.Sum(x => x.Cost)));
    }

    [Fact]
    public void SubsidyAndBusinessShare_LimitCost()
    {
        Assert.Equal((600m, 450m), Plan(36_000, Linear(20), subsidy: 9_000).Rows.Select(x => (x.Amount, x.Cost)).First());
        Assert.Equal((600m, 240m), Plan(36_000, Linear(20) with { BusinessShare = 40 }).Rows.Select(x => (x.Amount, x.Cost)).First());
    }
}
