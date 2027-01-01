using Vatowiec.Core.Application;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §11.9 i ADR-085 §5.2: „Cała firma” — kwoty firmy, suma rozliczeń wspólników i limit przychodów. Dane fikcyjne, bez sieci i bazy.
public sealed class CompanyTaxYearTests
{
    private static CompanyTaxMonth[] Months(decimal? costs = 10_000) => [.. Enumerable.Range(1, 12).Select(m => new CompanyTaxMonth(202700 + m, m <= 5 ? 50_000 : 0, costs is null ? null : m <= 5 ? costs : 0))];

    private static CompanyTaxSettlement Settled(int period, decimal? due, decimal? remaining, params string[] blocking) => new(period, due, remaining, blocking);

    private static readonly CompanyTaxPerson Monthly = new("Anna", AdvancePaymentModes.Monthly, null,
        [Settled(202701, 100, 100), Settled(202702, 200, 250), Settled(202703, 300, 550), Settled(202704, 400, 950), Settled(202705, 500, 1_450)], [new(202701, 50)]);
    private static readonly CompanyTaxPerson Quarterly = new("Bogdan", AdvancePaymentModes.Quarterly, null, [Settled(202703, 1_000, 600)], [new(202703, 400)]);

    private static CompanyTaxRow Row(CompanyTaxRow[] rows, int period, string kind) => rows.Single(x => x.Period == period && x.Kind == kind);

    [Fact]
    public void QuartersAndYear_ComeFromMonths_AndAdvancesAreNotCountedTwice()
    {
        var rows = CompanyTaxYear.Build(2027, 202705, Months(), [Monthly, Quarterly]);
        Assert.Equal((12, 4, 1), (rows.Count(x => x.Kind == CompanyTaxRowKinds.Month), rows.Count(x => x.Kind == CompanyTaxRowKinds.Quarter), rows.Count(x => x.Kind == CompanyTaxRowKinds.Year)));
        Assert.Equal([202702, 202703, 202703, 202704], rows.Skip(1).Take(4).Select(x => x.Period));

        // Zaliczka kwartalnego wspólnika jest dopiero w wierszu kwartału, a „Pozostaje” to stan z ostatniego okresu, nie suma okresów.
        var march = Row(rows, 202703, CompanyTaxRowKinds.Month);
        Assert.Equal((300m, 0m, 550m, "część zaliczek w wierszu kwartału"), (march.Due, march.Paid, march.Remaining, march.State));
        Assert.Contains("Bogdan", Assert.Single(march.Info));
        var quarter = Row(rows, 202703, CompanyTaxRowKinds.Quarter);
        Assert.Equal((150_000m, 30_000m, 120_000m), (quarter.Revenue, quarter.Costs, quarter.Income));
        Assert.Equal((1_600m, 450m, 1_150m, ""), (quarter.Due, quarter.Paid, quarter.Remaining, quarter.State));

        // Kwartał i rok w toku mówią, do kiedy jest stan; narastająco w roku równa się kwotom roku.
        Assert.Equal((100_000m, 250_000m, "stan do 05.2027"), (Row(rows, 202706, CompanyTaxRowKinds.Quarter).Revenue, Row(rows, 202706, CompanyTaxRowKinds.Quarter).RevenueToDate, Row(rows, 202706, CompanyTaxRowKinds.Quarter).State));
        var year = rows[^1];
        Assert.Equal((CompanyTaxRowKinds.Year, 202712, 250_000m, 250_000m, 200_000m), (year.Kind, year.Period, year.Revenue, year.RevenueToDate, year.Income));
        Assert.Equal((2_500m, 450m, 2_050m), (year.Due, year.Paid, year.Remaining));
        Assert.Equal(rows.Where(x => x.Kind == CompanyTaxRowKinds.Quarter).Sum(x => x.Due ?? 0), year.Due);

        var future = Row(rows, 202707, CompanyTaxRowKinds.Month);
        Assert.Equal((null, null, null, "jeszcze nie rozliczany"), (future.Revenue, future.Income, future.Due, future.State));
    }

    [Fact]
    public void LossIsNegative_AndUnknownAdvanceIsNeverZero()
    {
        CompanyTaxPerson blocked = new("Celina", AdvancePaymentModes.Monthly, null, [Settled(202701, 10, 10), Settled(202702, null, null, "brak własnej danej")], []);
        CompanyTaxPerson problem = new("Dorota", null, "Brak udziału.", [], [new(202701, 70)]);
        var rows = CompanyTaxYear.Build(2027, 202702, Months(60_000), [Monthly, blocked]);
        Assert.Equal((-10_000m, 110m), (rows[0].Income, rows[0].Due));
        Assert.Equal((null, null, "suma zaliczek nieznana", "Celina: brak własnej danej"), (rows[1].Due, rows[1].Remaining, rows[1].State, Assert.Single(rows[1].Blocking)));
        Assert.Null(rows[^1].Due);
        Assert.Equal(1_500m, rows[^1].People.Single(x => x.Name == "Anna").Due); // znane kwoty osób widać dalej

        var first = CompanyTaxYear.Build(2027, 202702, Months(), [Monthly, problem])[0];
        Assert.Equal((null, 120m, 50_000m), (first.Due, first.Paid, first.Revenue)); // wpłaty i księga nie znikają razem z rozliczeniem
        Assert.Equal("Dorota: Brak udziału.", CompanyTaxYear.Problems([Monthly, problem]));
        Assert.Equal("Brak udziału.", CompanyTaxYear.Problems([problem, problem with { Name = "Ewa" }]));
        Assert.Null(CompanyTaxYear.Problems([Monthly]));
    }

