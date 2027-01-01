using Vatowiec.Core.Application;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §11.8: „Wszyscy podatnicy” na ekranie zaliczek — trzech wspólników w jednej tabeli, udziały zmienione w trakcie roku, różne formy
// i sposoby wpłat, wpłaty w komórkach i operacje dla podatnika z zaznaczonego wiersza. Liczy prawdziwy kalkulator; bez sieci i bazy.
public sealed class IncomeTaxEveryoneTests
{
    private static async Task<(IncomeTaxViewModel Model, PartnersFakeApi Api, List<string> Messages)> Everyone(Func<string, TableSort[]>? sort = null, Func<string, TableFilter[]>? filters = null)
    {
        var api = new PartnersFakeApi();
        var messages = new List<string>();
        var model = new IncomeTaxViewModel(api, Guid.NewGuid(), true, action => action(), messages.Add, sort, filters, 2027);
        await model.Load();
        model.Owner = TaxYearViewModel.EveryoneChoice;
        Assert.True(model.IsEveryone);
        return (model, api, messages);
    }

    private static IncomeTaxTableRow Row(IncomeTaxViewModel model, string taxpayer, string period) =>
        model.Rows.Single(x => (string?)x.Cell("Taxpayer") == taxpayer && x.Cell("Period")!.ToString() == period);

    private static IncomeTaxPaymentDraft Payment(object request) => Assert.IsType<IncomeTaxWriteRequest<IncomeTaxPaymentDraft>>(request).Value!;

    [Fact]
    public async Task OneTable_ShowsEveryPartner_WithOwnShareFormAndPayments()
    {
        var (model, api, _) = await Everyone();
        Assert.Equal(["Wszyscy podatnicy", "Cała firma", "Anna Fikcyjna", "Bogdan Fikcyjny", "Celina Fikcyjna"], model.OwnerChoices.Select(x => x.Label));
        Assert.Equal(TaxYearViewModel.EveryoneChoice, model.Owner);
        Assert.Equal((IncomeTaxViewModel.EveryoneTable, "Miesiące: 36 · kwartały: 2"), (model.TableId, model.CountText));
        Assert.Equal(model.Rows.Length, model.Rows.Select(x => x.Key).Distinct().Count());

        // Styczeń 2027: 40 000 zł dochodu; udziały 1/2, 1/4, 1/4, a od maja 1/4, 1/4, 1/2.
        Assert.Equal([20_000m, 10_000m, 10_000m], new[] { "Anna Fikcyjna", "Bogdan Fikcyjny", "Celina Fikcyjna" }.Select(x => Row(model, x, "01.2027").Cell("PeriodIncome")));
        Assert.Equal([10_000m, 10_000m, 20_000m], new[] { "Anna Fikcyjna", "Bogdan Fikcyjny", "Celina Fikcyjna" }.Select(x => Row(model, x, "05.2027").Cell("PeriodIncome")));
        Assert.Equal(("50%", "25%"), (Row(model, "Anna Fikcyjna", "04.2027").Cell("Share"), Row(model, "Anna Fikcyjna", "05.2027").Cell("Share")));
        Assert.Equal("Miesięcznie", Row(model, "Anna Fikcyjna", "01.2027").Cell("Mode"));
        Assert.Equal("Kwartalnie", Row(model, "Bogdan Fikcyjny", "01.2027").Cell("Mode"));
        Assert.Equal(IncomeTaxForms.Label(IncomeTaxForms.Linear), Row(model, "Celina Fikcyjna", "01.2027").Cell("Form"));

        // Zaliczka jest u wspólnika miesięcznego przy miesiącu, a u kwartalnego tylko przy kwartale. Liniowy: 10 000 · 19 %.
        Assert.Equal(1_900m, Row(model, "Celina Fikcyjna", "01.2027").Cell("Due"));
        Assert.Null(Row(model, "Bogdan Fikcyjny", "01.2027").Cell("Due"));
        Assert.Equal((30_000m, 0m), (Row(model, "Bogdan Fikcyjny", "1. kwartał 2027").Cell("PeriodIncome"), Row(model, "Bogdan Fikcyjny", "1. kwartał 2027").Cell("Due")));

        // Te same liczby co w widoku jednego podatnika.
        foreach (var owner in api.Owners)
        {
            var single = new IncomeTaxViewModel(api, Guid.NewGuid(), true, action => action(), _ => { }, year: 2027, contactId: owner.ContactId);
            await single.Load();
            var columns = TableCatalog.Find(IncomeTaxViewModel.EveryoneTable)!.Columns;
            Assert.Equal(single.Rows.Select(x => string.Join("|", columns.Select(c => x.Cell(c.Id)))),
                model.Rows.Where(x => x.ContactId == owner.ContactId).Select(x => string.Join("|", columns.Select(c => x.Cell(c.Id)))));
        }
    }

