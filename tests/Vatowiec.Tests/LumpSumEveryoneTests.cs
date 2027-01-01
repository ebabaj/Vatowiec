using Vatowiec.Core.Application;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §5.1: „Wszyscy podatnicy” na ekranie „Ryczałt” — trzech wspólników w jednej tabeli: miesięcznie, kwartalnie z najmem małżeństwa i każdy
// okres osobno, z udziałami zmienionymi w maju. Liczy prawdziwy kalkulator; bez sieci i bazy.
public sealed class LumpSumEveryoneTests
{
    private const string Anna = "Anna Fikcyjna", Bogdan = "Bogdan Fikcyjny", Celina = "Celina Fikcyjna";

    private static async Task<(LumpSumViewModel Model, LumpSumPartnersFakeApi Api, List<string> Messages)> Everyone(Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null)
    {
        var api = new LumpSumPartnersFakeApi();
        var messages = new List<string>();
        var model = new LumpSumViewModel(api, Guid.NewGuid(), true, action => action(), messages.Add, sort, filters, 2027);
        await model.Load();
        model.Owner = TaxYearViewModel.EveryoneChoice;
        Assert.True(model.IsEveryone);
        return (model, api, messages);
    }

    private static IncomeTaxTableRow Row(LumpSumViewModel model, string taxpayer, string period) =>
        model.Rows.Single(x => (string?)x.Cell("Taxpayer") == taxpayer && x.Cell("Period")!.ToString() == period);

    private static T Draft<T>(object request) where T : class => Assert.IsType<IncomeTaxWriteRequest<T>>(request).Value!;

    [Fact]
    public async Task OneTable_ShowsEveryPartner_SameAsOneByOne()
    {
        var (model, api, _) = await Everyone();
        Assert.Equal(["Wszyscy podatnicy", "Cała firma", Anna, Bogdan, Celina], model.OwnerChoices.Select(x => x.Label));
        Assert.Equal((LumpSumViewModel.EveryoneTable, "Okresy: 12"), (model.TableId, model.CountText)); // 5 miesięcy, 2 kwartały, 5 miesięcy
        Assert.Equal(12, model.Rows.Select(x => x.Key).Distinct().Count());

        // Ewidencja: po 40 000 zł miesięcznie; udziały 1/2, 1/4, 1/4, a od maja 1/4, 1/4, 1/2.
        Assert.Equal(("50%", 20_000m), (Row(model, Anna, "04.2027").Cell("Share"), Row(model, Anna, "04.2027").Cell("PeriodRevenue")));
        Assert.Equal(("25%", 10_000m, 90_000m), (Row(model, Anna, "05.2027").Cell("Share"), Row(model, Anna, "05.2027").Cell("PeriodRevenue"), Row(model, Anna, "05.2027").Cell("BusinessRevenue")));
        Assert.Equal((30_000m, 60_000m, "Kwartalnie"), (Row(model, Bogdan, "1. kwartał 2027").Cell("PeriodRevenue"), Row(model, Bogdan, "1. kwartał 2027").Cell("PeriodRent"), Row(model, Bogdan, "1. kwartał 2027").Cell("Mode")));
        // Liczenie każdego okresu osobno: kwota z obliczenia jest wtedy kwotą okresu i mówi o tym „Sposób liczenia”.
        Assert.Equal((20_000m, 20_000m, LumpSumMethods.Label(LumpSumMethods.Separate)), (Row(model, Celina, "05.2027").Cell("PeriodRevenue"), Row(model, Celina, "05.2027").Cell("BusinessRevenue"), Row(model, Celina, "05.2027").Cell("Method")));
        Assert.Equal((850m, 1_700m), (Row(model, Celina, "04.2027").Cell("Due"), Row(model, Celina, "05.2027").Cell("Due")));

        // Te same liczby co w widoku jednej osoby; tam okres kwartalny nadal nazywa się po ostatnim miesiącu.
        var columns = LumpSumEveryoneColumns.Where(x => x.Id != "Period").ToArray();
        foreach (var owner in api.Owners)
        {
            var single = new LumpSumViewModel(api, Guid.NewGuid(), true, action => action(), _ => { }, year: 2027, contactId: owner.ContactId);
            await single.Load();
            Assert.Equal("LumpSumPeriods", single.TableId);
            Assert.All(single.Rows, x => Assert.IsType<string>(x.Cell("Period")));
            Assert.Equal(single.Rows.Select(x => string.Join("|", columns.Select(c => x.Cell(c.Id)))),
                model.Rows.Where(x => x.ContactId == owner.ContactId).Select(x => string.Join("|", columns.Select(c => x.Cell(c.Id)))));
        }
    }

