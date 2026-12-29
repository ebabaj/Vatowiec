using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-084 §4: zaliczki na podatek dochodowy jednego podatnika (skala albo podatek liniowy), narastająco od początku roku.
// Jedyne miejsce obliczenia; bez bazy i bez daty bieżącej. Wcześniejsze okresy liczy zawsze od nowa z podanych danych.
public static class IncomeTaxCalculator
{
    private static string Money(decimal value) => value.ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")) + " zł";

    public static IncomeTaxPeriod[] Calculate(TaxRuleBook book, IncomeTaxInput input)
    {
        if (!OwnerTaxRules.Forms.Contains(input.Form)) throw new ArgumentException("Obsługiwane są skala i podatek liniowy.", nameof(input));
        if (Periods(input).All(x => book.For(input.Form, x) is null)) throw new ArgumentException($"Brak reguł podatkowych na rok {input.Year}.", nameof(input));
        if (input.Mode is not (AdvancePaymentModes.Monthly or AdvancePaymentModes.Quarterly or AdvancePaymentModes.Simplified)) throw new ArgumentException("Nieznany sposób wpłacania zaliczek.", nameof(input));
        var result = new List<IncomeTaxPeriod>();
        decimal due = 0;
        int? blocked = null;
        var steps = new TaxStepState();
        foreach (var period in Periods(input))
        {
            if (book.For(input.Form, period) is not { } rules)
            {
                result.Add(WithoutRules(input, period, due));
                blocked ??= period;
                continue;
            }
            var yearEnd = period % 100 == 12;
            // Wariant ze spisem liczy się z tego samego stanu kroków.
            var before = new TaxStepState();
            foreach (var (name, step) in steps.Steps) before.Steps[name] = step;
            var row = Period(input, rules, period, yearEnd && input.YearEndInventory, due, blocked, steps);
            // Ostatni okres roku ze spisem na 31 grudnia: pokazujemy oba warianty, wybiera użytkownik.
            if (yearEnd && row.Blocking.Length == 0 && input.Mode != AdvancePaymentModes.Simplified
                && input.Inventories?.Any(x => x.Period == period && x.Reason == KpirInventoryReasons.YearEnd) == true)
            {
                var other = Period(input, rules, period, !input.YearEndInventory, due, blocked, before);
                if (other.Blocking.Length == 0)
                    row = row with { Variant = new(!input.YearEndInventory, other.Income, other.TaxBase, other.Tax, other.Due!.Value, other.ToPay!.Value) };
            }
            result.Add(row);
            if (row.Due is { } x) due += x; else blocked ??= period;
        }
        return [.. result];
    }

    // Okresy od pierwszego do ostatniego miesiąca; kwartał oznacza się jego ostatnim miesiącem.
    public static IEnumerable<int> Periods(IncomeTaxInput input) => Periods(input.Year, input.Mode, input.FirstPeriod, input.LastPeriod);

    public static IEnumerable<int> Periods(int year, string mode, int first, int last)
    {
        var quarterly = mode == AdvancePaymentModes.Quarterly;
        for (var month = quarterly ? 3 : 1; month <= 12; month += quarterly ? 3 : 1)
        {
            var end = year * 100 + month;
            if (end >= first && end - (quarterly ? 2 : 0) <= last) yield return end;
        }
    }

    // Udział podatnika w kwotach księgi: miesiące o tym samym udziale razem, zaokrąglenie do grosza raz — na końcu.
    internal static decimal Share(IReadOnlyCollection<IncomeTaxMonth> months, Func<IncomeTaxMonth, decimal> amount) => decimal.Round(
        months.GroupBy(x => (x.ShareNumerator, x.ShareDenominator)).Sum(g => g.Sum(amount) * g.Key.ShareNumerator / g.Key.ShareDenominator),
        2, MidpointRounding.AwayFromZero);

    private static IncomeTaxPeriod WithoutRules(IncomeTaxInput input, int period, decimal dueEarlier) => new(period, 0, 0, 0, 0, 0, false, 0, 0, 0, 0, 0, 0, 0, 0, 0, dueEarlier, null, 0, null,
        false, input.Payments.Where(x => x.Period == period).Sum(x => x.Amount), new DateOnly(period / 100, period % 100, 20).AddMonths(1),
        [$"Nie ma reguł podatkowych na {ClosedPeriodAreas.Month(period)} — dodaj zestaw (Ustawienia instalacji → Reguły podatkowe)."], []);

