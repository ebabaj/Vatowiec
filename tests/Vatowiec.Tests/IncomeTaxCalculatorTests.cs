using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §8: przykłady wzorcowe A–H i przypadki brzegowe zaliczek na podatek dochodowy. Kwoty fikcyjne.
public sealed class IncomeTaxCalculatorTests
{
    // Dochody narastająco zamienione na miesięczne przychody albo koszty.
    private static IncomeTaxMonth[] Months(int year, params decimal[] cumulative) =>
        [.. cumulative.Select((x, i) =>
        {
            var income = x - (i == 0 ? 0 : cumulative[i - 1]);
            return new IncomeTaxMonth(year * 100 + i + 1, Math.Max(0, income), Math.Max(0, -income));
        })];

    private static IncomeTaxMonth[] Single(int period, decimal income) => [new(period, income, 0)];

    private static IncomeTaxContribution Social(int year, int month, decimal amount) =>
        new(new DateOnly(year, month, 15), SocialContributionKinds.Social, amount);

    private static IncomeTaxContribution Health(int year, int month, decimal amount, string treatment = SocialContributionTreatments.Deduct) =>
        new(new DateOnly(year, month, 15), SocialContributionKinds.Health, amount, treatment);

    private static IncomeTaxInput Input(int year, int last, IncomeTaxMonth[] months, string form = IncomeTaxForms.Scale,
        string mode = AdvancePaymentModes.Monthly, IncomeTaxContribution[]? contributions = null, IncomeTaxAdjustmentAmount[]? adjustments = null,
        IncomeTaxPaymentAmount[]? payments = null) =>
        new(year, form, mode, year * 100 + 1, year * 100 + last, months, contributions ?? [], adjustments ?? [], payments ?? []);

