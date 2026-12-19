using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-086 §5: przykłady kontrolne zestawu liczone tym samym kalkulatorem co rozliczenia. Kwoty przykładu są z jednego miesiąca (Month),
// a wynik to podatek od początku roku.
public static class TaxRuleExamples
{
    public static TaxRuleExampleResult[] Run(TaxRuleSet set) => [.. set.Examples.Select(x => Run(set, x))];

    private static TaxRuleExampleResult Run(TaxRuleSet set, TaxRuleExample example)
    {
        var period = set.FromPeriod / 100 * 100 + example.Month;
        if (!set.Covers(period)) return new(null, $"Zestaw nie obejmuje {ClosedPeriodAreas.Month(period)} — wybierz miesiąc z okresu {set.Periods}.");
        try
        {
            var data = TaxRuleValidator.ExampleData(set, example.Data);
            var book = new TaxRuleBook([set]);
            var (tax, blocking) = set.Form == IncomeTaxForms.LumpSum ? LumpSum(book, set, period, data) : Pit(book, set, period, data);
            return blocking.Length > 0 ? new(null, string.Join(" ", blocking)) : new(tax, null);
        }
        catch (TaxFormulaException e) { return new(null, e.Text); }
        catch (ArgumentException e) { return new(null, e.Message); }
    }

    private static TaxOwnAmount[] Own(TaxRuleSet set, int month, Dictionary<string, decimal> data) =>
        [.. set.OwnData.Where(x => data.ContainsKey(x.Name)).Select(x => new TaxOwnAmount(x.Name, x.Monthly ? month : null, data[x.Name]))];

    private static IEnumerable<IncomeTaxContribution> Contributions(DateOnly date, Dictionary<string, decimal> data)
    {
        if (data.GetValueOrDefault(TaxRuleNames.Social) is var social && social != 0) yield return new(date, SocialContributionKinds.Social, social);
        if (data.GetValueOrDefault(TaxRuleNames.Health) is var health && health != 0) yield return new(date, SocialContributionKinds.Health, health);
        if (data.GetValueOrDefault(TaxRuleNames.HealthInCosts) is var costs && costs != 0)
            yield return new(date, SocialContributionKinds.Health, costs, SocialContributionTreatments.InCosts);
    }

    private static (decimal Tax, string[] Blocking) LumpSum(TaxRuleBook book, TaxRuleSet set, int period, Dictionary<string, decimal> data)
    {
        var date = new DateOnly(period / 100, period % 100, 1);
        LumpSumAmount[] amounts = [.. data.Select(x => (Rate: TaxRuleNames.RateOf(x.Key), x.Value)).Where(x => x.Rate is not null).Select(x => new LumpSumAmount(x.Rate!.Value, x.Value))];
        var rent = data.GetValueOrDefault(TaxRuleNames.RentRevenue);
        var other = data.GetValueOrDefault(TaxRuleNames.OtherDeduction);
        var result = LumpSumCalculator.Calculate(book, new(period / 100, AdvancePaymentModes.Monthly, period, period, [new(period, amounts)],
            rent == 0 ? [] : [new(date, rent)], false, [.. Contributions(date, data)], other == 0 ? [] : [new(period, LumpSumAdjustmentKinds.OtherDeduction, other)], [],
            data.GetValueOrDefault(TaxRuleNames.Loss), Own: Own(set, period % 100, data))).Single();
        return (result.Tax, result.Blocking);
    }

    private static (decimal Tax, string[] Blocking) Pit(TaxRuleBook book, TaxRuleSet set, int period, Dictionary<string, decimal> data)
    {
        var date = new DateOnly(period / 100, period % 100, 1);
        var other = data.GetValueOrDefault(TaxRuleNames.OtherDeduction);
        var result = IncomeTaxCalculator.Calculate(book, new(period / 100, set.Form, AdvancePaymentModes.Monthly, period, period,
            [new(period, data.GetValueOrDefault(TaxRuleNames.Revenue), data.GetValueOrDefault(TaxRuleNames.Costs))], [.. Contributions(date, data)],
            other == 0 ? [] : [new(period, TaxAdjustmentKinds.OtherDeduction, other)], [], data.GetValueOrDefault(TaxRuleNames.Loss), Own: Own(set, period % 100, data))).Single();
        return (result.Tax, result.Blocking);
    }
}