    [Fact]
    public async Task SelectedRow_PointsToTaxpayerAndPeriod_InEveryOperation()
    {
        var (model, api, messages) = await Everyone();
        model.Current = Row(model, "Celina Fikcyjna", "02.2027");
        Assert.Equal((3, "Celina Fikcyjna", 202702, (202701, 202702)), (model.ContactId!.Value, model.OwnerName, model.ShownPeriod!.Value, model.LedgerRange!.Value));
        Assert.StartsWith("Celina Fikcyjna: Podatek liniowy", model.TermsText);
        Assert.Contains("Celina Fikcyjna", model.DetailsTitle);
        await model.Save();
        Assert.Equal((3, 202702, "3:202702"), (api.Saved!.ContactId, api.Saved.Period, api.Saved.Token));
        Assert.Contains("Celina Fikcyjna", messages[^1]);
        Assert.Same(Row(model, "Celina Fikcyjna", "02.2027"), model.Current);

        // Widok szczegółowy jest jednego podatnika, „Wróć” prowadzi do tego samego wiersza wśród wszystkich.
        await model.PayCurrent();
        Assert.Equal((IncomeTaxViewModel.Payments, false, "Celina Fikcyjna", "02.2027"), (model.View, model.IsEveryone, model.Owner!.Label, model.NewPeriod));
        model.NewAmount = "100"; model.NewDate = "22.03.2027";
        await model.Add();
        Assert.Equal((3, 202702, 100m), (Payment(api.Items[^1].Request).ContactId, Payment(api.Items[^1].Request).Period, Payment(api.Items[^1].Request).Amount!.Value));
        await model.Back();
        Assert.True(model.IsEveryone);
        Assert.Same(Row(model, "Celina Fikcyjna", "02.2027"), model.Current);
        Assert.Equal(100m, model.Current!.Cell("Paid"));

        // Inny podatnik wybrany w widoku szczegółowym: powrót do jego wiersza tego samego okresu.
        await model.Open(IncomeTaxViewModel.Losses);
        model.Owner = model.OwnerChoices.Single(x => x.Label == "Anna Fikcyjna");
        Assert.Equal((IncomeTaxViewModel.Losses, 1), (model.View, model.ContactId!.Value));
        await model.Back();
        Assert.Same(Row(model, "Anna Fikcyjna", "02.2027"), model.Current);
        await model.Open(IncomeTaxViewModel.Adjustments);
        model.Owner = TaxYearViewModel.EveryoneChoice;
        Assert.True(model.IsEveryone);
        Assert.Same(Row(model, "Anna Fikcyjna", "02.2027"), model.Current);

        // Miesiąc wspólnika kwartalnego: bez zapisu, przejście do jego kwartału; podatnik miesięczny kwartału nie ma.
        model.Current = Row(model, "Bogdan Fikcyjny", "02.2027");
        Assert.False(model.CanSave);
        Assert.Contains("1. kwartał 2027", model.InfoText);
        model.ShowQuarter();
        Assert.Same(Row(model, "Bogdan Fikcyjny", "1. kwartał 2027"), model.Current);
        model.Current = Row(model, "Anna Fikcyjna", "09.2027");
        Assert.Null(model.QuarterRow);

        // Wybór jednego podatnika: zwykły ekran z tym samym okresem i własnym układem tabeli.
        model.Current = Row(model, "Celina Fikcyjna", "03.2027");
        model.Owner = model.OwnerChoices.Single(x => x.Label == "Celina Fikcyjna");
        Assert.Equal(("IncomeTaxPeriods", 12, "03.2027", false), (model.TableId, model.Rows.Length, model.Current!.Cell("Period")!.ToString(), model.RemembersEveryone));
    }