    private static TableColumn[] LumpSumEveryoneColumns => TableCatalog.Find(LumpSumViewModel.EveryoneTable)!.Columns;

    [Fact]
    public async Task SelectedRow_PointsToTaxpayerAndPeriod_InEveryOperation()
    {
        var (model, api, messages) = await Everyone();
        model.Current = Row(model, Celina, "02.2027");
        Assert.Equal((3, Celina, 202702), (model.ContactId!.Value, model.OwnerName, model.ShownPeriod!.Value));
        Assert.StartsWith(Celina + ": Wpłaty: miesięcznie · każdy okres osobno", model.TermsText);
        Assert.Contains(Celina, model.DetailsTitle);
        Assert.Contains("kwoty tego okresu", model.DetailsTitle);
        await model.Save();
        Assert.Equal((3, 202702, "3:202702"), (api.Saved!.ContactId, api.Saved.Period, api.Saved.Token));
        Assert.Contains(Celina, messages[^1]);
        Assert.Same(Row(model, Celina, "02.2027"), model.Current);

        // Stawki i zestawienie do PIT-28 — tej osoby; zestawienie zawsze od początku roku.
        await model.OpenRates();
        Assert.Equal((LumpSumViewModel.Rates, false, Celina, 10_000m), (model.View, model.IsEveryone, model.Owner!.Label, Assert.Single(model.Rows).Cell("Revenue")));
        await model.Back();
        Assert.Same(Row(model, Celina, "02.2027"), model.Current);
        await model.OpenYearSummary();
        Assert.Equal(60_000m, Assert.Single(model.Rows).Cell("Revenue"));
        // Wyjście ze stawek przez listę osób wraca do wszystkich, do tego samego okresu.
        model.Owner = TaxYearViewModel.EveryoneChoice;
        Assert.Same(Row(model, Celina, "02.2027"), model.Current);
        await model.OpenRates();
        model.Owner = model.OwnerChoices.Single(x => x.Label == Anna);
        Assert.True(model.IsEveryone);
        Assert.Same(Row(model, Anna, "02.2027"), model.Current);

        // Najem prywatny osoby z zaznaczonego wiersza i jej próg małżeński.
        model.Current = Row(model, Bogdan, "2. kwartał 2027");
        Assert.Contains("najem całego małżeństwa", model.TermsText);
        await model.Open(LumpSumViewModel.Rents);
        Assert.Contains("200 000,00 zł", model.ListStatus.Replace('\u00a0', ' ').Replace('\u202f', ' '));
        model.StartAdding();
        model.NewDate = "10.06.2027"; model.NewAmount = "1000";
        await model.Add();
        Assert.Equal((2, 1_000m), (Draft<PrivateRentDraft>(api.Items[^1].Request).ContactId, Draft<PrivateRentDraft>(api.Items[^1].Request).Amount!.Value));
        await model.Back();
        Assert.Same(Row(model, Bogdan, "2. kwartał 2027"), model.Current);
        Assert.Equal(1_000m, model.Current!.Cell("PeriodRent"));

        // Wybór jednej osoby: zwykły ekran z tym samym okresem i własnym układem tabeli.
        model.Current = Row(model, Anna, "03.2027");
        model.Owner = model.OwnerChoices.Single(x => x.Label == Anna);
        Assert.Equal(("LumpSumPeriods", 5, "03.2027", false), (model.TableId, model.Rows.Length, model.Current!.Cell("Period"), model.RemembersEveryone));
    }

