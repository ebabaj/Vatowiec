using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-085 §4.2, ADR-086: ryczałt od przychodów ewidencjonowanych jednego właściciela według zestawu reguł okresu. Jedyne miejsce
// obliczenia; bez bazy i bez daty bieżącej. Domyślnie narastająco od początku roku — ostatni okres roku jest wtedy zestawieniem rocznym
// do PIT-28; liczenie każdego okresu osobno wybiera użytkownik (LumpSumMethods).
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

    // Co przechodzi między okresami roku.
    private sealed class State
    {
        public decimal Due;
        public decimal Unpaid;
        public TaxStepState Steps { get; } = new();
        // Ujemne przychody stawek z poprzedniego okresu — tylko przy liczeniu osobno.
        public Dictionary<(string Source, decimal Rate), decimal> Negative { get; } = [];
    }

    private static string Money(decimal value) => TaxStepRunner.Money(value);

    private static decimal Cents(decimal value) => TaxStepRunner.Cents(value);

    public static LumpSumPeriod[] Calculate(TaxRuleBook book, LumpSumInput input)
    {
        if (input.Mode is not (AdvancePaymentModes.Monthly or AdvancePaymentModes.Quarterly))
            throw new ArgumentException("Ryczałt wpłaca się miesięcznie albo kwartalnie.", nameof(input));
        var periods = IncomeTaxCalculator.Periods(input.Year, input.Mode, input.FirstPeriod, input.LastPeriod).ToArray();
        if (periods.All(x => book.For(IncomeTaxForms.LumpSum, x) is null)) throw new ArgumentException($"Brak reguł ryczałtu na rok {input.Year}.", nameof(input));
        var result = new List<LumpSumPeriod>();
        var state = new State();
        int? blocked = null;
        foreach (var period in periods)
        {
            var row = book.For(IncomeTaxForms.LumpSum, period) is { } rules ? Calculate(input, rules, period, state, blocked) : WithoutRules(input, period);
            result.Add(row);
            if (row.Due is { } x) state.Due += x;
            else blocked ??= period;
        }
        return [.. result];
    }

    private static LumpSumPeriod WithoutRules(LumpSumInput input, int period) => new(period, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, 0, null,
        input.Payments.Where(x => x.Period == period).Sum(x => x.Amount), new DateOnly(period / 100, period % 100, 20).AddMonths(1), [],
        [$"Nie ma reguł ryczałtu na {ClosedPeriodAreas.Month(period)} — dodaj zestaw (Ustawienia instalacji → Reguły podatkowe)."], []);

    // Podział kwoty proporcjonalnie do przychodów według stawek; ostatnia stawka dostaje resztę z zaokrągleń (art. 11 ust. 3 ustawy).
    // Część nigdy nie przekracza tego, co zostało do podziału: przy kwocie rzędu groszy zaokrąglenia w górę wcześniejszych stawek
    // dawałyby ostatniej odliczenie z przeciwnym znakiem.
    private static void Split(decimal amount, List<Row> rows, Action<Row, decimal> set)
    {
        var weighted = rows.Where(x => x.Weight > 0).ToList();
        var total = weighted.Sum(x => x.Weight);
        var left = amount;
        for (var i = 0; i < weighted.Count; i++)
        {
            var part = i == weighted.Count - 1 ? left
                : Math.Clamp(Cents(amount * weighted[i].Weight / total), Math.Min(0, left), Math.Max(0, left));
            set(weighted[i], part);
            left -= part;
        }
    }

    // Odliczenie nie może przekroczyć tego, co zostało w stawce; nadmiar (np. po odliczeniu tylko z działalności) przejmują pozostałe stawki.
    private static void Deduct(decimal amount, List<Row> rows, Action<Row, decimal> add)
    {
        decimal excess = 0;
        Split(amount, rows, (row, part) =>
        {
            var used = Math.Min(part, row.Left);
            excess += part - used;
            add(row, used);
        });
        foreach (var row in rows)
        {
            var used = Math.Min(excess, row.Left);
            excess -= used;
            add(row, used);
        }
    }

    // Działalność według stawek: udział w ewidencji (zaokrąglany raz na stawkę), przychody spoza firmy, dane otwarcia.
    private static LumpSumAmount[] BusinessAmounts(LumpSumInput input, IEnumerable<LumpSumAdjustmentAmount> adjustments, int since, int to) =>
        LumpSumAmount.Sum(input.Months.Where(x => x.Period / 100 == input.Year && x.Period % 100 >= since && x.Period % 100 <= to)
            .SelectMany(m => m.Amounts.Select(a => (a.Rate, m.ShareNumerator, m.ShareDenominator, a.Amount)))
            .GroupBy(x => x.Rate)
            .Select(g => new LumpSumAmount(g.Key, Cents(g.GroupBy(x => (x.ShareNumerator, x.ShareDenominator))
                .Sum(s => s.Sum(x => x.Amount) * s.Key.ShareNumerator / s.Key.ShareDenominator))))
            .Concat(adjustments.Where(x => LumpSumAdjustmentKinds.NeedsRate(x.Kind) && x.Period % 100 >= since && x.Period % 100 <= to).Select(x => new LumpSumAmount(x.Rate ?? 0, x.Amount))));

    // Przychody samego okresu — tylko do pokazania i sumowania (ADR-085 §5.1), nie wchodzą do obliczenia. Działalność to różnica sum od początku roku,
    // więc okresy razem dają dokładnie kwotę roku, bez groszy z zaokrąglania udziału.
    public static LumpSumPeriodRevenue RevenueOf(LumpSumInput input, int period)
    {
        var to = period % 100;
        var since = input.Mode == AdvancePaymentModes.Quarterly ? to - 2 : to;
        var adjustments = input.Adjustments.Where(x => x.Period / 100 == input.Year).ToArray();
        decimal Business(int month) => BusinessAmounts(input, adjustments, 1, month).Sum(x => x.Amount);
        bool In(int month) => month >= since && month <= to;
        return new(Business(to) - Business(since - 1),
            adjustments.Where(x => x.Kind == LumpSumAdjustmentKinds.OpeningRent && In(x.Period % 100)).Sum(x => x.Amount)
                + input.Rents.Where(x => x.ReceivedOn.Year == input.Year && In(x.ReceivedOn.Month)).Sum(x => x.Amount),
            [.. input.Months.Where(x => x.Period / 100 == input.Year && In(x.Period % 100)).OrderBy(x => x.Period).Select(x => new LumpSumShare(x.ShareNumerator, x.ShareDenominator)).Distinct()]);
    }

    private static LumpSumPeriod Calculate(LumpSumInput input, TaxRuleSet rules, int period, State state, int? blocked)
    {
        var blocking = new List<string>();
        var info = new List<string>();
        if (blocked is { } first) blocking.Add($"Najpierw wyjaśnij uwagi w okresie {ClosedPeriodAreas.Month(first)} — ryczałt zależy od wcześniejszych okresów.");
        else blocking.AddRange((input.Problems ?? []).Where(x => x.Blocking && x.FromPeriod <= period).Select(x => x.Text).Distinct());
        var separate = input.Method is LumpSumMethods.Separate or LumpSumMethods.SeparateCarry;
        var start = input.Mode == AdvancePaymentModes.Quarterly ? period - 2 : period;
        var (from, month) = (separate ? start % 100 : 1, period % 100);
        var adjustments = input.Adjustments.Where(x => x.Period / 100 == input.Year && x.Period <= period).ToList();
        decimal Adjustment(string kind, int since = 1, int to = 12) => adjustments.Where(x => x.Kind == kind && x.Period % 100 >= since && x.Period % 100 <= to).Sum(x => x.Amount);
        decimal Paid(string kind, int since, int to) =>
            input.Contributions.Where(x => x.Kind == kind && x.PaidOn.Year == input.Year && x.PaidOn.Month >= since && x.PaidOn.Month <= to).Sum(x => x.Amount);

        LumpSumAmount[] Business(int since, int to) => BusinessAmounts(input, adjustments, since, to);
        decimal RentIn(int since, int to) => Adjustment(LumpSumAdjustmentKinds.OpeningRent, since, to)
            + input.Rents.Where(x => x.ReceivedOn.Year == input.Year && x.ReceivedOn.Month >= since && x.ReceivedOn.Month <= to).Sum(x => x.Amount);

        var values = new TaxRuleValues(rules, (name, since, to) => name switch
        {
            TaxRuleNames.Revenue => Business(since, to).Sum(x => x.Amount) + RentIn(since, to),
            TaxRuleNames.BusinessRevenue => Business(since, to).Sum(x => x.Amount),
            TaxRuleNames.RentRevenue => RentIn(since, to),
            TaxRuleNames.Social => Paid(SocialContributionKinds.Social, since, to) + Adjustment(LumpSumAdjustmentKinds.OpeningSocial, since, to),
            TaxRuleNames.Health => Paid(SocialContributionKinds.Health, since, to) + Adjustment(LumpSumAdjustmentKinds.OpeningHealth, since, to),
            TaxRuleNames.OtherDeduction => Adjustment(LumpSumAdjustmentKinds.OtherDeduction, since, to),
            TaxRuleNames.Loss => input.LossDeduction,
            TaxRuleNames.Month => to,
            TaxRuleNames.Year => input.Year,
            _ => TaxRuleNames.RateOf(name) is { } rate ? Business(since, to).FirstOrDefault(x => x.Rate == rate)?.Amount ?? 0
                : TaxStepRunner.Own(rules, input.Own, input.FirstPeriod % 100, name, since, to)
        });
        var errors = new List<string>();
        var runner = new TaxStepRunner(values, state.Steps, from, month, input.Method, errors);

        // 1–2. Przychody okresu: działalność i najem prywatny do progu w kolejności otrzymania, nadwyżka wyższą stawką (art. 12 ust. 1 pkt 4, ust. 13 i 14).
        var threshold = runner.Parameter(input.JointRent ? TaxRuleNames.JointRentThreshold : TaxRuleNames.RentThreshold);
        decimal Rate(string name) => runner.Parameter(name) * 100;
        var (low, high, related) = (Rate(TaxRuleNames.RentRate), Rate(TaxRuleNames.RentHighRate), Rate(TaxRuleNames.RentRelatedHighRate));
        LumpSumAmount[] Rent(int to)
        {
            var amounts = new List<LumpSumAmount>();
            var below = threshold;
            IEnumerable<(decimal Amount, bool Related)> rents = [(Adjustment(LumpSumAdjustmentKinds.OpeningRent, 1, to), false),
                .. input.Rents.Where(x => x.ReceivedOn.Year == input.Year && x.ReceivedOn.Month <= to).OrderBy(x => x.ReceivedOn).Select(x => (x.Amount, x.RelatedParty))];
            foreach (var (amount, isRelated) in rents)
            {
                var part = Math.Min(below, amount);
                below -= part;
                amounts.Add(new(low, part));
                amounts.Add(new(isRelated ? related : high, amount - part));
            }
            return LumpSumAmount.Sum(amounts);
        }
        IEnumerable<(string Source, decimal Rate, decimal Amount)> revenues =
        [
            .. Business(from, month).Select(x => (LumpSumSources.Business, x.Rate, x.Amount)),
            .. (from == 1 ? Rent(month) : LumpSumAmount.Subtract(Rent(month), Rent(from - 1))).Select(x => (LumpSumSources.Rent, x.Rate, x.Amount))
        ];
        if (separate) revenues = [.. revenues.Concat(state.Negative.Select(x => (x.Key.Source, x.Key.Rate, x.Value))).GroupBy(x => (x.Item1, x.Item2))
            .OrderBy(x => x.Key.Item1).ThenByDescending(x => x.Key.Item2).Select(g => (g.Key.Item1, g.Key.Item2, g.Sum(x => x.Item3)))];
        var rows = revenues.Where(x => x.Amount != 0).Select(x => new Row(x.Source, x.Rate, x.Amount)).ToList();
        var rentTotal = RentIn(1, month);
        if (rentTotal > threshold) info.Add($"Najem prywatny przekroczył {Money(threshold)} — nadwyżka jest opodatkowana wyższą stawką.");
        state.Negative.Clear();
        foreach (var negative in rows.Where(x => x.Revenue < 0))
        {
            if (separate) state.Negative[(negative.Source, negative.Rate)] = negative.Revenue;
            info.Add($"Przychód według stawki {RevenueRecordRules.RateText(negative.Rate)} jest ujemny (korekty) — zmniejszenie przejdzie na kolejne okresy roku (art. 6 ust. 1e ustawy).");
        }
        if (rows.Where(x => x.Source == LumpSumSources.Business && rules.Rates.All(r => r.Rate != x.Rate)).Select(x => x.Rate).ToArray() is { Length: > 0 } unknown)
            errors.Add($"Przychody mają stawkę {RevenueRecordRules.RatesText(unknown)}, której nie ma w regułach „{rules.Name}” — popraw wpisy albo reguły.");

        // 3. Odliczenia od przychodu i niezapłacone faktury — w kolejności kroków zestawu, z podziałem na stawki.
        var firm = rows.Where(x => x.Source == LumpSumSources.Business).ToList();
        var liabilities = Adjustment(LumpSumAdjustmentKinds.UnpaidLiability) - Adjustment(LumpSumAdjustmentKinds.LiabilityPaid);
        var receivables = Adjustment(LumpSumAdjustmentKinds.UnpaidReceivable) - Adjustment(LumpSumAdjustmentKinds.ReceivablePaid);
        var increase = Math.Max(0, liabilities) + Math.Max(0, -receivables);
        var requested = Math.Max(0, receivables) + Math.Max(0, -liabilities);
        if (separate)
        {
            var change = increase - requested - state.Unpaid;
            (increase, requested) = (Math.Max(0, change), Math.Max(0, -change));
        }
        decimal decrease = 0;
        if (increase + requested > 0 && rules.Steps.All(x => x.Action != TaxRuleActions.Unpaid))
            errors.Add($"Wpisano korekty za niezapłacone faktury, ale reguły „{rules.Name}” ich nie przewidują — usuń korekty albo dodaj krok „Niezapłacone faktury”.");
        foreach (var step in rules.Steps.Where(x => x.Place == TaxRulePlaces.Base))
        {
            if (step.Action == TaxRuleActions.Unpaid)
            {
                if (increase > 0 && firm.All(x => x.Weight == 0))
                    errors.Add("Niezapłacone faktury zwiększają przychód, ale nie ma przychodów z działalności, według których można je podzielić na stawki.");
                else
                {
                    decrease = Math.Min(requested, firm.Sum(x => x.Left) + increase);
                    Split(increase - decrease, firm, (x, v) => x.Unpaid = v);
                    state.Unpaid += increase - decrease;
                }
                if (decrease < requested)
                    info.Add($"Niezapłacone faktury: {Money(requested - decrease)} nie zmniejsza przychodu tego okresu — przejdzie na kolejne okresy (art. 11 ust. 5 ustawy).");
                runner.Add(new(step.Name, step.Action, step.Place, step.Scope, step.Column, increase - requested, null, increase - decrease));
                continue;
            }
            var scope = step.Scope switch { TaxRuleScopes.Business => firm, TaxRuleScopes.Rent => rows.Where(x => x.Source == LumpSumSources.Rent).ToList(), _ => rows };
            var used = runner.Run(step, scope.Sum(x => x.Left));
            if (used < 0 && scope.All(x => x.Weight == 0)) errors.Add($"Krok „{step.Name}” zwiększa przychód, ale nie ma przychodów, według których można go podzielić na stawki.");
            Action<Row, decimal> add = step.Column switch
            {
                TaxRuleColumns.Loss => (x, v) => x.Loss += v,
                TaxRuleColumns.Social => (x, v) => x.Social += v,
                TaxRuleColumns.Health => (x, v) => x.Health += v,
                _ => (x, v) => x.Other += v
            };
            if (used > 0) Deduct(used, scope, add);
            else Split(used, scope, add);
        }

        // 4. Podstawa stawki w pełnych złotych, podatek stawki z groszami, odliczenia od podatku, ryczałt razem w pełnych złotych (schemat PIT-28).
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
        var gross = details.Sum(x => x.Tax);
        var net = runner.Tax(gross);
        var tax = Math.Max(0, IncomeTaxRules.RoundZloty(net));
        info.AddRange(runner.OverLimit());

        // 5. Ryczałt należny za okres i do wpłaty.
        if (blocked is null) blocking.AddRange(errors.Distinct());
        var earlier = state.Due + Adjustment(LumpSumAdjustmentKinds.OpeningDue);
        info.AddRange((input.Problems ?? []).Where(x => !x.Blocking && x.FromPeriod >= start && x.FromPeriod <= period).Select(x => x.Text));
        var paidEarlier = input.Payments.Where(x => x.Period / 100 == input.Year && x.Period < start).Sum(x => x.Amount);
        var paid = input.Payments.Where(x => x.Period >= start && x.Period <= period).Sum(x => x.Amount);
        var stopped = blocking.Count > 0;
        decimal Sum(Func<Row, decimal> column) => rows.Sum(column);
        return new(period, firm.Sum(x => x.Revenue), rows.Where(x => x.Source == LumpSumSources.Rent).Sum(x => x.Revenue), Sum(x => x.Loss), Sum(x => x.Social), Sum(x => x.Other),
            Sum(x => x.Health), increase, decrease, details.Sum(x => x.TaxBase), tax, earlier, stopped ? null : separate ? tax : Math.Max(0, tax - earlier), paidEarlier,
            stopped ? null : Math.Max(0, (separate ? earlier : 0) + tax - paidEarlier), paid, rules.DueDate(period), details, [.. blocking], [.. info.Distinct()],
            gross, gross - net, runner.Results);
    }
}