    // Podatek od podstawy według progów; kwotę zmniejszającą wskazuje próg, w którym kończy się podstawa.
    private static decimal Tax(TaxRuleSet rules, TaxRuleValues values, TaxStepRunner runner, decimal taxBase)
    {
        decimal tax = 0;
        string? reduction = null;
        for (var i = 0; i < rules.Rates.Length && (i == 0 || taxBase > rules.Rates[i].From); i++)
        {
            var top = i + 1 < rules.Rates.Length ? Math.Min(taxBase, rules.Rates[i + 1].From) : taxBase;
            tax += (top - rules.Rates[i].From) * rules.Rates[i].Rate / 100;
            reduction = rules.Rates[i].Reduction;
        }
        values.Let(TaxRuleNames.TaxBase, taxBase);
        tax -= runner.Amount(reduction, "kwota zmniejszająca podatek");
        values.Let(TaxRuleNames.TaxBase, null);
        return tax;
    }

    // Podatek roczny od podstawy w pełnych złotych, bez ujemnego wyniku (ADR-103: zeznanie liczy go z tych samych progów co zaliczki).
    public static decimal AnnualTax(TaxRuleSet rules, decimal taxBase, List<string> problems)
    {
        var values = new TaxRuleValues(rules, (_, _, _) => null);
        return Math.Max(0, Tax(rules, values, new TaxStepRunner(values, new TaxStepState(), 1, 12, null, problems), taxBase));
    }

    private static decimal FullZloty(decimal tax) => Math.Max(0, IncomeTaxRules.RoundZloty(tax));