    [Fact]
    public async Task YearSettings_BelongToPersonTheyWereOpenedFor()
    {
        var (model, api, messages) = await Everyone();
        model.Current = Row(model, Celina, "02.2027");
        model.StartChoosing();
        Assert.Equal((LumpSumMethods.Separate, false), (model.NewMethod.Code, model.NewJoint));
        // Zaznaczenie wiersza innej osoby nie przenosi na nią otwartych ustawień, a filtr bez wierszy nie blokuje zapisu.
        model.Current = Row(model, Bogdan, "1. kwartał 2027");
        Assert.Equal((true, "Ustawienia roku — " + Celina), (model.IsChoosing, model.ChoiceTitle));
        model.NewMethod = LumpSumViewModel.Methods[0];
        await model.SaveChoice();
        Assert.Equal((3, (string?)null, false), (Draft<LumpSumYearDraft>(api.Items[^1].Request).ContactId, Draft<LumpSumYearDraft>(api.Items[^1].Request).Method, Draft<LumpSumYearDraft>(api.Items[^1].Request).JointRent));
        Assert.Contains(Celina, messages[^1]);
        Assert.Equal((false, 2), (model.IsChoosing, model.ContactId!.Value));
        Assert.Equal(60_000m, Row(model, Celina, "05.2027").Cell("BusinessRevenue"));
        Assert.Contains("najem całego małżeństwa", model.TermsText); // ustawienia Bogdana bez zmian

        model.Owner = model.OwnerChoices.Single(x => x.Label == Anna);
        model.StartChoosing();
        Assert.Equal("Ustawienia roku", model.ChoiceTitle);
    }

    [Fact]
    public async Task Payment_IsTypedInRow_ForItsTaxpayer()
    {
        var (model, api, messages) = await Everyone();
        var anna = Row(model, Anna, "03.2027");
        await model.WriteCell(anna, "Paid", "500");
        Assert.Empty(api.Items);
        Assert.Null(Row(model, Celina, "03.2027").Cell("Paid")); // ten sam okres innej osoby zostaje pusty
        Assert.Null(Row(model, Bogdan, "1. kwartał 2027").Cell("Paid"));
        Assert.Contains(anna.Key, Assert.Single(model.CellStates).Key);

        // Enter przesuwa zaznaczenie na wiersz innej osoby w trakcie zapisu — wpłata zostaje przy swoim wierszu.
        api.BeforeSave = () => model.Current = Row(model, Celina, "04.2027");
        await model.WriteCell(anna, "PaidOn", "20.04.2027");
        Assert.Equal(new IncomeTaxPaymentDraft(1, 202703, new DateOnly(2027, 4, 20), 500m), Draft<IncomeTaxPaymentDraft>(Assert.Single(api.Items).Request));
        Assert.Contains(Anna, messages[^1]);
        Assert.Equal((500m, 3), (Row(model, Anna, "03.2027").Cell("Paid"), model.ContactId!.Value));
        api.BeforeSave = null;

        await model.WriteCell(Row(model, Bogdan, "1. kwartał 2027"), "PaidOn", "20.04.2027");
        await model.WriteCell(Row(model, Bogdan, "1. kwartał 2027"), "Paid", "300");
        Assert.Equal((2, 202703, 300m), (Draft<IncomeTaxPaymentDraft>(api.Items[^1].Request).ContactId, Draft<IncomeTaxPaymentDraft>(api.Items[^1].Request).Period, Draft<IncomeTaxPaymentDraft>(api.Items[^1].Request).Amount!.Value));
        Assert.Contains("1. kwartał 2027 — " + Bogdan, messages[^1]);
        await model.WriteCell(Row(model, Anna, "03.2027"), "Paid", "600");
        Assert.Equal((1, 600m), (Draft<IncomeTaxPaymentDraft>(api.Items[^1].Request).ContactId, Draft<IncomeTaxPaymentDraft>(api.Items[^1].Request).Amount!.Value));
    }

    [Fact]
    public async Task FilterSortAndSheet_SumOnlyRevenueOfPeriods()
    {
        TableFilter[] filter = [];
        TableSort[] sort = [];
        var (model, _, _) = await Everyone(_ => sort, _ => filter);
        var columns = LumpSumEveryoneColumns;
        // Styczeń–maj po 40 000 zł: razem u wszystkich dokładnie ewidencja firmy, a najem — u tego, kto go rozlicza.
        var (totals, label) = LumpSumViewModel.SheetTotals(columns, [.. model.Rows]);
        Assert.Equal(["PeriodRent", "PeriodRevenue"], totals!.Keys.Order()); // nic od początku roku, żadnego ryczałtu ani wpłat
        Assert.Equal((200_000m, 60_000m), (totals["PeriodRevenue"], totals["PeriodRent"]));
        Assert.NotEmpty(Vatowiec.Desktop.TableSheets.Build("Ryczałt", columns, model.Rows, totals, label));
        Assert.Null(LumpSumViewModel.SheetTotals([.. columns.Where(x => !x.Id.StartsWith("Period", StringComparison.Ordinal))], [.. model.Rows]).Totals);

        // Kwartał stoi po swoich miesiącach.
        sort = [new("Period", false)];
        await model.Arrange();
        Assert.Equal(["03.2027", "03.2027", "1. kwartał 2027", "04.2027"], model.Rows.Skip(4).Take(4).Select(x => x.Cell("Period")!.ToString()));

        // Filtr ukrywa zaznaczoną osobę: operacje nie mogą jej już dotyczyć.
        model.Current = Row(model, Anna, "02.2027");
        filter = [new("Taxpayer", [Bogdan])];
        await model.Arrange();
        Assert.Equal((2, 2, Bogdan), (model.Rows.Length, model.ContactId!.Value, model.Current!.Cell("Taxpayer")));
        filter = [new("Taxpayer", ["Nikt"])];
        await model.Arrange();
        Assert.Equal((0, false, false, false, false, false), (model.Rows.Length, model.HasTaxpayer, model.CanPrint, model.CanSave, model.CanChoose, model.HasYearSummary));
        Assert.Equal("", model.TermsText);
    }