    [Fact]
    public void ExampleA_Scale2026_Monthly()
    {
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 5, Months(2026, 20_000, 45_000, 130_000, 120_000, 150_000),
            contributions: [.. Enumerable.Range(1, 5).Select(x => Social(2026, x, 1_500))],
            payments: [new(202602, 1_440), new(202603, 11_120)]));
        Assert.Equal([18_500m, 42_000, 125_500, 114_000, 142_500], result.Select(x => x.TaxBase));
        Assert.Equal([0m, 1_440, 12_560, 10_080, 18_000], result.Select(x => x.Tax));
        Assert.Equal([0m, 1_440, 11_120, 0, 5_440], result.Select(x => x.Due!.Value));
        Assert.Equal([0m, 1_440, 11_120, 0, 5_440], result.Select(x => x.ToPay!.Value));
        Assert.Equal([0m, 0, 0, 0, 5_440], result.Select(x => x.Remaining!.Value));
        Assert.All(result, x => Assert.Empty(x.Blocking));
    }

    [Fact]
    public void ExampleB_SkipLimit_UsesPaidNotDue()
    {
        // Podatek 900 zł: (900 + 3600) / 12 % = 37 500; 1 500 zł: 42 500.
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 2, Months(2026, 37_500, 42_500)));
        Assert.Equal((900m, 900m, true), (result[0].Due, result[0].ToPay, result[0].MaySkipPayment));
        Assert.Equal((600m, 1_500m, false), (result[1].Due, result[1].ToPay, result[1].MaySkipPayment));
        // Dokładnie 1 000 zł „nie przekracza 1 000 zł”; 1 001 zł już tak (38 333,33 → podstawa 38 333 → 1 000; 38 342 → 1 001).
        Assert.True(IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 1, Single(202601, 38_333))).Single() is { ToPay: 1_000, MaySkipPayment: true });
        Assert.True(IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 1, Single(202601, 38_342))).Single() is { ToPay: 1_001, MaySkipPayment: false });
    }

    [Fact]
    public void ExampleC_Linear2027_HealthLimit()
    {
        var contributions = new[] { Social(2027, 6, 24_000), Health(2027, 6, 19_600) };
        var december = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2027, 12, Single(202701, 400_000), IncomeTaxForms.Linear, contributions: contributions))[^1];
        Assert.Equal((15_100m, 360_900m, 68_571m), (december.HealthDeduction, december.TaxBase, december.Tax));
        // Składka w kosztach zużywa ten sam limit i nie odejmuje się drugi raz (art. 30c ust. 2b).
        december = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2027, 12, Single(202701, 400_000), IncomeTaxForms.Linear,
            contributions: [Health(2027, 1, 5_000, SocialContributionTreatments.InCosts), Health(2027, 2, 14_600)]))[^1];
        Assert.Equal(10_100m, december.HealthDeduction);
        // Limit roku 2026 jest inny; na skali zdrowotnej się nie odlicza.
        Assert.Equal(14_100m, IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 1, Single(202601, 400_000), IncomeTaxForms.Linear,
            contributions: [Health(2026, 1, 19_600)])).Single().HealthDeduction);
        Assert.Equal(0m, IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2027, 12, Single(202701, 400_000), contributions: contributions))[^1].HealthDeduction);
    }

    [Fact]
    public void ExampleD_Loss_IsDeductedUpToIncome()
    {
        var input = Input(2026, 6, Single(202601, 100_000), contributions: [Social(2026, 6, 9_000)]) with { LossDeduction = 20_000 };
        var june = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input)[^1];
        Assert.Equal((20_000m, 71_000m, 4_920m), (june.LossDeduction, june.TaxBase, june.Tax));
        var small = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input with { Months = Single(202601, 15_000) })[^1];
        Assert.Equal((15_000m, 0m, 0m, 0m), (small.LossDeduction, small.SocialDeduction, small.TaxBase, small.Tax));
    }

    [Fact]
    public void ExampleE_YearEndInventory_IsOffByDefault_BothVariantsShown()
    {
        var input = Input(2026, 12, Single(202601, 100_000), contributions: [Social(2026, 1, 18_000)]) with
        {
            OpeningInventory = 45_000,
            Inventories = [new(202612, KpirInventoryReasons.YearEnd, 30_000)]
        };
        var without = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input)[^1];
        Assert.Equal((6_240m, false, 0m), (without.Tax, without.YearEndInventory, without.InventoryDifference));
        Assert.Equal((true, 4_440m), (without.Variant!.YearEndInventory, without.Variant.Tax));
        var with = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input with { YearEndInventory = true })[^1];
        Assert.Equal((4_440m, true, -15_000m), (with.Tax, with.YearEndInventory, with.InventoryDifference));
        Assert.Equal((false, 6_240m), (with.Variant!.YearEndInventory, with.Variant.Tax));
    }

    [Fact]
    public void ExampleF_UnpaidInvoices()
    {
        IncomeTaxAdjustmentAmount[] adjustments = [new(202601, TaxAdjustmentKinds.UnpaidReceivable, 10_000), new(202601, TaxAdjustmentKinds.UnpaidLiability, 4_000)];
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 2, Single(202601, 80_000), contributions: [Social(2026, 1, 12_000)],
            adjustments: [.. adjustments, new(202602, TaxAdjustmentKinds.ReceivablePaid, 10_000), new(202602, TaxAdjustmentKinds.LiabilityPaid, 4_000)]));
        Assert.Equal((62_000m, 3_840m), (result[0].TaxBase, result[0].Tax));
        Assert.Equal((68_000m, 4_560m, 720m), (result[1].TaxBase, result[1].Tax, result[1].Due!.Value)); // po zapłacie wraca
        // Strata: zwiększenie najpierw ją zmniejsza; nadwyżka zmniejszenia przechodzi na kolejny okres (art. 44 ust. 18).
        var loss = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 1, [new(202601, 0, 50_000)], adjustments: [new(202601, TaxAdjustmentKinds.UnpaidLiability, 90_000)])).Single();
        Assert.Equal(40_000m, loss.TaxBase);
        var carried = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 2, Months(2026, 6_000, 90_000), adjustments: adjustments[..1]));
        Assert.Equal((6_000m, 0m), (carried[0].UnpaidDecrease, carried[0].TaxBase));
        Assert.Equal((10_000m, 80_000m), (carried[1].UnpaidDecrease, carried[1].TaxBase));
    }

    [Fact]
    public void ExampleG_ThirdShare_IsRoundedOnceToGrosz()
    {
        // Trzy miesiące po 33 333,33 / 33 333,33 / 33 333,34 — suma 100 000,00; udział zaokrąglony raz, nie co miesiąc.
        IncomeTaxMonth[] months = [new(202601, 33_333.33m, 0, 1, 3), new(202602, 33_333.33m, 0, 1, 3), new(202603, 33_333.34m, 0, 1, 3)];
        Assert.Equal(33_333.33m, IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 3, months))[^1].Income);
        // Zmiana udziału w lipcu nie zmienia pierwszego półrocza.
        var changed = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 7, [new(202601, 60_000, 0, 1, 2), new(202607, 60_000, 0, 1, 3)]));
        Assert.Equal((30_000m, 50_000m), (changed[5].Income, changed[6].Income));
    }

    [Fact]
    public void ExampleH_SimplifiedAdvances2027()
    {
        var scale = Input(2027, 6, [], mode: AdvancePaymentModes.Simplified) with { SimplifiedBases = [new(202701, 2025, 150_000), new(202706, 2025, 90_000)] };
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, scale);
        Assert.Equal([1_700m, 1_700, 1_700, 1_700, 1_700, 600], result.Select(x => x.Due!.Value));
        Assert.Equal(1_700m * 5 + 600, result[^1].ToPay); // zaległe razem z bieżącą
        Assert.All(result, x => Assert.False(x.MaySkipPayment));
        var linear = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2027, 2, [], IncomeTaxForms.Linear, AdvancePaymentModes.Simplified, [Health(2027, 2, 1_000)]) with
        {
            SimplifiedBases = [new(202701, 2025, 150_000)]
        });
        Assert.Equal([2_375m, 2_185m], linear.Select(x => x.Due!.Value));
    }

    [Fact]
    public void Simplified_HealthReduction_StopsAtYearlyLimit()
    {
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2027, 3, [], IncomeTaxForms.Linear, AdvancePaymentModes.Simplified,
            [Health(2027, 1, 14_600), Health(2027, 2, 1_000), Health(2027, 3, 1_000)]) with
        { SimplifiedBases = [new(202701, 2025, 1_500_000)] });
        // 1/12 z 285 000 zł = 23 750 zł; w lutym mieści się już tylko 500 zł składki (95 zł), w marcu nic.
        Assert.Equal([20_976m, 23_655m, 23_750m], result.Select(x => x.Due!.Value));
    }

    [Fact]
    public void Simplified_WithoutUsableReturn_IsBlocked()
    {
        var input = Input(2027, 1, [], mode: AdvancePaymentModes.Simplified);
        Assert.Contains("wpisz dochód z zeznania", IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input).Single().Blocking.Single());
        Assert.Contains("za 2024 r.", IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input with { SimplifiedBases = [new(202701, 2025, 30_000)] }).Single().Blocking.Single());
        var none = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input with { SimplifiedBases = [new(202701, 2024, 30_000)] }).Single();
        Assert.Contains("niedostępne", none.Blocking.Single());
        Assert.Null(none.Due);
        Assert.Null(none.ToPay);
    }

    [Fact]
    public void Quarterly_UsesQuarterEnds()
    {
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 5, Months(2026, 20_000, 45_000, 130_000, 120_000, 150_000), mode: AdvancePaymentModes.Quarterly,
            payments: [new(202603, 13_000)]));
        Assert.Equal([202603, 202606], result.Select(x => x.Period));
        Assert.Equal([14_000m, 6_400m], result.Select(x => x.Due!.Value)); // 130 000 → 14 000; 150 000 → 20 400
        Assert.Equal([1_000m, 7_400m], result.Select(x => x.Remaining!.Value)); // niedopłata pierwszego kwartału przechodzi
        Assert.Equal(new DateOnly(2026, 4, 20), result[0].DueDate);
    }

    [Fact]
    public void MonthlyInventory_AppliesOnlyToItsPeriod_AndNeedsOpening()
    {
        var input = Input(2026, 3, Single(202601, 100_000)) with { OpeningInventory = 10_000, Inventories = [new(202602, KpirInventoryReasons.Monthly, 25_000)] };
        Assert.Equal([100_000m, 115_000, 100_000], IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input).Select(x => x.Income));
        var blocked = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input with { OpeningInventory = null });
        Assert.Empty(blocked[0].Blocking);
        Assert.Contains("nie ma spisu na początek roku", blocked[1].Blocking.Single());
        Assert.Contains("Najpierw wyjaśnij", blocked[2].Blocking.Single()); // zaliczka zależy od wcześniejszych okresów
        Assert.Null(blocked[2].Due);
    }

    [Fact]
    public void Opening_ReplacesEarlierMonths()
    {
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 7, Single(202607, 20_000), adjustments:
        [
            new(202606, TaxAdjustmentKinds.OpeningRevenue, 150_000), new(202606, TaxAdjustmentKinds.OpeningCosts, 40_000),
            new(202606, TaxAdjustmentKinds.OpeningSocial, 10_000), new(202606, TaxAdjustmentKinds.OpeningAdvance, 8_400)
        ], payments: [new(202606, 8_400)]));
        Assert.Equal((100_000m, 8_400m, 0m), (result[5].TaxBase, result[5].Tax, result[5].Due!.Value));
        Assert.Equal((10_800m, 2_400m, 2_400m), (result[6].Tax, result[6].Due!.Value, result[6].ToPay!.Value));
    }

    [Fact]
    public void Rules_HaveNoFallbackToOtherYears()
    {
        Assert.Null(TaxRuleBook.BuiltIn.For(IncomeTaxForms.Scale, 201712));
        Assert.Null(TaxRuleBook.BuiltIn.For(IncomeTaxForms.Scale, 202801));
        Assert.Throws<ArgumentException>(() => IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2028, 1, [])));
        Assert.Throws<ArgumentException>(() => IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(2026, 1, [], IncomeTaxForms.LumpSum)));
        Assert.Equal((10m, 11m), (IncomeTaxRules.RoundZloty(10.49m), IncomeTaxRules.RoundZloty(10.50m)));
    }

    [Theory]
    [InlineData(202701, "2027-02-22")] // 20 lutego 2027 — sobota
    [InlineData(202612, "2027-01-20")]
    [InlineData(202705, "2027-06-21")] // 20 czerwca 2027 — niedziela
    public void DueDate_MovesFromWeekend(int period, string date) => Assert.Equal(DateOnly.Parse(date), TaxRuleBook.BuiltIn.For(IncomeTaxForms.Scale, period)!.DueDate(period));

    [Fact]
    public void LossLimit_FollowsArticle9()
    {
        decimal Limit(int year, string kind, bool used = false, decimal before = 0, params TaxLossDeductionItem[] others) =>
            TaxLossRules.Limit(2025, 40_000, before, used, others, year, kind);
        Assert.Equal(20_000m, Limit(2026, TaxLossDeductionKinds.Half));
        Assert.Equal(40_000m, Limit(2026, TaxLossDeductionKinds.OneTime));
        Assert.Equal(0m, Limit(2025, TaxLossDeductionKinds.Half));
        Assert.Equal(0m, Limit(2031, TaxLossDeductionKinds.Half)); // po pięciu latach
        Assert.Equal(5_000m, Limit(2030, TaxLossDeductionKinds.Half, before: 35_000));
        Assert.Equal(0m, Limit(2027, TaxLossDeductionKinds.OneTime, used: true));
        Assert.Equal(0m, Limit(2027, TaxLossDeductionKinds.OneTime, others: new TaxLossDeductionItem(2026, 10_000, TaxLossDeductionKinds.OneTime)));
        Assert.Equal(20_000m, Limit(2027, TaxLossDeductionKinds.Half, others: new TaxLossDeductionItem(2026, 10_000, TaxLossDeductionKinds.OneTime)));
        Assert.Equal(5_000_000m, TaxLossRules.Limit(2025, 12_000_000, 0, false, [], 2026, TaxLossDeductionKinds.OneTime));
    }

    [Fact]
    public void Messages_HavePolishAmounts_OnEnglishSystem()
    {
        var loss = new TaxLossDraft(1, 2025, 40_001m, Deductions: [new(2027, 25_000m, TaxLossDeductionKinds.Half)]);
        Assert.Contains("najwyżej 20000,50 zł", Assert.Single(EnglishSystem.Run(loss.Validate)["Deductions"]));
        var limit = new CreditLimitResponse(1, Guid.Empty, 1, "Sale", "PLN", 1500.5m, true, "");
        Assert.Equal("PLN: 1500,5 · Aktywny", EnglishSystem.Run(limit.ToString));
    }

    [Fact]
    public void OwnerShares_WholeAndPerMonth()
    {
        Assert.True(OwnerTaxRules.IsWhole([null], 202601));
        Assert.Equal((1, 1), OwnerTaxRules.ShareFor(null, 1, 202601));
        OwnerTaxTerms[] third = [new(202601, 1, 3)];
        Assert.True(OwnerTaxRules.IsWhole([third, third, third], 202601));
        Assert.False(OwnerTaxRules.IsWhole([third, third, null], 202601));
        Assert.False(OwnerTaxRules.IsWhole([third, third, third], 202512));
        Assert.Equal((0, 1), OwnerTaxRules.ShareFor(null, 3, 202601)); // przy kilku brak wpisu to brak udziału
    }
}
