using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Miesiąc całej firmy z księgi (albo ewidencji przychodów — wtedy bez kosztów); Outside — dlaczego miesiąc nie wchodzi do rozliczenia żadnego wspólnika.
public sealed record CompanyTaxMonth(int Period, decimal Revenue, decimal? Costs, LumpSumAmount[]? Rates = null, string? Outside = null);

// Rozliczenie okresu jednej osoby: Due za okres, Remaining od początku roku (z zaległymi).
public sealed record CompanyTaxSettlement(int Period, decimal? Due, decimal? Remaining, string[] Blocking);

public sealed record CompanyTaxPerson(string Name, string? Mode, string? Problem, CompanyTaxSettlement[] Settlements, IncomeTaxPaymentAmount[] Payments);

// ADR-084 §11.9: rok całej firmy — 12 miesięcy, 4 kwartały i rok. Podatku nie liczy: sumuje gotowe rozliczenia osób. Każdy wiersz powstaje z miesięcy, a nie z innych
// wierszy, więc nic nie wchodzi drugi raz. Kwoty nieznanej u jednej osoby nie zastępuje zero — suma jest wtedy pusta i mówi dlaczego.
public static class CompanyTaxYear
{
    public static CompanyTaxRow[] Build(int year, int last, IReadOnlyCollection<CompanyTaxMonth> months, IReadOnlyCollection<CompanyTaxPerson> people)
    {
        var rows = new List<CompanyTaxRow>();
        for (var month = 1; month <= 12; month++)
        {
            var period = year * 100 + month;
            rows.Add(Row(period, period, CompanyTaxRowKinds.Month));
            if (month % 3 == 0) rows.Add(Row(period - 2, period, CompanyTaxRowKinds.Quarter));
        }
        rows.Add(Row(year * 100 + 1, year * 100 + 12, CompanyTaxRowKinds.Year));
        return [.. rows];

        CompanyTaxRow Row(int from, int to, string kind)
        {
            var single = kind == CompanyTaxRowKinds.Month;
            var started = from <= last;
            CompanyTaxMonth[] toDate = [.. months.Where(x => x.Period <= to && x.Period <= last)], own = [.. toDate.Where(x => x.Period >= from)];
            var outside = single ? months.FirstOrDefault(x => x.Period == from)?.Outside : null;
            // Zaliczka kwartalna nie ma miesiąca — jest dopiero w wierszu kwartału i roku.
            CompanyTaxPersonAmounts[] amounts = [.. people.Where(x => !single || x.Mode != AdvancePaymentModes.Quarterly).Select(x => Person(x, from, to, started && outside is null)).OfType<CompanyTaxPersonAmounts>()];
            var quarterly = single && started && outside is null ? people.Where(x => x.Mode == AdvancePaymentModes.Quarterly).ToArray() : [];
            decimal? Sum(Func<CompanyTaxPersonAmounts, decimal?> amount) => amounts.Length == 0 || amounts.Any(x => amount(x) is null) ? null : amounts.Sum(amount);
            var costs = months.All(x => x.Costs is null) ? (decimal?)null : 0m;
            string[] blocking = [.. amounts.Where(x => x.Problem is not null).Select(x => $"{x.Name}: {x.Problem}")];
            var revenue = own.Sum(x => x.Revenue);
            var spent = own.Sum(x => x.Costs ?? 0);
            return new(to, kind, started ? revenue : null, started ? costs + spent : null, started ? toDate.Sum(x => x.Revenue) : null, started ? costs + toDate.Sum(x => x.Costs ?? 0) : null,
                Sum(x => x.Due), amounts.Length == 0 ? null : amounts.Sum(x => x.Paid), Sum(x => x.Remaining),
                !started ? "jeszcze nie rozliczany" : outside is not null ? outside : blocking.Length > 0 ? "suma zaliczek nieznana" : to > last ? $"stan do {ClosedPeriodAreas.Month(last)}"
                    : quarterly.Length > 0 ? quarterly.Length == people.Count ? "zaliczki w wierszu kwartału" : "część zaliczek w wierszu kwartału" : revenue == 0 && spent == 0 ? "bez obrotów" : "",
                amounts, blocking,
                [.. quarterly.Select(x => $"{x.Name} wpłaca co kwartał — ta zaliczka jest w wierszu kwartału, a nie miesiąca.")])
            {
                Rates = [.. own.SelectMany(x => x.Rates ?? []).GroupBy(x => x.Rate).Select(x => new LumpSumAmount(x.Key, x.Sum(a => a.Amount))).OrderByDescending(x => x.Rate)]
            };
        }
    }

    private static CompanyTaxPersonAmounts? Person(CompanyTaxPerson person, int from, int to, bool counted)
    {
        CompanyTaxSettlement[] settled = [.. person.Settlements.Where(x => x.Period >= from && x.Period <= to).OrderBy(x => x.Period)];
        IncomeTaxPaymentAmount[] payments = [.. person.Payments.Where(x => x.Period >= from && x.Period <= to)];
        var paid = payments.Sum(x => x.Amount);
        if (person.Problem is { } problem) return counted || payments.Length > 0 ? new(person.Name, person.Mode, null, paid, null, problem) : null;
        if (settled.Length == 0) return payments.Length > 0 ? new(person.Name, person.Mode, null, paid, null) : null;
        if (settled.FirstOrDefault(x => x.Due is null) is { } blocked)
            return new(person.Name, person.Mode, null, paid, null, blocked.Blocking.Length > 0 ? string.Join(" ", blocked.Blocking) : "rozliczenie jest wstrzymane.");
        // „Pozostaje” liczy się w rozliczeniu od początku roku razem z zaległymi, dlatego bierze się ostatni okres, a nie sumę okresów.
        return new(person.Name, person.Mode, settled.Sum(x => x.Due), paid, settled[^1].Remaining);
    }

    // Przyczyny braku rozliczeń: wspólna bez wyliczania osób, pozostałe — z nazwiskami.
    public static string? Problems(IReadOnlyCollection<CompanyTaxPerson> people)
    {
        string[] lines = [.. people.Where(x => !string.IsNullOrEmpty(x.Problem)).GroupBy(x => x.Problem!).Select(g => g.Count() == people.Count ? g.Key : string.Join(", ", g.Select(x => x.Name)) + ": " + g.Key)];
        return lines.Length == 0 ? null : string.Join("\n", lines);
    }
}