    // Firma na skali, ryczałt tylko z najmu jednej osoby: jej rozliczenie widać, a przy pozostałych jest przyczyna i droga dalej.
    [Fact]
    public async Task ProblemOfOnePartner_IsNamed_AndDoesNotHideOthers()
    {
        var (model, api, _) = await Everyone();
        api.Firm = IncomeTaxForms.Scale;
        await model.Refresh();
        Assert.All(model.Rows, x => Assert.Equal(Bogdan, x.Cell("Taxpayer")));
        Assert.Equal((null, 60_000m), (model.Rows[0].Cell("Share"), model.Rows[0].Cell("PeriodRent")));
        var lines = model.Problem.Split('\n');
        Assert.Equal(3, lines.Length);
        Assert.Equal((1, 1), (lines.Count(x => x.Contains($"„{Anna}”")), lines.Count(x => x.Contains($"„{Celina}”"))));
        Assert.DoesNotContain(Bogdan, model.Problem);
        Assert.Contains("z listy „Właściciel”", lines[^1]);
        Assert.True(model.CanPrint);

        // Ta sama przyczyna u wszystkich — raz i bez nazwisk.
        api.Firm = null; api.Choices.Clear(); api.Rents.Clear();
        await model.Refresh();
        Assert.Equal((0, false), (model.Rows.Length, model.HasTaxpayer));
        Assert.StartsWith("Nie ustalono formy opodatkowania", model.Problem);
        Assert.DoesNotContain("\n", model.Problem);

        // Został jeden właściciel — zwykły ekran bez wyboru.
        api.Firm = IncomeTaxForms.LumpSum;
        api.Owners.RemoveRange(1, 2);
        await model.Refresh();
        Assert.Equal((false, false, "LumpSumPeriods"), (model.HasManyOwners, model.IsEveryone, model.TableId));
        Assert.Equal(Anna, Assert.Single(model.OwnerChoices).Label);
    }

    [Fact]
    public async Task ChoiceChangedDuringRead_IsReadAgain_AndEveryoneIsRemembered()
    {
        var api = new LumpSumPartnersFakeApi();
        var busy = false;
        async Task Run(Func<Task> action) { if (busy) return; busy = true; try { await action(); } finally { busy = false; } }
        var model = new LumpSumViewModel(api, Guid.NewGuid(), true, Run, _ => { }, year: 2027, everyone: true);
        await model.Load();
        Assert.Equal((true, 12), (model.IsEveryone, model.Rows.Length));
        api.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Year = 2026;
        model.Owner = model.OwnerChoices.Single(x => x.Label == Bogdan);
        api.Gate.SetResult();
        for (var i = 0; i < 200 && (busy || model.ContactId != 2 || model.Rows.Any(x => x.ContactId != 2)); i++) await Task.Delay(20);
        Assert.Equal((false, 2, "LumpSumPeriods"), (model.IsEveryone, model.Rows.Length, model.TableId));
        Assert.All(model.Rows, x => Assert.Equal(2, x.ContactId));
    }