    [Fact]
    public void LumpSum_HasNoCosts_AndGroupsRates()
    {
        CompanyTaxMonth[] months = [new(202701, 300, null, [new(8.5m, 100), new(12m, 200)]), new(202702, 50, null, [new(8.5m, 50)]), .. Enumerable.Range(3, 10).Select(m => new CompanyTaxMonth(202700 + m, 0, null))];
        var quarter = CompanyTaxYear.Build(2027, 202703, months, [Quarterly]).Single(x => x is { Kind: CompanyTaxRowKinds.Quarter, Period: 202703 });
        Assert.Equal((350m, null, null), (quarter.Revenue, quarter.Costs, quarter.Income));
        Assert.Equal([new LumpSumAmount(12m, 200), new(8.5m, 150)], quarter.Rates);
        // Miesiąc rozliczany poza ekranem ma kwoty firmy i powód zamiast zaliczki.
        var outside = CompanyTaxYear.Build(2027, 202703, [months[0] with { Outside = "poza zaliczkami" }, .. months[1..]], [Monthly with { Settlements = Monthly.Settlements[1..] }])[0];
        Assert.Equal((300m, "poza zaliczkami", null), (outside.Revenue, outside.State, outside.Due));
    }

    private static PublishedRate Rate(DateOnly date, decimal mid) => new(1, "EUR", "NBP", "A", "1/A/NBP", date, null, mid, null, null);

