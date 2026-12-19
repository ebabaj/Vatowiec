using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §3 pkt 3: brak albo niejednoznaczność danych wstrzymuje zaliczkę; program nie zakłada formy, udziału ani właściciela składki.
public sealed class IncomeTaxSetupTests
{
    private static readonly IncomeTaxOwner Single = new(1, "Jan Fikcyjny", []);
    private static readonly IncomeTaxFirmTerms[] Scale = [new(202601, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly)];

    private static IncomeTaxSource Source(IncomeTaxOwner[]? owners = null, IncomeTaxFirmTerms[]? firm = null, int year = 2026, int last = 202603,
        IncomeTaxMonth[]? ledger = null, IncomeTaxOwnedContribution[]? contributions = null, KpirInventorySummary[]? inventories = null) =>
        new(year, last, 1, owners ?? [Single], firm ?? Scale, ledger ?? [new(202601, 100_000, 40_000)], contributions ?? [], [], [], 0, inventories ?? [], [], false);

    private static IncomeTaxOwnedContribution Contribution(int? contact, int month, string treatment = SocialContributionTreatments.Deduct) =>
        new(contact, new(new DateOnly(2026, month, 15), SocialContributionKinds.Social, 1_000, treatment));

    private static KpirInventorySummary Inventory(DateOnly date, string reason, decimal total) => new(date.DayNumber, date, reason, null, 1, total, 0, total, null, "");

