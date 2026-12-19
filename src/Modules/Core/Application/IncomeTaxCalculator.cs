using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-084 §4: zaliczki na podatek dochodowy jednego podatnika (skala albo podatek liniowy), narastająco od początku roku.
// Jedyne miejsce obliczenia; bez bazy i bez daty bieżącej. Wcześniejsze okresy liczy zawsze od nowa z podanych danych.
public static class IncomeTaxCalculator
{
    public const decimal SkipLimit = 1_000; // art. 44 ust. 15 ustawy o PIT

    private static int Month(DateOnly date) => date.Year * 100 + date.Month;

    private static string Money(decimal value) => value.ToString("#,##0.00", System.Globalization.CultureInfo.GetCultureInfo("pl-PL")) + " zł";

    public static IncomeTaxPeriod[] Calculate(IncomeTaxInput input)
    {
        var rules = IncomeTaxRules.TaxYearFor(input.Year) ?? throw new ArgumentException($"Brak reguł podatkowych na rok {input.Year}.", nameof(input));
        if (!OwnerTaxRules.Forms.Contains(input.Form)) throw new ArgumentException("Obsługiwane są skala i podatek liniowy.", nameof(input));
        if (input.Mode is not (AdvancePaymentModes.Monthly or AdvancePaymentModes.Quarterly or AdvancePaymentModes.Simplified)) throw new ArgumentException("Nieznany sposób wpłacania zaliczek.", nameof(input));
        var result = new List<IncomeTaxPeriod>();
        decimal due = 0;
        int? blocked = null;
        foreach (var period in Periods(input))
        {
            var yearEnd = period % 100 == 12;
            var row = Period(input, rules, period, yearEnd && input.YearEndInventory, due, blocked);
            // Ostatni okres roku ze spisem na 31 grudnia: pokazujemy oba warianty, wybiera użytkownik.
            if (yearEnd && row.Blocking.Length == 0 && input.Mode != AdvancePaymentModes.Simplified
                && input.Inventories?.Any(x => x.Period == period && x.Reason == KpirInventoryReasons.YearEnd) == true)
            {
                var other = Period(input, rules, period, !input.YearEndInventory, due, blocked);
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

    private static IncomeTaxPeriod Period(IncomeTaxInput input, IncomeTaxRules.TaxYearRules rules, int period, bool yearEndInventory, decimal dueEarlier, int? blocked)
    {
        var blocking = new List<string>();
        var info = new List<string>();
        if (blocked is { } first) blocking.Add($"Najpierw wyjaśnij uwagi w okresie {ClosedPeriodAreas.Month(first)} — zaliczka zależy od wcześniejszych okresów.");
        else blocking.AddRange((input.Problems ?? []).Where(x => x.Blocking && x.FromPeriod <= period).Select(x => x.Text).Distinct());

        var months = input.Months.Where(x => x.Period >= input.FirstPeriod && x.Period <= period).ToList();
        var adjustments = input.Adjustments.Where(x => x.Period / 100 == input.Year && x.Period <= period).ToLookup(x => x.Kind, x => x.Amount);
        decimal Adjustment(string kind) => adjustments[kind].Sum();

        // 1–2. Udział w przychodach i kosztach (suma zaokrąglana raz), działalność poza firmą i dane otwarcia.
        decimal Share(Func<IncomeTaxMonth, decimal> amount) => decimal.Round(
            months.GroupBy(x => (x.ShareNumerator, x.ShareDenominator)).Sum(g => g.Sum(amount) * g.Key.ShareNumerator / g.Key.ShareDenominator),
            2, MidpointRounding.AwayFromZero);
        var revenue = Share(x => x.Revenue);
        var costs = Share(x => x.Costs);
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

        // 4–8. Dochód i odliczenia — każde najwyżej do pozostałego dochodu.
        var income = revenue + otherRevenue - costs - otherCosts + difference;
        var left = Math.Max(0, income);
        decimal Deduct(decimal amount)
        {
            var used = Math.Min(left, Math.Max(0, amount));
            left -= used;
            return used;
        }
        var contributions = input.Contributions.Where(x => x.PaidOn.Year == input.Year && Month(x.PaidOn) <= period).ToList();
        decimal Paid(string kind, string treatment) => contributions.Where(x => x.Kind == kind && x.Treatment == treatment).Sum(x => x.Amount);
        var loss = Deduct(input.LossDeduction);
        var social = Deduct(Paid(SocialContributionKinds.Social, SocialContributionTreatments.Deduct) + Adjustment(TaxAdjustmentKinds.OpeningSocial));
        decimal health = 0;
        if (input.Form == IncomeTaxForms.Linear)
        {
            var paid = Paid(SocialContributionKinds.Health, SocialContributionTreatments.Deduct) + Adjustment(TaxAdjustmentKinds.OpeningHealth);
            var limit = Math.Max(0, rules.HealthLimit - Paid(SocialContributionKinds.Health, SocialContributionTreatments.InCosts));
            if (paid > limit) info.Add($"Składka zdrowotna ponad roczny limit {Money(rules.HealthLimit)} nie jest odliczana.");
            health = Deduct(Math.Min(paid, limit));
        }
        var other = Deduct(Adjustment(TaxAdjustmentKinds.OtherDeduction));

        // 9. Niezapłacone faktury (art. 44 ust. 17–23): zwiększenie najpierw zmniejsza stratę, zmniejszenie działa do wysokości dochodu.
        var liabilities = Adjustment(TaxAdjustmentKinds.UnpaidLiability) - Adjustment(TaxAdjustmentKinds.LiabilityPaid);
        var receivables = Adjustment(TaxAdjustmentKinds.UnpaidReceivable) - Adjustment(TaxAdjustmentKinds.ReceivablePaid);
        var increase = Math.Max(0, liabilities) + Math.Max(0, -receivables);
        left = Math.Max(0, (income < 0 ? income : left) + increase);
        var requested = Math.Max(0, receivables) + Math.Max(0, -liabilities);
        var decrease = Deduct(requested);
        if (decrease < requested)
            info.Add($"Z niezapłaconych faktur {Money(requested - decrease)} nie zmniejsza dochodu tego okresu — przejdzie na kolejne okresy roku.");

        // 10–11. Podstawa i podatek w pełnych złotych.
        var taxBase = IncomeTaxRules.RoundZloty(left);
        var tax = rules.Tax(input.Form, taxBase);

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
            else if (simplified.Income <= rules.FreeIncome)
            {
                if (blocked is null)
                    blocking.Add($"Dochód z zeznania za {simplified.ReturnYear} r. nie przekracza {Money(rules.FreeIncome)} — " + (simplified.ReturnYear == input.Year - 2
                        ? $"wpisz dochód z zeznania za {input.Year - 3} r." : "zaliczki uproszczone są niedostępne (art. 44 ust. 6b)."));
            }
            else advance = SimplifiedAdvance(input, rules, simplified, period);
            toPay = Math.Max(0, earlier + advance - paidEarlier);
            info.Add($"Podatek wynikający z księgi od początku roku: {Money(tax)}; zaliczki uproszczone razem: {Money(earlier + advance)}.");
        }
        else
        {
            advance = Math.Max(0, tax - earlier);
            toPay = Math.Max(0, tax - paidEarlier);
            maySkip = toPay > 0 && toPay <= SkipLimit;
            if (maySkip) info.Add("Różnica nie przekracza 1 000 zł — zaliczki można nie wpłacać; przejdzie na następny okres (art. 44 ust. 15).");
        }
        if (period % 100 == 12)
            info.Add("Zaliczkę za ostatni okres roku wpłaca się do 20 stycznia.");
        var stopped = blocking.Count > 0;
        return new(period, revenue, costs, otherRevenue, otherCosts, difference, yearEndInventory, income, loss, social, health, other, increase, decrease,
            taxBase, tax, earlier, stopped ? null : advance, paidEarlier, stopped ? null : toPay, !stopped && maySkip, paidNow,
            IncomeTaxRules.AdvanceDueDate(period), [.. blocking], [.. info], null, simplified?.Income, simplified?.ReturnYear);
    }

    private static bool Counts(string reason, bool yearEnd) => reason switch
    {
        KpirInventoryReasons.Monthly or KpirInventoryReasons.TaxOffice => true,
        KpirInventoryReasons.YearEnd => yearEnd,
        _ => false
    };

    // Art. 44 ust. 6b, 6h, 6j: 1/12 podatku od dochodu z zeznania według reguł roku zaliczki; przy liniowym mniej o 19 %
    // składki zdrowotnej zapłaconej w tym miesiącu, w ramach rocznego limitu (wspólnego ze składkami w kosztach).
    private static decimal SimplifiedAdvance(IncomeTaxInput input, IncomeTaxRules.TaxYearRules rules, IncomeTaxSimplifiedBase from, int period)
    {
        var advance = rules.Tax(input.Form, IncomeTaxRules.RoundZloty(from.Income)) / 12;
        if (input.Form == IncomeTaxForms.Linear)
        {
            decimal Paid(int from, int to, string treatment) => input.Contributions.Where(x => x.Kind == SocialContributionKinds.Health
                && x.Treatment == treatment && Month(x.PaidOn) >= from && Month(x.PaidOn) <= to).Sum(x => x.Amount);
            var january = input.Year * 100 + 1;
            var opening = input.Adjustments.Where(x => x.Kind == TaxAdjustmentKinds.OpeningHealth && x.Period / 100 == input.Year && x.Period <= period).Sum(x => x.Amount);
            var used = Paid(january, period - 1, SocialContributionTreatments.Deduct) + Paid(january, period, SocialContributionTreatments.InCosts) + opening;
            advance -= rules.LinearRate * Math.Min(Paid(period, period, SocialContributionTreatments.Deduct), Math.Max(0, rules.HealthLimit - used));
        }
        return Math.Max(0, IncomeTaxRules.RoundZloty(advance));
    }
}