    [Fact]
    public async Task Payment_IsTypedInRow_ForItsTaxpayer()
    {
        var (model, api, messages) = await Everyone();
        var (anna, quarter) = (Row(model, "Anna Fikcyjna", "03.2027"), Row(model, "Bogdan Fikcyjny", "1. kwartał 2027"));
        await model.WriteCell(anna, "Paid", "500");
        Assert.Empty(api.Items);
        Assert.Null(Row(model, "Celina Fikcyjna", "03.2027").Cell("Paid")); // ten sam okres innej osoby zostaje pusty
        var state = Assert.Single(model.CellStates);
        Assert.Contains(anna.Key, state.Key);

        // Enter przesuwa zaznaczenie na wiersz innego podatnika w trakcie zapisu — wpłata zostaje przy swoim wierszu.
        api.BeforeSave = () => model.Current = Row(model, "Celina Fikcyjna", "04.2027");
        await model.WriteCell(anna, "PaidOn", "20.04.2027");
        Assert.Equal(new IncomeTaxPaymentDraft(1, 202703, new DateOnly(2027, 4, 20), 500m), Payment(Assert.Single(api.Items).Request));
        Assert.Contains("Anna Fikcyjna", messages[^1]);
        Assert.Equal((500m, 3), (Row(model, "Anna Fikcyjna", "03.2027").Cell("Paid"), model.ContactId!.Value));
        api.BeforeSave = null;

        await model.WriteCell(quarter, "PaidOn", "20.04.2027");
        await model.WriteCell(Row(model, "Bogdan Fikcyjny", "1. kwartał 2027"), "Paid", "300");
        Assert.Equal((2, 202703, 300m), (Payment(api.Items[^1].Request).ContactId, Payment(api.Items[^1].Request).Period, Payment(api.Items[^1].Request).Amount!.Value));
        // Zmiana zapisanej wpłaty; w miesiącu kwartału komórka mówi, gdzie wpisać wpłatę.
        await model.WriteCell(Row(model, "Anna Fikcyjna", "03.2027"), "Paid", "600");
        Assert.Equal((1, 600m), (Payment(api.Items[^1].Request).ContactId, Payment(api.Items[^1].Request).Amount!.Value));
        Assert.Contains("1. kwartał 2027", model.CellLock(Row(model, "Bogdan Fikcyjny", "02.2027"), "Paid"));
        Assert.Null(model.CellLock(Row(model, "Anna Fikcyjna", "02.2027"), "Paid"));
        Assert.Contains("jeszcze nie rozliczany", model.CellLock(Row(model, "Anna Fikcyjna", "09.2027"), "Paid"));
    }

