using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Dane firmy i właściciela odczytane z bazy — jeszcze bez rozstrzygnięć. Records — ewidencja przychodów według miesięcy (cała firma),
// Mode i JointRent — wybór właściciela na rok (core.LumpSumYears).
public sealed record LumpSumSource(int Year, int LastPeriod, int ContactId, IncomeTaxOwner[] Owners, IncomeTaxFirmTerms[] Firm, LumpSumMonth[] Records,
    LumpSumRent[] Rents, IncomeTaxOwnedContribution[] Contributions, LumpSumAdjustmentAmount[] Adjustments, IncomeTaxPaymentAmount[] Payments,
    decimal LossDeduction, string? Mode, bool JointRent, string? Method = null, TaxOwnAmount[]? Own = null);

// ADR-085 §4.1 i §4.4: dane wejściowe kalkulatora ryczałtu. Brak albo niejednoznaczność danych daje Problem (nie ma czego liczyć)
// albo przeszkodę od miesiąca — program niczego nie zakłada.
public static class LumpSumSetup
{
    private static int Month(DateOnly date) => date.Year * 100 + date.Month;

    private static string Months(IEnumerable<int> months) => string.Join(", ", months.Distinct().Order().Select(ClosedPeriodAreas.Month));

    public static (string? Problem, LumpSumInput? Input) Build(TaxRuleBook book, LumpSumSource source)
    {
        var year = source.Year;
        if (!book.Years(IncomeTaxForms.LumpSum).Contains(year))
            return ($"Nie ma reguł ryczałtu na {year} r. — program niczego nie oblicza. Zestaw dodaje administrator (Ustawienia instalacji → Reguły podatkowe).", null);
        if (source.Owners.SingleOrDefault(x => x.ContactId == source.ContactId) is not { } owner)
            return ("Nie ma podatnika. Na karcie własnej firmy (Kontakty) dodaj kontakt ze stanowiskiem „Właściciel”.", null);

        var months = Enumerable.Range(1, 12).Select(x => year * 100 + x).ToArray();
        IncomeTaxFirmTerms? Firm(int month) => TaxYearSettingRules.EffectiveFor(source.Firm, x => x.FromPeriod, month);
        var active = months.SkipWhile(x => !RevenueRecordRules.KeepsRecords(Firm(x)?.Form)).TakeWhile(x => RevenueRecordRules.KeepsRecords(Firm(x)?.Form)).ToArray();
        var withLedger = months.Any(x => IncomeTaxForms.KeepsKpir(Firm(x)?.Form));

        // Własne przychody właściciela (najem prywatny, przychód spoza firmy) rozlicza się ryczałtem przy każdej formie firmy.
        var own = source.Rents.Select(x => Month(x.ReceivedOn))
            .Concat(source.Adjustments.Where(x => LumpSumAdjustmentKinds.NeedsRate(x.Kind) || x.Kind == LumpSumAdjustmentKinds.OpeningRent).Select(x => x.Period))
            .Where(x => x / 100 == year).ToArray();
        if (active.Length == 0 && own.Length == 0)
            return (Firm(months[11])?.Form is { } other
                ? $"W {year} r. forma opodatkowania firmy to „{IncomeTaxForms.Label(other)}”, a właściciel „{owner.Name}” nie ma najmu prywatnego — nie ma ryczałtu do obliczenia."
                : $"Nie ustalono formy opodatkowania na {year} r. (Ustawienia firmy → Podatki).", null);
        var first = active.Take(1).Concat(own).Min();
        var last = own.Length > 0 ? source.LastPeriod : Math.Min(source.LastPeriod, active[^1]);
        if (last < first) return ($"Ryczałt zaczyna się od {ClosedPeriodAreas.Month(first)} — nie ma jeszcze czego liczyć.", null);

        // Sposób wpłat: wybór na rok, a bez niego ustawienia z miesięcy ryczałtu. Wpłat zaliczek z księgi nie przenosimy na najem.
        var modes = source.Mode is { } chosen ? [chosen]
            : active.Select(x => OwnerTaxRules.EffectiveFor(owner.Terms, x)?.AdvancePayments ?? Firm(x)?.AdvancePayments).Distinct().ToArray();
        if (modes.Length == 0 || modes.Contains(null))
            return ($"Nie ustalono, jak właściciel „{owner.Name}” wpłaca ryczałt w {year} r. — miesięcznie czy kwartalnie. Wybierz to nad tabelą.", null);
        if (modes.Length > 1)
            return ($"Sposób wpłat właściciela „{owner.Name}” zmienia się w ustawieniach w trakcie {year} r. Powinien być jeden na cały rok — wybierz go nad tabelą.", null);
        if (modes[0] is not (AdvancePaymentModes.Monthly or AdvancePaymentModes.Quarterly))
            return ("W ryczałcie nie ma zaliczek uproszczonych — wybierz wpłaty miesięczne albo kwartalne nad tabelą.", null);

        var problems = new List<IncomeTaxProblem>();
        // Ewidencja poza miesiącami ryczałtu nie może po cichu wypaść z obliczenia.
        if (source.Records.Where(x => x.Period / 100 == year && !active.Contains(x.Period) && x.Amounts.Any(a => a.Amount != 0)).Select(x => x.Period).ToArray() is { Length: > 0 } outside)
            problems.Add(new(Math.Max(first, outside.Min()), $"Ewidencja przychodów ma wpisy w miesiącach bez ryczałtu ({Months(outside)}) — popraw wpisy albo formę opodatkowania (Ustawienia firmy → Podatki)."));

        // Udziały: w każdym miesiącu razem 100%.
        var all = source.Owners.Select(x => (OwnerTaxTerms[]?)x.Terms).ToList();
        if (active.Where(x => x <= last && !OwnerTaxRules.IsWhole(all, x)).Select(x => (int?)x).FirstOrDefault() is { } wrong)
            problems.Add(new(wrong, $"Udziały właścicieli w {ClosedPeriodAreas.Month(wrong)} nie dają razem 100% — uzupełnij je na karcie własnej firmy (Kontakty → Właściciel)."));
        (int Numerator, int Denominator) Share(IncomeTaxOwner person, int month) => OwnerTaxRules.ShareFor(person.Terms, source.Owners.Length, month);
        LumpSumMonth[] records =
        [
            .. active.Where(x => x <= last).Select(period =>
            {
                var (n, d) = Share(owner, period);
                return new LumpSumMonth(period, LumpSumAmount.Sum(source.Records.Where(x => x.Period == period).SelectMany(x => x.Amounts)), n, d);
            })
        ];

        // Składki zapłacone w miesiącach ryczałtu: wskazany właściciel albo — gdy jest tylko jeden wspólnik — on. Przy zmianie formy
        // w ciągu roku także oznaczone „Odliczona gdzie indziej”: w zaliczkach z księgi (ADR-084) znaczy to właśnie ryczałt.
        var partners = source.Owners.Where(x => active.Any(m => Share(x, m).Numerator > 0)).Select(x => x.ContactId).ToArray();
        var contributions = new List<IncomeTaxContribution>();
        foreach (var (contactId, value) in source.Contributions.Where(x => active.Contains(Month(x.Value.PaidOn))).OrderBy(x => x.Value.PaidOn))
        {
            var month = Math.Max(first, Month(value.PaidOn));
            if (value.Treatment == SocialContributionTreatments.Elsewhere && !withLedger) continue;
            if (contactId is null && partners.Length != 1)
                problems.Add(new(month, "Są składki ZUS bez wskazanego właściciela — uzupełnij kolumnę „Właściciel” (Składki ZUS)."));
            else if ((contactId ?? partners[0]) != owner.ContactId) continue;
            else if (value.Treatment == SocialContributionTreatments.InCosts)
                problems.Add(new(month, "Składki oznaczone „W kosztach księgi” nie są odliczone — w ryczałcie nie ma kosztów. Jeśli mają zmniejszyć przychód, oznacz je „Do odliczenia” (Składki ZUS).", false));
            else contributions.Add(value);
        }
        if (active.Length > 0 && source.Contributions.Any(x => Month(x.Value.PaidOn) / 100 == year && Firm(Month(x.Value.PaidOn)) is null))
            problems.Add(new(first, "Są składki ZUS zapłacone w miesiącach bez ustalonej formy opodatkowania — nie są odliczone (Ustawienia firmy → Podatki).", false));

        // Strata: przy zmianie formy w roku albo firmie z księgą odlicza się ją w zaliczkach (ADR-084), nie dwa razy.
        var loss = withLedger ? 0 : source.LossDeduction;
        if (withLedger && active.Length > 0 && source.LossDeduction > 0)
            problems.Add(new(first, "W tym roku firma prowadziła też księgę — stratę z lat ubiegłych odlicza ekran „Zaliczki na podatek dochodowy”.", false));

        return (null, new LumpSumInput(year, modes[0]!, first, last, records, source.Rents, source.JointRent, [.. contributions], source.Adjustments, source.Payments,
            loss, [.. problems], source.Method, source.Own));
    }
}