    private static IncomeTaxInput Input(IncomeTaxSource source)
    {
        var (problem, input) = IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, source);
        Assert.Null(problem);
        return input!;
    }

    [Fact]
    public void SingleOwner_HasWholeLedger_AndUnassignedContributions()
    {
        var input = Input(Source(contributions: [Contribution(null, 2), Contribution(null, 3, SocialContributionTreatments.Elsewhere)]));
        Assert.Equal((IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, 202601, 202603), (input.Form, input.Mode, input.FirstPeriod, input.LastPeriod));
        Assert.Empty(input.Problems!);
        Assert.Single(input.Contributions);
        Assert.Equal((1, 1), (input.Months[0].ShareNumerator, input.Months[0].ShareDenominator));
        Assert.Equal(3, input.Months.Length); // także miesiące bez wpisów
        // 60 000 − 1 000 → 59 000 · 12 % − 3 600 = 3 480
        Assert.Equal([3_600m, 3_480m, 3_480m], IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input).Select(x => x.Tax));
    }

    [Fact]
    public void MissingSettings_AreReported_NotAssumed()
    {
        Assert.Contains("reguł podatkowych na 2028", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source(year: 2028)).Problem);
        Assert.Contains("Właściciel", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source([])).Problem);
        Assert.Contains("Nie ustalono formy", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source(firm: [])).Problem);
        Assert.Contains("wpłaca zaliczki", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source(firm: [new(202601, IncomeTaxForms.Scale, null)])).Problem);
        Assert.Contains("Ryczałt", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source(firm: [new(202601, IncomeTaxForms.LumpSum, null)])).Problem);
        Assert.Contains("między skalą a podatkiem liniowym", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source(firm: [.. Scale, new(202607, IncomeTaxForms.Linear, AdvancePaymentModes.Monthly)])).Problem);
        Assert.Contains("w trakcie 2026", IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, Source(firm: [.. Scale, new(202607, IncomeTaxForms.Scale, AdvancePaymentModes.Quarterly)])).Problem);
        // Ustawienie dopiero od marca, a księga ma wpis w styczniu — nie może po cichu wypaść.
        var late = Input(Source(firm: [new(202603, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly)]));
        Assert.Contains("01.2026", IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, late).Single().Blocking.Single());
    }

    [Fact]
    public void OwnerTerms_OverrideFirm()
    {
        var owner = Single with { Terms = [new(202601, 1, 1, IncomeTaxForms.Linear, AdvancePaymentModes.Quarterly)] };
        var input = Input(Source([owner]));
        Assert.Equal((IncomeTaxForms.Linear, AdvancePaymentModes.Quarterly), (input.Form, input.Mode));
    }

    [Fact]
    public void Partners_NeedWholeShares_AndAssignedContributions()
    {
        OwnerTaxTerms[] half = [new(202601, 1, 2)];
        IncomeTaxOwner[] owners = [Single with { Terms = half }, new(2, "Anna Fikcyjna", half)];
        var input = Input(Source(owners, contributions: [Contribution(1, 1), Contribution(2, 1)]));
        Assert.Empty(input.Problems!);
        Assert.Single(input.Contributions);
        Assert.Equal(30_000m, IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input)[0].Income);
        // Składka bez właściciela wstrzymuje dopiero od miesiąca zapłaty.
        var unassigned = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(Source(owners, contributions: [Contribution(null, 2)])));
        Assert.Empty(unassigned[0].Blocking);
        Assert.Contains("bez wskazanego właściciela", unassigned[1].Blocking.Single());
        // Udziały razem 50 % — wstrzymane od pierwszego miesiąca; równych części program nie zakłada.
        var missing = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(Source([owners[0], owners[1] with { Terms = [] }])));
        Assert.Contains("nie dają razem 100%", missing[0].Blocking.Single());
    }

    [Fact]
    public void FormerPartner_DoesNotMakeContributionsAmbiguous()
    {
        IncomeTaxOwner[] owners = [Single with { Terms = [new(202601, 1, 1)] }, new(2, "Anna Fikcyjna", [new(202401, 1, 2), new(202601, 0, 1)])];
        var input = Input(Source(owners, contributions: [Contribution(null, 2)]));
        Assert.Empty(input.Problems!);
        Assert.Single(input.Contributions);
    }

    [Fact]
    public void AfterLumpSum_StartsFromChange_AndRemindsAboutContributions()
    {
        IncomeTaxFirmTerms[] firm = [new(202601, IncomeTaxForms.LumpSum, AdvancePaymentModes.Monthly), new(202603, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly)];
        var row = Assert.Single(IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, Input(Source(firm: firm, ledger: [new(202603, 50_000, 0)], contributions: [Contribution(null, 1)]))));
        Assert.Equal(202603, row.Period);
        Assert.Empty(row.Blocking);
        Assert.Contains(row.Info, x => x.Contains("Odliczona gdzie indziej"));
        Assert.Equal(1_000m, row.SocialDeduction);
    }

    [Fact]
    public void Inventories_MonthEndOnly_WithOpening()
    {
        var input = Input(Source(inventories:
        [
            Inventory(new(2025, 12, 31), KpirInventoryReasons.YearEnd, 5_000), Inventory(new(2026, 2, 28), KpirInventoryReasons.Monthly, 9_000),
            Inventory(new(2026, 3, 15), KpirInventoryReasons.Monthly, 1), Inventory(new(2026, 3, 31), KpirInventoryReasons.Liquidation, 2)
        ]));
        Assert.Equal(5_000m, input.OpeningInventory);
        Assert.Equal(202602, Assert.Single(input.Inventories!).Period);
        var result = IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input);
        Assert.Equal([60_000m, 64_000m, 60_000m], result.Select(x => x.Income));
        Assert.Contains(result[2].Info, x => x.Contains("nie wchodzi do zaliczki"));
        Assert.DoesNotContain(result[1].Info, x => x.Contains("nie wchodzi do zaliczki"));
        // Firma rozpoczęta w trakcie roku: początkowym jest spis na dzień rozpoczęcia.
        Assert.Equal(700m, Input(Source(inventories: [Inventory(new(2026, 1, 10), KpirInventoryReasons.BusinessStart, 700)])).OpeningInventory);
        Assert.Null(Input(Source()).OpeningInventory);
    }

    [Fact]
    public void Drafts_AreValidated()
    {
        Assert.Empty(new TaxAdjustmentDraft(1, 202701, TaxAdjustmentKinds.OtherRevenue, 10).Validate());
        Assert.Contains("Description", new TaxAdjustmentDraft(1, 202701, TaxAdjustmentKinds.OtherDeduction, 10).Validate().Keys);
        Assert.Equal(["Amount", "Kind", "Period"], new TaxAdjustmentDraft(1, 202713, "X", -1).Validate().Keys.Order());
        Assert.Empty(new TaxSimplifiedBaseDraft(1, 202701, 2025, 150_000).Validate());
        Assert.Empty(new TaxSimplifiedBaseDraft(1, 202701, 2024, 0).Validate());
        Assert.Contains("ReturnYear", new TaxSimplifiedBaseDraft(1, 202701, 2026, 150_000).Validate().Keys);
        Assert.Contains("PaidOn", new IncomeTaxPaymentDraft(1, 202701, null, 5).Validate().Keys);
        var loss = new TaxLossDraft(1, 2025, 40_000, Deductions: [new(2026, 20_000, TaxLossDeductionKinds.Half)]);
        Assert.Empty(loss.Validate());
        Assert.Contains("najwyżej 20000.00", (loss with { Deductions = [new(2026, 20_000.01m, TaxLossDeductionKinds.Half)] }).Validate()["Deductions"][0].Replace(',', '.'));
        Assert.Contains("2026–2030", (loss with { Deductions = [new(2031, 1, TaxLossDeductionKinds.Half)] }).Validate()["Deductions"][0]);
        Assert.Contains("DeductedBefore", (loss with { DeductedBefore = 40_001 }).Validate().Keys);
    }
}