    [Fact]
    public async Task FilterSortAndSheet_DoNotCountAnythingTwice()
    {
        TableFilter[] filter = [];
        TableSort[] sort = [];
        var (model, _, _) = await Everyone(_ => sort, _ => filter);
        var columns = TableCatalog.Find(IncomeTaxViewModel.EveryoneTable)!.Columns;
        // Styczeń–maj po 50 000 zł przychodu i 10 000 zł kosztów: razem u wszystkich dokładnie księga firmy.
        var (totals, label) = IncomeTaxViewModel.SheetTotals(columns, [.. model.Rows]);
        Assert.Equal(("Razem (miesiące)", 250_000m, 50_000m, 200_000m), (label, totals!["PeriodRevenue"], totals["PeriodCosts"], totals["PeriodIncome"]));
        Assert.Equal(["PeriodCosts", "PeriodIncome", "PeriodOtherCosts", "PeriodOtherRevenue", "PeriodRevenue"], totals.Keys.Order()); // nic narastającego ani zaliczek
        // Wiersze miesięcznych i same kwartały kwartalnego — nic nie wypada i nic nie liczy się drugi raz.
        IncomeTaxTableRow[] mixed = [.. model.Rows.Where(x => x.ContactId != 2 || x.IsSummary)];
        var (sums, mixedLabel) = IncomeTaxViewModel.SheetTotals(columns, mixed);
        Assert.Equal((250_000m, "Razem (miesiące, a bez nich kwartały)"), (sums!["PeriodRevenue"], mixedLabel));
        Assert.NotEmpty(Vatowiec.Desktop.TableSheets.Build("Zaliczki", columns, model.Rows, totals, label));

        sort = [new("Period", false)];
        await model.Arrange();
        Assert.Equal(["Anna Fikcyjna", "Bogdan Fikcyjny", "Celina Fikcyjna"], model.Rows.Take(3).Select(x => x.Cell("Taxpayer")));
        Assert.All(model.Rows.Take(3), x => Assert.Equal("01.2027", x.Cell("Period")!.ToString()));

        // Filtr ukrywa zaznaczonego podatnika: operacje nie mogą go już dotyczyć.
        Assert.Contains(model.ColumnValues("Taxpayer", null, []).Values, x => x.Value == "Bogdan Fikcyjny");
        model.Current = Row(model, "Anna Fikcyjna", "02.2027");
        filter = [new("Taxpayer", ["Bogdan Fikcyjny"])];
        await model.Arrange();
        Assert.Equal((14, 2), (model.Rows.Length, model.ContactId!.Value));
        Assert.Equal("Bogdan Fikcyjny", model.Current!.Cell("Taxpayer"));
        filter = [new("Taxpayer", ["Nikt"])];
        await model.Arrange();
        Assert.Equal((0, false, false, false), (model.Rows.Length, model.HasTaxpayer, model.CanPrint, model.CanSave));
    }

    [Fact]
    public async Task ProblemOfOnePartner_IsNamed_AndDoesNotHideOthers()
    {
        var (model, api, _) = await Everyone();
        api.Owners[1] = api.Owners[1] with { Terms = [new(202701, 1, 4), new(202704, 1, 4, null, AdvancePaymentModes.Quarterly)] };
        await model.Refresh();
        Assert.StartsWith("Bogdan Fikcyjny: Sposób wpłacania zaliczek", model.Problem);
        Assert.DoesNotContain("Anna", model.Problem);
        Assert.Equal(36, model.Rows.Length);
        model.Current = Row(model, "Bogdan Fikcyjny", "01.2027");
        Assert.Equal((false, false), (model.CanPrint, model.CanSave));
        model.Current = Row(model, "Anna Fikcyjna", "01.2027");
        Assert.Equal((true, true), (model.CanPrint, model.CanSave));

        // Został jeden podatnik — zwykły ekran bez wyboru.
        api.Owners.RemoveRange(1, 2);
        await model.Refresh();
        Assert.Equal((false, false, "IncomeTaxPeriods"), (model.HasManyOwners, model.IsEveryone, model.TableId));
        Assert.Single(model.OwnerChoices);
    }

    [Fact]
    public async Task YearEndInventory_IsChosenForOneTaxpayer()
    {
        var (model, api, _) = await Everyone();
        api.LastMonth = 12; api.Inventory = 10_000m;
        await model.Refresh();
        // Udział Anny zmienił się w trakcie roku — różnicy spisów program nie dzieli, więc wariantu nie proponuje (§3).
        model.Current = Row(model, "Anna Fikcyjna", "12.2027");
        Assert.False(model.HasVariant);
        model.Current = Row(model, "Bogdan Fikcyjny", "4. kwartał 2027");
        Assert.True(model.HasVariant);
        await model.SwitchVariant();
        Assert.Equal((true, 52_000m), (model.YearEndInventory, model.Current!.Cell("Income"))); // 50 000 zł i jedna czwarta różnicy spisów (10 000 − 2 000)
        Assert.Equal(90_000m, Row(model, "Anna Fikcyjna", "12.2027").Cell("Income"));
        model.Current = Row(model, "Anna Fikcyjna", "12.2027");
        Assert.Null(model.YearEndInventory);
        model.Owner = model.OwnerChoices.Single(x => x.Label == "Bogdan Fikcyjny");
        Assert.Equal(52_000m, model.Rows[^1].Cell("Income")); // wybór przechodzi do widoku tej osoby
        model.Year = 2026;
        Assert.Null(model.YearEndInventory);
    }

