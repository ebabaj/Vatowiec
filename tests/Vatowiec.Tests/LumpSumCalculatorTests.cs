using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §4.3: przykłady wzorcowe A–E i przypadki brzegowe ryczałtu. Kwoty fikcyjne.
public sealed class LumpSumCalculatorTests
{
    private static LumpSumMonth M(int period, params (decimal Rate, decimal Amount)[] amounts) => new(period, [.. amounts.Select(x => new LumpSumAmount(x.Rate, x.Amount))]);

    private static IncomeTaxContribution Zus(string kind, int month, decimal amount) => new(new DateOnly(2026, month, 15), kind, amount);

    private static LumpSumInput Input(int last, LumpSumMonth[] months, int year = 2026, string mode = AdvancePaymentModes.Monthly, LumpSumRent[]? rents = null,
        bool joint = false, IncomeTaxContribution[]? contributions = null, LumpSumAdjustmentAmount[]? adjustments = null, IncomeTaxPaymentAmount[]? payments = null,
        decimal loss = 0, IncomeTaxProblem[]? problems = null) =>
        new(year, mode, year * 100 + 1, year * 100 + last, months, rents ?? [], joint, contributions ?? [], adjustments ?? [], payments ?? [], loss, problems);

    [Fact]
    public void ExampleA_TwoRatesSplitContributions_T004()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (8.5m, 100_000), (5.5m, 50_000))],
            contributions: [Zus(SocialContributionKinds.Social, 1, 15_000), Zus(SocialContributionKinds.Health, 1, 6_000)])).Single();
        Assert.Equal([(8.5m, 66.67m, 10_000m, 2_000m, 88_000m, 7_480m), (5.5m, 33.33m, 5_000m, 1_000m, 44_000m, 2_420m)],
            x.Rows.Select(r => (r.Rate, r.Percent, r.Social, r.Health, r.TaxBase, r.Tax)));
        Assert.Equal((150_000m, 15_000m, 3_000m, 132_000m, 9_900m, 9_900m), (x.Revenue, x.SocialDeduction, x.HealthDeduction, x.TaxBase, x.Tax, x.ToPay!.Value));
    }

    [Theory]
    [InlineData(2026, false, false, 12_250)]
    [InlineData(2026, true, false, 11_050)]
    [InlineData(2026, false, true, 12_250)]
    [InlineData(2027, false, true, 13_000)]
    public void ExampleB_PrivateRentThreshold(int year, bool joint, bool related, int expected)
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(12, [], year, rents: [new(new(year, 3, 10), 90_000, related), new(new(year, 9, 10), 40_000, related)], joint: joint));
        Assert.Equal(7_650m, x[2].Tax);
        Assert.Equal(expected, x[^1].Tax);
        Assert.Equal(expected, x.Sum(p => p.Due!.Value));
        Assert.Equal((0m, 130_000m), (x[^1].BusinessRevenue, x[^1].RentRevenue));
    }

    [Fact]
    public void ExampleB_RelatedPartyExcessFollowsOrderOfReceipt()
    {
        // Pierwsze 100 000 zł to najem od podmiotu powiązanego (w progu), nadwyżka — od innego najemcy: 12,5%, nie 15%.
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(12, [], 2027, rents: [new(new(2027, 9, 10), 30_000), new(new(2027, 3, 10), 100_000, true)]))[^1];
        Assert.Equal([(12.5m, 30_000m), (8.5m, 100_000m)], x.Rows.Select(r => (r.Rate, r.Revenue)));
    }

    [Fact]
    public void ExampleC_HealthOnlyFromBusiness()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (3, 60_000))], rents: [new(new(2026, 1, 5), 40_000)],
            contributions: [Zus(SocialContributionKinds.Social, 1, 10_000), Zus(SocialContributionKinds.Health, 1, 4_000)])).Single();
        Assert.Equal([(LumpSumSources.Business, 6_000m, 2_000m, 52_000m, 1_560m), (LumpSumSources.Rent, 4_000m, 0m, 36_000m, 3_060m)],
            x.Rows.Select(r => (r.Source, r.Social, r.Health, r.TaxBase, r.Tax)));
        Assert.Equal(4_620m, x.Tax);
    }

    [Fact]
    public void ExampleD_CorrectionLargerThanRevenueCarriesForward()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(3, [M(202601, (12, 10_000)), M(202602, (12, -15_000)), M(202603, (12, 20_000))], payments: [new(202601, 1_200)]));
        Assert.Equal([1_200m, 0m, 1_800m], x.Select(p => p.Tax));
        Assert.Equal([1_200m, 0m, 600m], x.Select(p => p.Due!.Value));
        Assert.Equal([1_200m, 0m, 600m], x.Select(p => p.ToPay!.Value));
        Assert.Contains(x[1].Info, t => t.Contains("ujemny"));
    }

    [Fact]
    public void ExampleE_PartnersShareRoundedOnce()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (17, 85_001)) with { ShareNumerator = 1, ShareDenominator = 2 }])).Single();
        Assert.Equal((42_500.50m, 42_501m, 7_225.17m, 7_225m), (x.Rows[0].Revenue, x.Rows[0].TaxBase, x.Rows[0].Tax, x.Tax));
        // Jedna trzecia z trzech miesięcy po 100 zł to dokładnie 100 zł, nie 3 × 33,33.
        var thirds = Enumerable.Range(1, 3).Select(m => M(202600 + m, (3, 100)) with { ShareNumerator = 1, ShareDenominator = 3 }).ToArray();
        Assert.Equal(100m, LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(3, thirds))[^1].BusinessRevenue);
    }

    [Fact]
    public void SplitRemainderGoesToLastRateAndSumsExactly()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (8.5m, 100), (5.5m, 100), (3, 100))], contributions: [Zus(SocialContributionKinds.Social, 1, 100)])).Single();
        Assert.Equal([33.33m, 33.33m, 33.34m], x.Rows.Select(r => r.Social));
    }

    [Fact]
    public void DeductionsNeverExceedRevenueAndUnusedPartWaitsForNextPeriods()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2, [M(202601, (12, 1_000)), M(202602, (12, 9_000))], loss: 500,
            contributions: [Zus(SocialContributionKinds.Social, 1, 2_000), Zus(SocialContributionKinds.Health, 1, 1_000)]));
        Assert.Equal((500m, 500m, 0m, 0m), (x[0].LossDeduction, x[0].SocialDeduction, x[0].HealthDeduction, x[0].Tax));
        // 10 000 − 500 − 2 000 − 500 = 7 000 · 12% = 840.
        Assert.Equal((500m, 2_000m, 500m, 840m), (x[1].LossDeduction, x[1].SocialDeduction, x[1].HealthDeduction, x[1].Tax));
    }

    [Fact]
    public void UnpaidInvoicesChangeBusinessRowsProportionallyAfterDeductions()
    {
        LumpSumAdjustmentAmount[] increase = [new(202601, LumpSumAdjustmentKinds.UnpaidLiability, 300)];
        var up = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (8.5m, 2_000), (3, 1_000))], rents: [new(new(2026, 1, 2), 500)], adjustments: increase)).Single();
        Assert.Equal([200m, 100m, 0m], up.Rows.Select(r => r.Unpaid));
        Assert.Equal((300m, 0m), (up.UnpaidIncrease, up.UnpaidDecrease));
        var down = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (8.5m, 2_000), (3, 1_000))],
            adjustments: [new(202601, LumpSumAdjustmentKinds.UnpaidReceivable, 4_000)])).Single();
        Assert.Equal((0m, 3_000m), (down.Tax, down.UnpaidDecrease));
        Assert.Contains(down.Info, t => t.Contains("kolejne okresy"));
        var none = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [], adjustments: increase)).Single();
        Assert.Null(none.Due);
        Assert.Single(none.Blocking);
    }

    [Fact]
    public void QuarterlyPaymentsAndOpeningData()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(6, [M(202601, (12, 10_000)), M(202603, (12, 10_000)), M(202605, (12, 10_000))],
            mode: AdvancePaymentModes.Quarterly, payments: [new(202603, 2_000)]));
        Assert.Equal([202603, 202606], x.Select(p => p.Period));
        Assert.Equal([2_400m, 1_200m], x.Select(p => p.Due!.Value));
        Assert.Equal((2_000m, 1_600m, new DateOnly(2026, 7, 20)), (x[1].PaidEarlier, x[1].ToPay!.Value, x[1].DueDate));
        // Wdrożenie w maju: przychody i ryczałt sprzed wdrożenia wchodzą do sumy roku.
        var opened = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(5, [M(202605, (12, 10_000))], adjustments:
            [new(202604, LumpSumAdjustmentKinds.OpeningRevenue, 40_000, 12), new(202604, LumpSumAdjustmentKinds.OpeningDue, 4_800)]));
        Assert.Equal((6_000m, 1_200m), (opened[^1].Tax, opened[^1].Due!.Value));
    }

    [Fact]
    public void ProblemStopsThisAndLaterPeriods()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(3, [M(202601, (12, 100))], problems: [new(202602, "Przeszkoda")]));
        Assert.NotNull(x[0].Due);
        Assert.Null(x[1].Due);
        Assert.Null(x[2].ToPay);
        Assert.Contains("02.2026", x[2].Blocking.Single());
    }

    [Fact]
    public void RulesExistOnlyForVerifiedYears()
    {
        Assert.Equal(Enumerable.Range(2018, 10), TaxRuleBook.BuiltIn.Years(IncomeTaxForms.LumpSum));
        Assert.Null(TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, 202801));
        Assert.Throws<ArgumentException>(() => LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [], 2028)));
        Assert.Equal([17m, 15m, 14m, 12.5m, 12m, 10m, 8.5m, 5.5m, 3m], TaxRuleBook.BuiltIn.LumpSumRates(202601).Where(x => x.Evidence).Select(x => x.Rate));
    }

    // Przegląd 98c977d, R05: grosze do podziału na kilka stawek — żadna nie dostaje odliczenia z przeciwnym znakiem.
    [Fact]
    public void SplitOfFewCentsNeverReversesSign()
    {
        var x = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, Input(1, [M(202601, (12, 100.49m), (8.5m, 100.49m), (5.5m, 100.49m), (3, 100.49m))],
            contributions: [Zus(SocialContributionKinds.Social, 1, 0.02m)])).Single();
        Assert.All(x.Rows, r => Assert.True(r.Social >= 0));
        Assert.Equal(0.02m, x.Rows.Sum(r => r.Social));
        Assert.Equal(0.02m, x.SocialDeduction);
    }
}