    private static TurnoverLimit Limit(string kind, decimal revenue, PublishedRate? exact, PublishedRate? earlier = null, int year = 2026, int month = 12) =>
        TurnoverLimits.Build(kind, year, revenue, TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, year * 100 + 12), exact, earlier, new(year, month, 31));

    [Fact]
    public void Limit_UsesRateOfOctober_AndWarnsNearAndOver()
    {
        Assert.Equal([new DateOnly(2026, 10, 1), new DateOnly(2022, 10, 3)], new[] { 2026, 2022 }.Select(TurnoverLimits.RateDay)); // 1.10.2022 to sobota
        var rate = Rate(new(2026, 10, 1), 4m);
        var books = Limit(TurnoverLimitKinds.Books, 2_000_000, rate);
        Assert.Equal((2027, 2_500_000m, 10_000_000m, 20m, false, false), (books.ForYear, books.Euro, books.Amount, books.Percent, books.IsWarning, books.Estimated));
        Assert.Contains("kurs NBP z 01.10.2026", books.Text);
        Assert.False(Limit(TurnoverLimitKinds.Books, 7_999_999.99m, rate).IsWarning);
        Assert.Contains("zbliżają się", Limit(TurnoverLimitKinds.Books, 8_000_000, rate).Text);
        // Księgi od kwoty równej limitowi, ryczałt dopiero powyżej limitu.
        Assert.Contains("Limit osiągnięty", Limit(TurnoverLimitKinds.Books, 10_000_000, rate).Text);
        Assert.Equal(8_000_000m, Limit(TurnoverLimitKinds.LumpSum, 1, rate).Amount);
        Assert.DoesNotContain("przekroczony", Limit(TurnoverLimitKinds.LumpSum, 8_000_000, rate).Text);
        Assert.Contains("Limit przekroczony", Limit(TurnoverLimitKinds.LumpSum, 8_000_000.01m, rate).Text);
    }

    [Fact]
    public void Limit_WithoutRateOrRules_SaysWhy()
    {
        var earlier = Limit(TurnoverLimitKinds.Books, 1_000_000, null, Rate(new(2025, 10, 1), 4m), month: 5);
        Assert.Equal((true, 10_000_000m), (earlier.Estimated, earlier.Amount));
        Assert.Contains("orientacyjnie", earlier.Text);
        var pending = Limit(TurnoverLimitKinds.Books, 1_000_000, null, month: 5);
        Assert.Equal((null, null, 2_500_000m, false), (pending.Amount, pending.Percent, pending.Euro, pending.IsWarning));
        Assert.Contains("nie jest jeszcze ogłoszony", pending.Text);
        Assert.Contains("nie ma kursu NBP z 01.10.2026", Limit(TurnoverLimitKinds.Books, 1_000_000, null).Text);
        // Rok, którego reguły nie mają limitu: brak kwoty zamiast kwoty z innego roku.
        var old = Limit(TurnoverLimitKinds.Books, 1_000_000, Rate(new(2024, 10, 1), 4m), year: 2024);
        Assert.Equal((null, null, false), (old.Euro, old.Amount, old.IsWarning));
        Assert.Contains(TaxRuleNames.BooksLimit, old.Text);
    }

    [Fact]
    public async Task IncomeTaxScreen_ShowsCompanyReadOnly_WithTotalsOfMonths()
    {
        var api = new PartnersFakeApi();
        var messages = new List<string>();
        TableFilter[] filter = [];
        var model = new IncomeTaxViewModel(api, Guid.NewGuid(), true, action => action(), messages.Add, null, _ => filter, 2027);
        await model.Load();
        Assert.Equal(["Wszyscy podatnicy", "Cała firma"], model.OwnerChoices.Take(2).Select(x => x.Label));
        model.Owner = TaxYearViewModel.CompanyChoice;
        Assert.Equal((true, false, "IncomeTaxCompany", TaxYearViewModel.CompanyChoice), (model.IsCompany, model.IsEveryone, model.TableId, model.Owner));
        Assert.Equal((17, "Miesiące: 12 · podsumowania: 5"), (model.Rows.Length, model.CountText));
        Assert.Equal((false, false, false, false), (model.HasTaxpayer, model.CanSave, model.CanPrint, model.HasVariant));
        Assert.Equal("05.2027", model.Current!.Cell("Period")!.ToString()); // ostatni miesiąc z kwotami

        // Firma wprost z księgi; zaliczki — suma trzech rozliczeń, kwartalne dopiero w kwartale.
        IncomeTaxTableRow Of(string period) => model.Rows.Single(x => x.Cell("Period")!.ToString() == period);
        Assert.Equal((50_000m, 10_000m, 40_000m, 200_000m), (Of("05.2027").Cell("Revenue"), Of("05.2027").Cell("Costs"), Of("05.2027").Cell("Income"), Of("05.2027").Cell("IncomeToDate")));
        var everyone = await api.IncomeTaxEveryone(Guid.NewGuid(), 2027, new Dictionary<int, bool>());
        Assert.Equal(everyone.Sum(x => x.Periods.Where(p => p.Values.Period <= 202703).Sum(p => p.Values.Due)), Of("1. kwartał 2027").Cell("Due"));
        Assert.Equal(everyone.Sum(x => x.Periods.Sum(p => p.Values.Due)), Of("Rok 2027").Cell("Due"));
        Assert.Contains("Spółka sama nie płaci", model.InfoText);
        Assert.Contains(model.Steps, x => x.Label.Contains("Celina Fikcyjna"));

        // Tylko do odczytu, także przez komórkę.
        await model.WriteCell(model.Current!, "Paid", "100");
        Assert.Empty(api.Items);

        // „Razem” w arkuszu: miesiące, nigdy drugi raz kwartały i rok.
        var columns = TableCatalog.Find(IncomeTaxViewModel.CompanyTable)!.Columns;
        var (totals, label) = TaxYearViewModel.CompanySheetTotals(columns, [.. model.Rows]);
        Assert.Equal(("Razem (miesiące)", 250_000m, 50_000m, 200_000m), (label, totals!["Revenue"], totals["Costs"], totals["Income"]));
        Assert.Equal(["Costs", "Income", "Revenue"], totals.Keys.Order());
        Assert.Equal(250_000m, TaxYearViewModel.CompanySheetTotals(columns, [.. model.Rows.Where(x => x.IsSummary)]).Totals!["Revenue"]);

        // Powrót do osoby i jeden podatnik zamiast spółki.
        model.Owner = model.OwnerChoices.Single(x => x.Label == "Celina Fikcyjna");
        Assert.Equal((false, 3, 12), (model.IsCompany, model.ContactId!.Value, model.Rows.Length));
        model.Owner = TaxYearViewModel.CompanyChoice;
        api.Owners.RemoveRange(0, 2);
        await model.Refresh();
        Assert.Equal((false, false, "IncomeTaxPeriods", 12), (model.HasManyOwners, model.IsCompany, model.TableId, model.Rows.Length));
    }

    [Fact]
    public async Task LumpSumScreen_ShowsCompanyRevenue_RatesAndBothLimits()
    {
        var api = new LumpSumPartnersFakeApi();
        var model = new LumpSumViewModel(api, Guid.NewGuid(), true, action => action(), _ => { }, year: 2027, company: true);
        await model.Load();
        Assert.Equal((true, "LumpSumCompany", 17, true), (model.IsCompany, model.TableId, model.Rows.Length, model.RemembersCompany));
        Assert.DoesNotContain(TableCatalog.Find(model.TableId)!.Columns, x => x.Id.StartsWith("Cost", StringComparison.Ordinal) || x.Id.StartsWith("Income", StringComparison.Ordinal));
        Assert.Equal((40_000m, (202705, 202705)), (model.Current!.Cell("Revenue"), model.RecordsRange!.Value));
        Assert.Contains(model.Steps, x => x.Label == "w tym 8,5%");
        Assert.Equal([TurnoverLimitKinds.LumpSum, TurnoverLimitKinds.Books], model.Limits.Select(x => x.Kind));
        Assert.Equal((false, false, false), (model.CanSave, model.CanPrint, model.CanChoose)); Assert.Empty(model.EditableColumns);
        model.Current = model.Rows[^1];
        Assert.Equal((202701, 202712), model.RecordsRange!.Value);
    }
}