    // Wybór „Wszyscy” zmieniony w trakcie odczytu: tabela pokazuje to, co jest wybrane.
    [Fact]
    public async Task ChoiceChangedDuringRead_IsReadAgain()
    {
        var api = new PartnersFakeApi();
        var busy = false;
        async Task Run(Func<Task> action) { if (busy) return; busy = true; try { await action(); } finally { busy = false; } }
        var model = new IncomeTaxViewModel(api, Guid.NewGuid(), true, Run, _ => { }, year: 2027);
        await model.Load();
        api.Gate = new(TaskCreationOptions.RunContinuationsAsynchronously);
        model.Owner = TaxYearViewModel.EveryoneChoice;
        model.Owner = model.OwnerChoices.Single(x => x.Label == "Bogdan Fikcyjny");
        api.Gate.SetResult();
        for (var i = 0; i < 200 && (busy || model.ContactId != 2 || model.Rows.Any(x => x.ContactId != 2)); i++) await Task.Delay(20);
        Assert.Equal((false, 14, "IncomeTaxPeriods"), (model.IsEveryone, model.Rows.Length, model.TableId));
        Assert.All(model.Rows, x => Assert.Equal(2, x.ContactId));
    }

    [Fact]
    public async Task OneOwner_HasOrdinaryScreen_EvenWhenEveryoneWasRemembered()
    {
        var api = new PartnersFakeApi();
        api.Owners.RemoveRange(1, 2);
        var model = new IncomeTaxViewModel(api, Guid.NewGuid(), true, action => action(), _ => { }, year: 2027, everyone: true);
        await model.Load();
        Assert.Equal((false, 12, "IncomeTaxPeriods"), (model.IsEveryone, model.Rows.Length, model.TableId));
        Assert.Equal("Anna Fikcyjna", Assert.Single(model.OwnerChoices).Label);
    }
}

// Atrapa API: trzech wspólników (od maja inne udziały), każdy z inną formą albo sposobem wpłat. Dane wejściowe składa IncomeTaxSetup, liczy
// IncomeTaxCalculator — jak serwer. Księga: od stycznia do maja (LastMonth) po 50 000 zł przychodu i 10 000 zł kosztów.
internal sealed class PartnersFakeApi : IVatowiecApiClient
{
    public readonly List<IncomeTaxOwner> Owners = [
        new(1, "Anna Fikcyjna", [new(202701, 1, 2), new(202705, 1, 4)]),
        new(2, "Bogdan Fikcyjny", [new(202701, 1, 4, null, AdvancePaymentModes.Quarterly)]),
        new(3, "Celina Fikcyjna", [new(202701, 1, 4, IncomeTaxForms.Linear), new(202705, 1, 2, IncomeTaxForms.Linear)])];
    public readonly List<(string Path, int? Id, object Request)> Items = [];
    public IncomeTaxSaveRequest? Saved;
    public int LastMonth = 5;
    public decimal Inventory;
    public Action? BeforeSave;
    public TaskCompletionSource? Gate;
    private readonly List<IncomeTaxPaymentItem> payments = [];
    private readonly Dictionary<(int, int), IncomeTaxSaved> versions = [];

