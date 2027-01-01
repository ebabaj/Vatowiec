using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-084 §11.9 i ADR-085 §5.2: „Cała firma” — miesiące, kwartały i rok firmy wprost z księgi albo ewidencji, a obok suma rozliczeń wspólników. Widok tylko
// do odczytu: wpłaty i zapis rozliczenia należą do osób, więc robi się je w widoku podatnika albo wszystkich podatników.
public abstract partial class TaxYearViewModel
{
    public static readonly TaxCodeChoice CompanyChoice = new("#", "Cała firma");
    protected bool company;
    private CompanyTaxYearResponse? companyYear;
    public bool IsCompany => company && IsPeriods;
    public bool RemembersCompany => company; // powrót na ekran, np. z księgi

    protected abstract Task<CompanyTaxYearResponse> ReadCompany();

    // Odczyt całej firmy; fałsz — wspólników już nie ma, więc zostaje zwykły ekran jednego podatnika.
    protected async Task<bool> ReadCompanyYear()
    {
        var response = await ReadCompany();
        if (IsOutdated || !IsCompany) return true;
        if (response.Owners.Length < 2) { company = false; return false; }
        companyYear = response;
        AcceptRules(rules, response.Years, []);
        Accept(response.Owners, contactId, [.. response.Rows.Select(CompanyRow)]);
        return true;
    }

    private static IncomeTaxTableRow CompanyRow(CompanyTaxRow x)
    {
        var (order, name) = x.Kind switch
        {
            CompanyTaxRowKinds.Year => (x.Period * 10 + 2, $"Rok {x.Period / 100}"),
            CompanyTaxRowKinds.Quarter => (x.Period * 10 + 1, PeriodName(x.Period, AdvancePaymentModes.Quarterly)),
            _ => (x.Period * 10, ClosedPeriodAreas.Month(x.Period))
        };
        var period = new PeriodCell(order, name);
        return new(Periods, x, column => column switch
        {
            "Period" => period,
            "Revenue" => x.Revenue,
            "Costs" => x.Costs,
            "Income" => x.Income,
            "RevenueToDate" => x.RevenueToDate,
            "CostsToDate" => x.CostsToDate,
            "IncomeToDate" => x.IncomeToDate,
            "Due" => x.Due,
            "Paid" => x.Paid,
            "Remaining" => x.Remaining,
            "State" => x.State,
            "Notes" => string.Join(" ", x.Blocking.Concat(x.Info)) is { Length: > 0 } notes ? notes : null,
            _ => null
        })
        { IsSummary = x.Kind != CompanyTaxRowKinds.Month };
    }

    protected CompanyTaxRow? SelectedCompanyRow => IsCompany ? current?.Item as CompanyTaxRow : null;

    // Na początku wskazany jest ostatni miesiąc, który ma kwoty.
    private IncomeTaxTableRow? LastCounted() => rows.LastOrDefault(x => x.Item is CompanyTaxRow { Kind: CompanyTaxRowKinds.Month, Revenue: not null }) ?? rows.FirstOrDefault();

    protected string CompanyProblem => companyYear?.Problem ?? "";

    private string CompanyCount
    {
        get
        {
            int Of(IncomeTaxTableRow[] items, bool summary) => items.Count(x => x.IsSummary == summary);
            return TableCounts.Text("Miesiące", TableCounts.Local(Of(rows, false), Of(all, false)), Of(rows, false), false) + (Of(rows, true) is > 0 and var summaries ? $" · podsumowania: {summaries}" : "");
        }
    }

    // Limit ksiąg rachunkowych (i ryczałtu) — pod tabelą; zbliżanie się do limitu jest ostrzeżeniem.
    public TurnoverLimit[] Limits => IsCompany ? companyYear?.Limits ?? [] : [];
    public bool HasLimits => Limits.Length > 0;

    protected string CompanyTitle => SelectedCompanyRow is { } x ? $"Cała firma — {current!.Cell("Period")}" + (x.Revenue is null ? "" : ": skąd są kwoty") : "";
    protected string CompanyBlocking => SelectedCompanyRow is { Blocking.Length: > 0 } x ? "Suma zaliczek jest nieznana, dopóki nie wyjaśni się rozliczeń:\n" + string.Join("\n", x.Blocking) : "";
    protected string CompanyInfo => SelectedCompanyRow is { } x ? string.Join("\n", x.Info.Concat(companyYear?.Info ?? [])
        .Append("Spółka sama nie płaci podatku dochodowego — kwoty do zapłaty są sumą rozliczeń wspólników. Przychody spoza firmy i dane otwarcia są tylko w rozliczeniach osób.")) : "";

    // Księga albo ewidencja, z której wynika wiersz.
    protected (int From, int To)? CompanyRange => SelectedCompanyRow is { Revenue: not null } x
        ? (x.Kind switch { CompanyTaxRowKinds.Year => x.Period / 100 * 100 + 1, CompanyTaxRowKinds.Quarter => x.Period - 2, _ => x.Period }, x.Period) : null;

    protected IncomeTaxStep[] CompanySteps(string due)
    {
        if (SelectedCompanyRow is not { } x) return [];
        var steps = new List<IncomeTaxStep>();
        if (x.Revenue is not null) steps.Add(new("Przychody firmy za okres", Zloty(x.Revenue), x.Costs is null));
        steps.AddRange(x.Rates.Select(r => new IncomeTaxStep($"w tym {RevenueRecordRules.RateText(r.Rate)}", Zloty(r.Amount))));
        if (x.Costs is not null)
        {
            steps.Add(new("Koszty firmy za okres", "− " + Zloty(x.Costs)));
            steps.Add(new(x.Income < 0 ? "Strata firmy za okres" : "Dochód firmy za okres", Zloty(x.Income), true));
        }
        foreach (var person in x.People) steps.Add(new($"{due} — {person.Name}", Zloty(person.Due)));
        if (x.People.Length > 0) steps.Add(new($"{due} razem", Zloty(x.Due), true));
        foreach (var person in x.People.Where(p => p.Paid != 0)) steps.Add(new($"Wpłacono — {person.Name}", "− " + Zloty(person.Paid)));
        foreach (var person in x.People) steps.Add(new($"Pozostaje na koniec okresu — {person.Name}", Zloty(person.Remaining)));
        if (x.People.Length > 0) steps.Add(new("Pozostaje razem", Zloty(x.Remaining), true));
        return [.. steps];
    }

    // „Razem” w arkuszu: przychody, koszty i dochód za okres — z miesięcy, a gdy filtr zostawił same podsumowania, z kwartałów albo roku. Kwot narastająco, zaliczek
    // (kwartalne nie mają miesiąca) i pozostałych do zapłaty się nie sumuje; razem za rok podaje wiersz roku.
    public static (IReadOnlyDictionary<string, decimal>? Totals, string Label) CompanySheetTotals(TableColumn[] columns, object[] rows)
    {
        TableColumn[] shown = [.. columns.Where(x => x.Id is "Revenue" or "Costs" or "Income")];
        if (shown.Length == 0) return (null, "");
        foreach (var (kind, label) in new[] { (CompanyTaxRowKinds.Month, "Razem (miesiące)"), (CompanyTaxRowKinds.Quarter, "Razem (kwartały)"), (CompanyTaxRowKinds.Year, "Razem (rok)") })
            if (rows.OfType<IncomeTaxTableRow>().Where(x => x.Item is CompanyTaxRow row && row.Kind == kind).ToArray() is { Length: > 0 } counted) return (TableSheets.Sum(shown, counted), label);
        return (null, "");
    }
}