    // Przychody okresów zawsze sumują się do kwoty od początku roku, co do grosza, także przy udziale 1/3 i różnych stawkach.
    [Theory]
    [InlineData(AdvancePaymentModes.Monthly)]
    [InlineData(AdvancePaymentModes.Quarterly)]
    public void RevenueOfPeriods_AddsUpToTheYear(string mode)
    {
        LumpSumMonth[] months = [.. Enumerable.Range(1, 12).Select(m => new LumpSumMonth(202700 + m, [new(8.5m, 100.01m * m), new(12m, m == 7 ? -50.03m : 33.34m)], 1, m < 5 ? 3 : 7))];
        var input = new LumpSumInput(2027, mode, 202701, 202712, months, [new(new(2027, 2, 3), 1_000.01m), new(new(2027, 11, 3), 999.99m)], false, [],
            [new(202704, LumpSumAdjustmentKinds.OtherRevenue, 12.34m, 3m), new(202701, LumpSumAdjustmentKinds.OpeningRent, 5m), new(202705, LumpSumAdjustmentKinds.OtherDeduction, 7m)], []);
        var periods = LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, input);
        var revenues = periods.Select(x => LumpSumCalculator.RevenueOf(input, x.Period)).ToArray();
        Assert.Equal((periods[^1].BusinessRevenue, periods[^1].RentRevenue), (revenues.Sum(x => x.Business), revenues.Sum(x => x.Rent)));
        Assert.Equal(2_005m, revenues.Sum(x => x.Rent));
        // Sposób liczenia nie zmienia przychodów okresu.
        Assert.All(periods, x => Assert.Equivalent(LumpSumCalculator.RevenueOf(input, x.Period), LumpSumCalculator.RevenueOf(input with { Method = LumpSumMethods.Separate }, x.Period)));
        Assert.Equal(mode == AdvancePaymentModes.Quarterly ? [new LumpSumShare(1, 3), new(1, 7)] : [new LumpSumShare(1, 7)], revenues[mode == AdvancePaymentModes.Quarterly ? 1 : 5].Shares);
    }
}

// Atrapa API: trzech wspólników (od maja inne udziały), ewidencja po 40 000 zł ze stawką 8,5% od stycznia do maja. Dane wejściowe składa
// LumpSumSetup, liczy LumpSumCalculator — jak serwer.
internal sealed class LumpSumPartnersFakeApi : IVatowiecApiClient
{
    public readonly List<IncomeTaxOwner> Owners = [
        new(1, "Anna Fikcyjna", [new(202701, 1, 2), new(202705, 1, 4)]),
        new(2, "Bogdan Fikcyjny", [new(202701, 1, 4)]),
        new(3, "Celina Fikcyjna", [new(202701, 1, 4), new(202705, 1, 2)])];
    public readonly Dictionary<int, LumpSumYearItem> Choices = new()
    {
        [2] = new(20, new(2, 2027, AdvancePaymentModes.Quarterly, true), "v1"),
        [3] = new(30, new(3, 2027, null, false, null, LumpSumMethods.Separate), "v1")
    };
    public readonly List<PrivateRentItem> Rents = [new(200, new(2, new(2027, 2, 10), 60_000m, "Lokal"), "v1")];
    public readonly List<(string Path, int? Id, object Request)> Items = [];
    public string? Firm = IncomeTaxForms.LumpSum;
    public LumpSumSaveRequest? Saved;
    public Action? BeforeSave;
    public TaskCompletionSource? Gate;
    private readonly List<IncomeTaxPaymentItem> payments = [];
    private readonly Dictionary<(int, int), LumpSumSaved> versions = [];

