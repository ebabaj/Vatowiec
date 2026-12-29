using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-084 §11.7: dwanaście miesięcy roku podatnika — kwoty za miesiąc i od początku roku, niezależnie od tego, czy zaliczki wpłaca się co miesiąc,
// czy co kwartał. Zaliczek nie liczy. Kwoty od początku roku powstają tą samą drogą co w IncomeTaxCalculator (jedno zaokrąglenie sumy),
// a miesiąc jest ich przyrostem — dlatego miesiące zsumowane dają co do grosza kwotę okresu rozliczenia.
public static class IncomeTaxMonths
{
    public static IncomeTaxMonthSummary[] Build(IncomeTaxSource source, IncomeTaxPeriod[] periods)
    {
        if (source.Owners.SingleOrDefault(x => x.ContactId == source.ContactId) is not { } owner) return [];
        var active = IncomeTaxSetup.ActiveMonths(source, owner);
        var ledger = IncomeTaxSetup.Ledger(source, owner, active);
        var result = new List<IncomeTaxMonthSummary>();
        var before = new IncomeTaxMonthAmounts(0, 0, 0, 0, 0, 0);
        foreach (var period in IncomeTaxSetup.MonthsOf(source.Year))
        {
            var form = IncomeTaxSetup.FormFor(source, owner, period);
            if (form is null || !active.Contains(period))
            {
                result.Add(new(period, form is null ? IncomeTaxMonthStates.NoForm : IncomeTaxMonthStates.OtherForm, form));
                continue;
            }
            if (ledger.SingleOrDefault(x => x.Period == period) is not { } month)
            {
                result.Add(new(period, IncomeTaxMonthStates.Later, form));
                continue;
            }
            var months = ledger.Where(x => x.Period <= period).ToList();
            decimal Entered(params string[] kinds) => source.Adjustments.Where(x => x.Period / 100 == source.Year && x.Period <= period && kinds.Contains(x.Kind)).Sum(x => x.Amount);
            var revenue = IncomeTaxCalculator.Share(months, x => x.Revenue);
            var costs = IncomeTaxCalculator.Share(months, x => x.Costs);
            var otherRevenue = Entered(TaxAdjustmentKinds.OtherRevenue, TaxAdjustmentKinds.OpeningRevenue);
            var otherCosts = Entered(TaxAdjustmentKinds.OtherCosts, TaxAdjustmentKinds.OpeningCosts);
            // Różnica spisów należy do okresu zakończonego spisem, a nie do miesiąca — wchodzi tylko do kwot od początku roku.
            var difference = periods.FirstOrDefault(x => x.Period == period)?.InventoryDifference ?? 0;
            var toDate = new IncomeTaxMonthAmounts(revenue, costs, otherRevenue, otherCosts, difference, revenue + otherRevenue - costs - otherCosts + difference);
            var values = new IncomeTaxMonthAmounts(revenue - before.Revenue, costs - before.Costs, otherRevenue - before.OtherRevenue, otherCosts - before.OtherCosts, 0,
                toDate.Income - difference - (before.Income - before.InventoryDifference));
            var state = month.ShareNumerator == 0 ? IncomeTaxMonthStates.NoShare
                : month is { Revenue: 0, Costs: 0 } && values is { OtherRevenue: 0, OtherCosts: 0 } ? IncomeTaxMonthStates.NoTurnover : IncomeTaxMonthStates.Counted;
            result.Add(new(period, state, form, values, toDate, month.ShareNumerator, month.ShareDenominator));
            before = toDate;
        }
        return [.. result];
    }
}