    private IncomeTaxYearResponse Year(int year, int? contactId, bool? inventory)
    {
        var owner = Owners.First(x => contactId is null || x.ContactId == contactId);
        var own = payments.Where(x => x.Value.ContactId == owner.ContactId).ToArray();
        KpirInventorySummary[] inventories = Inventory == 0 ? [] : [new(1, new(year, 1, 1), KpirInventoryReasons.YearStart, null, 1, 2_000m, 0, 2_000m, null, "v1"),
            new(2, new(year, 12, 31), KpirInventoryReasons.YearEnd, null, 1, Inventory, 0, Inventory, null, "v1")];
        var source = new IncomeTaxSource(year, year * 100 + LastMonth, owner.ContactId, [.. Owners], [new(202001, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly)],
            [.. Enumerable.Range(1, LastMonth).Select(m => new IncomeTaxMonth(year * 100 + m, m > 5 ? 0 : 50_000, m > 5 ? 0 : 10_000))], [], [],
            [.. own.Select(x => new IncomeTaxPaymentAmount(x.Value.Period, x.Value.Amount!.Value))], 0, inventories, [], inventory == true);
        var (problem, input) = IncomeTaxSetup.Build(TaxRuleBook.BuiltIn, source);
        var periods = input is null ? [] : IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input);
        return new(year, [.. Owners], owner.ContactId, input?.Form, input?.Mode, "PIT", "źródło",
            [.. periods.Select(x => new IncomeTaxRow(x, $"{owner.ContactId}:{x.Period}", versions.GetValueOrDefault((owner.ContactId, x.Period)), false, false))], problem, [], own, [], [], true)
        { Rules = [TaxRuleBook.BuiltIn.For(IncomeTaxForms.Scale, 202701)!], Years = [2026, 2027], Months = IncomeTaxMonths.Build(source, periods) };
    }

    public async Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory)
    {
        if (Gate is { } gate) await gate.Task;
        return Year(year, contactId, yearEndInventory);
    }

    public async Task<IncomeTaxYearResponse[]> IncomeTaxEveryone(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory)
    {
        if (Gate is { } gate) await gate.Task;
        return [.. Owners.Select(x => Year(year, x.ContactId, yearEndInventory.TryGetValue(x.ContactId, out var chosen) ? chosen : null))];
    }

    // „Cała firma” (§11.9): ta sama księga i te same rozliczenia osób, składa CompanyTaxYear — jak serwer.
    public Task<CompanyTaxYearResponse> IncomeTaxCompany(Guid companyId, int year, IReadOnlyDictionary<int, bool> yearEndInventory)
    {
        IncomeTaxYearResponse[] people = [.. Owners.Select(x => Year(year, x.ContactId, yearEndInventory.TryGetValue(x.ContactId, out var chosen) ? chosen : null))];
        CompanyTaxPerson[] persons = [.. people.Select((x, i) => new CompanyTaxPerson(Owners[i].Name, x.Mode, x.Problem,
            [.. x.Periods.Select(p => new CompanyTaxSettlement(p.Values.Period, p.Values.Due, p.Values.Remaining, p.Values.Blocking))], [.. x.Payments.Select(p => new IncomeTaxPaymentAmount(p.Value.Period, p.Value.Amount!.Value))]))];
        CompanyTaxMonth[] months = [.. Enumerable.Range(1, 12).Select(m => new CompanyTaxMonth(year * 100 + m, m > Math.Min(LastMonth, 5) ? 0 : 50_000, m > Math.Min(LastMonth, 5) ? 0 : 10_000))];
        return Task.FromResult(new CompanyTaxYearResponse(year, [.. Owners], CompanyTaxYear.Build(year, year * 100 + LastMonth, months, persons), CompanyTaxYear.Problems(persons), [],
            [TurnoverLimits.Build(TurnoverLimitKinds.Books, year, months.Sum(x => x.Revenue), people[0].Rules[0], null, new(1, "EUR", "NBP", "A", "1/A/NBP", new(year - 1, 10, 1), null, 4m, null, null), new(year, 5, 31))])
        { Years = [2026, 2027] });
    }

    public Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value)
    {
        Saved = value;
        var year = Year(value.Period / 100, value.ContactId, value.YearEndInventory);
        return Task.FromResult(versions[(value.ContactId, value.Period)] = new(1, 1, year.Form!, year.Mode!, "PIT", year.Periods.Single(x => x.Values.Period == value.Period).Values, "operator", DateTimeOffset.UtcNow));
    }

    public Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) => Task.FromResult(versions.Where(x => x.Key == (contactId, period)).Select(x => x.Value).ToArray());
    public Task<IncomeTaxUnpaidCandidate[]> IncomeTaxUnpaid(Guid companyId, int year, int contactId) => Task.FromResult<IncomeTaxUnpaidCandidate[]>([]);

    public Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class
    {
        BeforeSave?.Invoke();
        Items.Add((path, id, value));
        if (value.Value is IncomeTaxPaymentDraft payment)
        {
            payments.RemoveAll(x => x.Id == id);
            payments.Add(new(id ?? 100 + Items.Count, payment, "v1"));
        }
        return Task.CompletedTask;
    }

    public Task DeleteIncomeTaxItem(Guid companyId, string path, int id, string rowVersion) { payments.RemoveAll(x => x.Id == id); return Task.CompletedTask; }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}
