using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-085 §4.2: ryczałt od przychodów ewidencjonowanych jednego właściciela, narastająco od początku roku. Jedyne miejsce
// obliczenia; bez bazy i bez daty bieżącej. Ostatni okres roku jest równocześnie zestawieniem rocznym do PIT-28.
public static class LumpSumCalculator
{
    private sealed class Row(string source, decimal rate, decimal revenue)
    {
        public string Source { get; } = source;
        public decimal Rate { get; } = rate;
        public decimal Revenue { get; } = revenue;
        public decimal Loss, Social, Other, Health, Unpaid;

        // Waga podziału odliczeń; ujemny przychód stawki (korekty) nie bierze w nim udziału.
        public decimal Weight => Math.Max(0, Revenue);
        public decimal Left => Math.Max(0, Weight - Loss - Social - Other - Health + Unpaid);
    }

    private static int Month(DateOnly date) => date.Year * 100 + date.Month;

    private static string Money(decimal value) => value.ToString("#,##0.00", CultureInfo.GetCultureInfo("pl-PL")) + " zł";

    private static decimal Cents(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static LumpSumPeriod[] Calculate(LumpSumInput input)
    {
        var rules = IncomeTaxRules.LumpSumYearFor(input.Year) ?? throw new ArgumentException($"Brak reguł ryczałtu na rok {input.Year}.", nameof(input));
        if (input.Mode is not (AdvancePaymentModes.Monthly or AdvancePaymentModes.Quarterly))
            throw new ArgumentException("Ryczałt wpłaca się miesięcznie albo kwartalnie.", nameof(input));
        var result = new List<LumpSumPeriod>();
        decimal due = 0;
        int? blocked = null;
        foreach (var period in IncomeTaxCalculator.Periods(input.Year, input.Mode, input.FirstPeriod, input.LastPeriod))
        {
            var row = Calculate(input, rules, period, due, blocked);
            result.Add(row);
            if (row.Due is { } x) due += x;
            else blocked ??= period;
        }
        return [.. result];
    }

    // Podział kwoty proporcjonalnie do przychodów według stawek; ostatnia stawka dostaje resztę z zaokrągleń (art. 11 ust. 3 ustawy).
    private static void Split(decimal amount, List<Row> rows, Action<Row, decimal> set)
    {
        var weighted = rows.Where(x => x.Weight > 0).ToList();
        var total = weighted.Sum(x => x.Weight);
        var left = amount;
        for (var i = 0; i < weighted.Count; i++)
        {
            var part = i == weighted.Count - 1 ? left : Cents(amount * weighted[i].Weight / total);
            set(weighted[i], part);
            left -= part;
        }
    }

    private static LumpSumPeriod Calculate(LumpSumInput input, IncomeTaxRules.LumpSumYearRules rules, int period, decimal dueEarlier, int? blocked)
    {
        var blocking = new List<string>();
        var info = new List<string>();
        if (blocked is { } first) blocking.Add($"Najpierw wyjaśnij uwagi w okresie {ClosedPeriodAreas.Month(first)} — ryczałt zależy od wcześniejszych okresów.");
        else blocking.AddRange((input.Problems ?? []).Where(x => x.Blocking && x.FromPeriod <= period).Select(x => x.Text).Distinct());
        var adjustments = input.Adjustments.Where(x => x.Period / 100 == input.Year && x.Period <= period).ToList();
        decimal Adjustment(string kind) => adjustments.Where(x => x.Kind == kind).Sum(x => x.Amount);

        // 1. Działalność według stawek: udział w ewidencji (zaokrąglany raz na stawkę), przychody spoza firmy, dane otwarcia.
        var business = input.Months.Where(x => x.Period / 100 == input.Year && x.Period <= period)
            .SelectMany(m => m.Amounts.Select(a => (a.Rate, m.ShareNumerator, m.ShareDenominator, a.Amount)))
            .GroupBy(x => x.Rate)
            .Select(g => new LumpSumAmount(g.Key, Cents(g.GroupBy(x => (x.ShareNumerator, x.ShareDenominator))
                .Sum(s => s.Sum(x => x.Amount) * s.Key.ShareNumerator / s.Key.ShareDenominator))));
        var rows = LumpSumAmount.Sum(business.Concat(adjustments.Where(x => LumpSumAdjustmentKinds.NeedsRate(x.Kind)).Select(x => new LumpSumAmount(x.Rate ?? 0, x.Amount))))
            .Where(x => x.Amount != 0).Select(x => new Row(LumpSumSources.Business, x.Rate, x.Amount)).ToList();

        // 2. Najem prywatny: do progu w kolejności otrzymania, nadwyżka wyższą stawką (art. 12 ust. 1 pkt 4, ust. 13 i 14).
        var threshold = input.JointRent ? rules.JointRentThreshold : rules.RentThreshold;
        var rentAmounts = new List<LumpSumAmount>();
        var below = threshold;
        IEnumerable<(decimal Amount, bool Related)> rents =
            [(Adjustment(LumpSumAdjustmentKinds.OpeningRent), false),
             .. input.Rents.Where(x => x.ReceivedOn.Year == input.Year && Month(x.ReceivedOn) <= period).OrderBy(x => x.ReceivedOn).Select(x => (x.Amount, x.RelatedParty))];
        foreach (var (amount, related) in rents)
        {
            var low = Math.Min(below, amount);
            below -= low;
            rentAmounts.Add(new(rules.RentRate, low));
            rentAmounts.Add(new(related ? rules.RentRelatedHighRate : rules.RentHighRate, amount - low));
        }
        rows.AddRange(LumpSumAmount.Sum(rentAmounts).Where(x => x.Amount != 0).Select(x => new Row(LumpSumSources.Rent, x.Rate, x.Amount)));
        var rent = rentAmounts.Sum(x => x.Amount);
        if (rent > threshold) info.Add($"Najem prywatny przekroczył {Money(threshold)} — nadwyżka jest opodatkowana wyższą stawką.");
        foreach (var negative in rows.Where(x => x.Revenue < 0))
            info.Add($"Przychód według stawki {RevenueRecordRules.RateText(negative.Rate)} jest ujemny (korekty) — zmniejszenie przejdzie na kolejne okresy roku (art. 6 ust. 1e ustawy).");

        // 3. Strata, składki społeczne i inne odliczenia — od wszystkich przychodów (art. 11 ust. 1 i 3).
        var left = rows.Sum(x => x.Weight);
        decimal Deduct(decimal amount, Action<Row, decimal> set)
        {
            var used = Math.Min(left, Math.Max(0, amount));
            left -= used;
            Split(used, rows, set);
            return used;
        }
        decimal Paid(string kind) => input.Contributions.Where(x => x.Kind == kind && x.PaidOn.Year == input.Year && Month(x.PaidOn) <= period).Sum(x => x.Amount);
        var loss = Deduct(input.LossDeduction, (x, v) => x.Loss = v);
        var social = Deduct(Paid(SocialContributionKinds.Social) + Adjustment(LumpSumAdjustmentKinds.OpeningSocial), (x, v) => x.Social = v);
        var other = Deduct(Adjustment(LumpSumAdjustmentKinds.OtherDeduction), (x, v) => x.Other = v);

        // 4. Część składki zdrowotnej — tylko od działalności (art. 11 ust. 1a).
        var firm = rows.Where(x => x.Source == LumpSumSources.Business).ToList();
        var health = Math.Min(firm.Sum(x => x.Left),
            Cents((Paid(SocialContributionKinds.Health) + Adjustment(LumpSumAdjustmentKinds.OpeningHealth)) * rules.HealthShare));
        Split(health, firm, (x, v) => x.Health = v);

        // 5. Niezapłacone faktury — po odliczeniach, tylko w działalności, w podziale na stawki (art. 11 ust. 4–13a).
        var liabilities = Adjustment(LumpSumAdjustmentKinds.UnpaidLiability) - Adjustment(LumpSumAdjustmentKinds.LiabilityPaid);
        var receivables = Adjustment(LumpSumAdjustmentKinds.UnpaidReceivable) - Adjustment(LumpSumAdjustmentKinds.ReceivablePaid);
        var increase = Math.Max(0, liabilities) + Math.Max(0, -receivables);
        var requested = Math.Max(0, receivables) + Math.Max(0, -liabilities);
        decimal decrease = 0;
        if (increase > 0 && firm.All(x => x.Weight == 0))
        {
            if (blocked is null)
                blocking.Add("Niezapłacone faktury zwiększają przychód, ale nie ma przychodów z działalności, według których można je podzielić na stawki.");
        }
        else
        {
            decrease = Math.Min(requested, firm.Sum(x => x.Left) + increase);
            Split(increase - decrease, firm, (x, v) => x.Unpaid = v);
        }
        if (decrease < requested)
            info.Add($"Niezapłacone faktury: {Money(requested - decrease)} nie zmniejsza przychodu tego okresu — przejdzie na kolejne okresy (art. 11 ust. 5 ustawy).");

        // 6. Podstawa stawki w pełnych złotych, podatek stawki z groszami, ryczałt razem w pełnych złotych (schemat PIT-28).
        var total = rows.Sum(x => x.Weight);
        LumpSumRow[] details =
        [
            .. rows.Select(x =>
            {
                var taxBase = IncomeTaxRules.RoundZloty(x.Left);
                return new LumpSumRow(x.Source, x.Rate, x.Revenue, total == 0 ? 0 : Cents(x.Weight * 100 / total), x.Loss, x.Social, x.Other, x.Health, x.Unpaid,
                    taxBase, Cents(taxBase * x.Rate / 100));
            })
        ];
        var tax = IncomeTaxRules.RoundZloty(details.Sum(x => x.Tax));

        // 7. Ryczałt należny za okres i do wpłaty.
        var earlier = dueEarlier + Adjustment(LumpSumAdjustmentKinds.OpeningDue);
        var start = input.Mode == AdvancePaymentModes.Quarterly ? period - 2 : period;
        info.AddRange((input.Problems ?? []).Where(x => !x.Blocking && x.FromPeriod >= start && x.FromPeriod <= period).Select(x => x.Text));
        var paidEarlier = input.Payments.Where(x => x.Period / 100 == input.Year && x.Period < start).Sum(x => x.Amount);
        var paid = input.Payments.Where(x => x.Period >= start && x.Period <= period).Sum(x => x.Amount);
        var stopped = blocking.Count > 0;
        return new(period, firm.Sum(x => x.Revenue), rent, loss, social, other, health, increase, decrease, details.Sum(x => x.TaxBase), tax, earlier,
            stopped ? null : Math.Max(0, tax - earlier), paidEarlier, stopped ? null : Math.Max(0, tax - paidEarlier), paid,
            IncomeTaxRules.AdvanceDueDate(period), details, [.. blocking], [.. info.Distinct()]);
    }
}