    private static IncomeTaxPeriod Period(IncomeTaxInput input, TaxRuleSet rules, int period, bool yearEndInventory, decimal dueEarlier, int? blocked, TaxStepState steps)
    {
        var blocking = new List<string>();
        var info = new List<string>();
        if (blocked is { } first) blocking.Add($"Najpierw wyjaśnij uwagi w okresie {ClosedPeriodAreas.Month(first)} — zaliczka zależy od wcześniejszych okresów.");
        else blocking.AddRange((input.Problems ?? []).Where(x => x.Blocking && x.FromPeriod <= period).Select(x => x.Text).Distinct());

        var months = input.Months.Where(x => x.Period >= input.FirstPeriod && x.Period <= period).ToList();
        var adjustments = input.Adjustments.Where(x => x.Period / 100 == input.Year && x.Period <= period).ToLookup(x => x.Kind, x => x.Amount);
        decimal Adjustment(string kind) => adjustments[kind].Sum();

        // 1–2. Udział w przychodach i kosztach (suma zaokrąglana raz), działalność poza firmą i dane otwarcia.
        var revenue = Share(months, x => x.Revenue);
        var costs = Share(months, x => x.Costs);
        var otherRevenue = Adjustment(TaxAdjustmentKinds.OtherRevenue) + Adjustment(TaxAdjustmentKinds.OpeningRevenue);
        var otherCosts = Adjustment(TaxAdjustmentKinds.OtherCosts) + Adjustment(TaxAdjustmentKinds.OpeningCosts);

        // 3. Różnica remanentów (art. 24 ust. 2) — tylko w okresie zakończonym spisem; następny okres wraca do różnicy z księgi.
        decimal difference = 0;
        var inventory = (input.Inventories ?? []).LastOrDefault(x => x.Period == period && Counts(x.Reason, yearEndInventory));
        if (inventory is not null && blocked is null)
        {
            var shares = months.Select(x => (x.ShareNumerator, x.ShareDenominator)).Distinct().ToList();
            if (input.OpeningInventory is not { } opening)
                blocking.Add($"Jest spis z natury na koniec {ClosedPeriodAreas.Month(period)}, ale nie ma spisu na początek roku — dodaj go w księdze (Spis z natury).");
            else if (shares.Count > 1)
                blocking.Add("Udział zmienił się w trakcie roku, a okres kończy się spisem z natury — program nie ustali, jaka część różnicy remanentów przypada na właściciela.");
            else
            {
                var (n, d) = shares.Count == 1 ? shares[0] : (1, 1);
                difference = decimal.Round((inventory.Value - opening) * n / d, 2, MidpointRounding.AwayFromZero);
                info.Add("Dochód uwzględnia różnicę między spisem z natury na koniec okresu i na początek roku.");
            }
        }

        // 4–9. Dochód i kroki zestawu: odliczenia najwyżej do pozostałego dochodu, niezapłacone faktury (art. 44 ust. 17–23).
        var income = revenue + otherRevenue - costs - otherCosts + difference;
        decimal Contributions(string kind, string treatment, int from, int to) => input.Contributions.Where(x => x.Kind == kind && x.Treatment == treatment
            && x.PaidOn.Year == input.Year && x.PaidOn.Month >= from && x.PaidOn.Month <= to).Sum(x => x.Amount);
        decimal Entered(string kind, int from, int to) => input.Adjustments.Where(x => x.Kind == kind && x.Period / 100 == input.Year && x.Period % 100 >= from && x.Period % 100 <= to
            && x.Period <= period).Sum(x => x.Amount);
        decimal Ledger(Func<IncomeTaxMonth, decimal> amount, int from, int to) => Share([.. months.Where(x => x.Period % 100 >= from && x.Period % 100 <= to)], amount);
        // Składki odliczane zapłacone w tym okresie — pomijane przy ustalaniu, ile zaliczki uproszczone odliczyły wcześniej.
        var skipHealth = false;
        decimal RevenueIn(int from, int to) => Ledger(x => x.Revenue, from, to) + Entered(TaxAdjustmentKinds.OtherRevenue, from, to) + Entered(TaxAdjustmentKinds.OpeningRevenue, from, to);
        decimal CostsIn(int from, int to) => Ledger(x => x.Costs, from, to) + Entered(TaxAdjustmentKinds.OtherCosts, from, to) + Entered(TaxAdjustmentKinds.OpeningCosts, from, to);
        var values = new TaxRuleValues(rules, (name, from, to) => name switch
        {
            TaxRuleNames.Revenue => RevenueIn(from, to),
            TaxRuleNames.Costs => CostsIn(from, to),
            TaxRuleNames.Income => RevenueIn(from, to) - CostsIn(from, to) + (to == period % 100 ? difference : 0),
            TaxRuleNames.Social => Contributions(SocialContributionKinds.Social, SocialContributionTreatments.Deduct, from, to) + Entered(TaxAdjustmentKinds.OpeningSocial, from, to),
            TaxRuleNames.Health => Contributions(SocialContributionKinds.Health, SocialContributionTreatments.Deduct, from, skipHealth ? Math.Min(to, period % 100 - 1) : to)
                + Entered(TaxAdjustmentKinds.OpeningHealth, from, to),
            TaxRuleNames.HealthInCosts => Contributions(SocialContributionKinds.Health, SocialContributionTreatments.InCosts, from, to),
            TaxRuleNames.OtherDeduction => Entered(TaxAdjustmentKinds.OtherDeduction, from, to),
            TaxRuleNames.Loss => input.LossDeduction,
            TaxRuleNames.Month => to,
            TaxRuleNames.Year => input.Year,
            _ => TaxStepRunner.Own(rules, input.Own, input.FirstPeriod % 100, name, from, to)
        });
        var errors = new List<string>();
        var runner = new TaxStepRunner(values, steps, 1, period % 100, null, errors);

        var liabilities = Adjustment(TaxAdjustmentKinds.UnpaidLiability) - Adjustment(TaxAdjustmentKinds.LiabilityPaid);
        var receivables = Adjustment(TaxAdjustmentKinds.UnpaidReceivable) - Adjustment(TaxAdjustmentKinds.ReceivablePaid);
        var increase = Math.Max(0, liabilities) + Math.Max(0, -receivables);
        var requested = Math.Max(0, receivables) + Math.Max(0, -liabilities);
        if (increase + requested > 0 && rules.Steps.All(x => x.Action != TaxRuleActions.Unpaid))
            errors.Add($"Wpisano korekty za niezapłacone faktury, ale reguły „{rules.Name}” ich nie przewidują — usuń korekty albo dodaj krok „Niezapłacone faktury”.");
        decimal loss = 0, social = 0, health = 0, other = 0, decrease = 0;
        // Strata podatkowa okresu: zwiększenie najpierw ją zmniejsza.
        var left = income;
        foreach (var step in rules.Steps.Where(x => x.Place == TaxRulePlaces.Base))
        {
            if (step.Action == TaxRuleActions.Unpaid)
            {
                left += increase;
                decrease = Math.Min(Math.Max(0, left), requested);
                left -= decrease;
                runner.Add(new(step.Name, step.Action, step.Place, step.Scope, step.Column, increase - requested, null, increase - decrease));
                continue;
            }
            var used = runner.Run(step, Math.Max(0, left));
            left -= used;
            if (step.Column == TaxRuleColumns.Loss) loss += used;
            else if (step.Column == TaxRuleColumns.Social) social += used;
            else if (step.Column == TaxRuleColumns.Health) health += used;
            else other += used;
        }
        left = Math.Max(0, left);
        if (decrease < requested)
            info.Add($"Z niezapłaconych faktur {Money(requested - decrease)} nie zmniejsza dochodu tego okresu — przejdzie na kolejne okresy roku.");

        // 10–11. Podstawa i podatek w pełnych złotych; odliczenia od podatku przed zaokrągleniem.
        var taxBase = IncomeTaxRules.RoundZloty(left);
        var gross = Math.Max(0, Tax(rules, values, runner, taxBase));
        var net = runner.Tax(gross);
        var tax = FullZloty(net);
        info.InsertRange(0, runner.OverLimit());

        // 12–13. Zaliczka należna i do wpłaty.
        var earlier = dueEarlier + Adjustment(TaxAdjustmentKinds.OpeningAdvance);
        var start = input.Mode == AdvancePaymentModes.Quarterly ? period - 2 : period;
        info.AddRange((input.Problems ?? []).Where(x => !x.Blocking && x.FromPeriod >= start && x.FromPeriod <= period).Select(x => x.Text));
        var paidEarlier = input.Payments.Where(x => x.Period / 100 == input.Year && x.Period < start).Sum(x => x.Amount);
        var paidNow = input.Payments.Where(x => x.Period >= start && x.Period <= period).Sum(x => x.Amount);
        IncomeTaxSimplifiedBase? simplified = null;
        decimal advance, toPay;
        var maySkip = false;
        if (input.Mode == AdvancePaymentModes.Simplified)
        {
            simplified = (input.SimplifiedBases ?? []).Where(x => x.FromPeriod / 100 == input.Year && x.FromPeriod <= period).MaxBy(x => x.FromPeriod);
            advance = 0;
            if (simplified is null) { if (blocked is null) blocking.Add("Zaliczki uproszczone: wpisz dochód z zeznania (Podstawa uproszczona)."); }
            else if (simplified.Income <= runner.Parameter(TaxRuleNames.FreeIncome))
            {
                if (blocked is null)
                    blocking.Add($"Dochód z zeznania za {simplified.ReturnYear} r. nie przekracza {Money(runner.Parameter(TaxRuleNames.FreeIncome))} — " + (simplified.ReturnYear == input.Year - 2
                        ? $"wpisz dochód z zeznania za {input.Year - 3} r." : "zaliczki uproszczone są niedostępne (art. 44 ust. 6b)."));
            }
            else
            {
                // Art. 44 ust. 6b–6j: zaliczka od dochodu z zeznania mniej odliczenie składki zdrowotnej zapłaconej w tym miesiącu — różnica
                // odliczenia od początku roku ze składką tego miesiąca i bez niej, więc limit roczny działa sam.
                values.Let(TaxRuleNames.ReturnIncome, simplified.Income);
                values.Let(TaxRuleNames.ReturnTax, FullZloty(Tax(rules, values, runner, IncomeTaxRules.RoundZloty(simplified.Income))));
                var month = runner.Parameter(TaxRuleNames.SimplifiedAdvance);
                var deduction = runner.Parameter(TaxRuleNames.SimplifiedDeduction);
                skipHealth = true;
                deduction -= runner.Parameter(TaxRuleNames.SimplifiedDeduction);
                skipHealth = false;
                advance = FullZloty(month - Math.Max(0, deduction));
            }
            toPay = Math.Max(0, earlier + advance - paidEarlier);
            info.Add($"Podatek wynikający z księgi od początku roku: {Money(tax)}; zaliczki uproszczone razem: {Money(earlier + advance)}.");
        }
        else
        {
            advance = Math.Max(0, tax - earlier);
            toPay = Math.Max(0, tax - paidEarlier);
            var skip = runner.Parameter(TaxRuleNames.SkipPayment);
            maySkip = toPay > 0 && toPay <= skip;
            if (maySkip) info.Add($"Różnica nie przekracza {skip.ToString("#,##0.##", System.Globalization.CultureInfo.GetCultureInfo("pl-PL"))} zł — zaliczki można nie wpłacać; przejdzie na następny okres (art. 44 ust. 15).");
        }
        if (period % 100 == 12)
            info.Add($"Zaliczkę za ostatni okres roku wpłaca się do {rules.DueDate(period):dd.MM.yyyy}.");
        if (blocked is null) blocking.AddRange(errors.Distinct());
        var stopped = blocking.Count > 0;
        return new(period, revenue, costs, otherRevenue, otherCosts, difference, yearEndInventory, income, loss, social, health, other, increase, decrease,
            taxBase, tax, earlier, stopped ? null : advance, paidEarlier, stopped ? null : toPay, !stopped && maySkip, paidNow,
            rules.DueDate(period), [.. blocking], [.. info], null, simplified?.Income, simplified?.ReturnYear, gross - net, runner.Results);
    }

    private static bool Counts(string reason, bool yearEnd) => reason switch
    {
        KpirInventoryReasons.Monthly or KpirInventoryReasons.TaxOffice => true,
        KpirInventoryReasons.YearEnd => yearEnd,
        _ => false
    };
}