    private LumpSumYearResponse Year(int year, int? contactId)
    {
        var owner = Owners.First(x => contactId is null || x.ContactId == contactId);
        var id = owner.ContactId;
        var own = payments.Where(x => x.Value.ContactId == id).ToArray();
        var rents = Rents.Where(x => x.Value.ContactId == id).ToArray();
        var choice = Choices.GetValueOrDefault(id);
        // Ta sama ewidencja w każdym roku; udziały sprzed 2027 r. jak na jego początku.
        IncomeTaxOwner[] owners = [.. Owners.Select(x => x with { Terms = [x.Terms[0] with { FromPeriod = 202001 }, .. x.Terms.Skip(1)] })];
        var (problem, input) = LumpSumSetup.Build(TaxRuleBook.BuiltIn, new(year, year * 100 + 5, id, owners, Firm is { } form ? [new(202001, form, AdvancePaymentModes.Monthly)] : [],
            Firm == IncomeTaxForms.LumpSum ? [.. Enumerable.Range(1, 5).Select(m => new LumpSumMonth(year * 100 + m, [new(8.5m, 40_000)]))] : [],
            [.. rents.Select(x => new LumpSumRent(x.Value.ReceivedOn!.Value, x.Value.Amount!.Value))], [], [], [.. own.Select(x => new IncomeTaxPaymentAmount(x.Value.Period, x.Value.Amount!.Value))],
            0, choice?.Value.Mode, choice?.Value.JointRent == true, choice?.Value.Method));
        var periods = input is null ? [] : LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, input);
        return new(year, [.. Owners], id, input?.Mode, "RYC", "źródło",
            [.. periods.Select(x => new LumpSumPeriodRow(x, $"{id}:{x.Period}", versions.GetValueOrDefault((id, x.Period)), false, false) { PeriodRevenue = LumpSumCalculator.RevenueOf(input!, x.Period) })],
            problem, choice, [], own, rents)
        {
            Rules = [TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, 202701)!],
            Years = [2026, 2027],
            Method = input?.Method,
            Annual = input?.Method is null or LumpSumMethods.YearToDate ? null : LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, input with { Method = null })[^1]
        };
    }

    public async Task<LumpSumYearResponse> LumpSumYear(Guid companyId, int year, int? contactId)
    {
        if (Gate is { } gate) await gate.Task;
        return Year(year, contactId);
    }

    public async Task<LumpSumYearResponse[]> LumpSumEveryone(Guid companyId, int year)
    {
        if (Gate is { } gate) await gate.Task;
        return [.. Owners.Select(x => Year(year, x.ContactId))];
    }

    // „Cała firma” (§5.2): ta sama ewidencja i te same rozliczenia osób, składa CompanyTaxYear — jak serwer.
    public Task<CompanyTaxYearResponse> LumpSumCompany(Guid companyId, int year)
    {
        LumpSumYearResponse[] people = [.. Owners.Select(x => Year(year, x.ContactId))];
        CompanyTaxPerson[] persons = [.. people.Select((x, i) => new CompanyTaxPerson(Owners[i].Name, x.Mode, x.Problem,
            [.. x.Periods.Select(p => new CompanyTaxSettlement(p.Values.Period, p.Values.Due, p.Values.Remaining, p.Values.Blocking))], [.. x.Payments.Select(p => new IncomeTaxPaymentAmount(p.Value.Period, p.Value.Amount!.Value))]))];
        CompanyTaxMonth[] months = [.. Enumerable.Range(1, 12).Select(m => m <= 5 ? new CompanyTaxMonth(year * 100 + m, 40_000, null, [new(8.5m, 40_000)]) : new(year * 100 + m, 0, null))];
        PublishedRate rate = new(1, "EUR", "NBP", "A", "1/A/NBP", new(year - 1, 10, 1), null, 4m, null, null);
        return Task.FromResult(new CompanyTaxYearResponse(year, [.. Owners], CompanyTaxYear.Build(year, year * 100 + 5, months, persons), CompanyTaxYear.Problems(persons), [],
            [.. new[] { TurnoverLimitKinds.LumpSum, TurnoverLimitKinds.Books }.Select(x => TurnoverLimits.Build(x, year, 200_000, people[0].Rules[0], null, rate, new(year, 5, 31)))])
        { Years = [2026, 2027] });
    }

    public Task<LumpSumSaved> SaveLumpSum(Guid companyId, LumpSumSaveRequest value)
    {
        Saved = value;
        var year = Year(value.Period / 100, value.ContactId);
        return Task.FromResult(versions[(value.ContactId, value.Period)] = new(1, 1, year.Mode!, "RYC", year.Periods.Single(x => x.Values.Period == value.Period).Values, "operator", DateTimeOffset.UtcNow, year.Method));
    }

    public Task<LumpSumSaved[]> LumpSumHistory(Guid companyId, int contactId, int period) => Task.FromResult(versions.Where(x => x.Key == (contactId, period)).Select(x => x.Value).ToArray());

    public Task SaveLumpSumItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class
    {
        BeforeSave?.Invoke();
        Items.Add((path, id, value));
        switch (value.Value)
        {
            case IncomeTaxPaymentDraft x: payments.RemoveAll(p => p.Id == id); payments.Add(new(id ?? 100 + Items.Count, x, "v1")); break;
            case PrivateRentDraft x: Rents.RemoveAll(p => p.Id == id); Rents.Add(new(id ?? 300 + Items.Count, x, "v1")); break;
            case LumpSumYearDraft x: Choices[x.ContactId] = new(id ?? 400 + Items.Count, x, "v1"); break;
        }
        return Task.CompletedTask;
    }

    public Task DeleteLumpSumItem(Guid companyId, string path, int id, string rowVersion) { payments.RemoveAll(x => x.Id == id); return Task.CompletedTask; }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}
