using Vatowiec.Core.Application;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §7: ekran DOKUMENTY → Zaliczki na podatek dochodowy — okresy z obliczeniem, zapis z pokazanym wynikiem, wybór spisu
// na 31 grudnia, widoki korekt, wpłat i strat, edycja w komórkach. Atrapa API liczy prawdziwym kalkulatorem; bez sieci.
public sealed class IncomeTaxDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();
    private static readonly DateOnly Today = new(2027, 3, 10);

    private static (IncomeTaxViewModel Model, IncomeTaxFakeApi Api, List<string> Messages) Create(bool canEdit = true)
    {
        var api = new IncomeTaxFakeApi();
        var messages = new List<string>();
        return (new IncomeTaxViewModel(api, Company, canEdit, action => action(), messages.Add, today: Today), api, messages);
    }

    private static string Plain(string text) => text.Replace('\u00a0', ' ').Replace('\u202f', ' ');

    [Fact]
    public async Task PeriodsShowStepsAndSaveSendsShownResult()
    {
        var (model, api, messages) = Create();
        await model.Load();
        Assert.Equal((2027, 12, "Miesiące: 12"), (model.Year, model.Rows.Length, model.CountText));
        Assert.False(model.HasManyOwners);
        Assert.Equal("Zasady ogólne (skala) · zaliczki: miesięcznie", model.TermsText);
        var row = model.Current!;
        Assert.Equal(("01.2027", 60_000m, 3_600m, "nie zapisano"), (row.Cell("Period")!.ToString(), row.Cell("Income"), row.Cell("ToPay"), row.Cell("State")));
        Assert.Equal(new DateOnly(2027, 2, 22), row.Cell("DueDate")); // 20 lutego 2027 to sobota
        Assert.Contains(model.Steps, x => x.Label == "Do wpłaty do 22.02.2027" && Plain(x.Amount) == "3 600,00 zł" && x.IsResult);
        Assert.DoesNotContain(model.Steps, x => x.Label.Contains("Strata z lat")); // kroków bez kwoty nie pokazujemy

        await model.Save();
        Assert.Equal((7, 202701, "T202701", false), (api.Saved!.ContactId, api.Saved.Period, api.Saved.Token, api.Saved.YearEndInventory));
        Assert.Contains("Zapisano rozliczenie za 01.2027 (wersja 1)", messages[^1]);
        Assert.False(model.CanSave);
        Assert.Contains("Zapisano wersję 1", model.SavedText);
        Assert.Equal("zapisano", model.Current!.Cell("State"));

        // Wynik zmienił się przed zapisem: komunikat i od razu świeże obliczenie.
        model.Current = model.Rows[1];
        api.Stale = true;
        var reads = api.Reads;
        await Assert.ThrowsAsync<ApiException>(model.Save);
        Assert.Equal(reads + 1, api.Reads);

        await model.Open(IncomeTaxViewModel.History);
        Assert.Equal(("IncomeTaxHistory", 202702), (model.TableId, api.HistoryPeriod));
        Assert.Equal(1, Assert.Single(model.Rows).Cell("Version"));
        await model.Back();
        Assert.Equal("02.2027", model.Current!.Cell("Period")!.ToString());
    }

    // §11.7: przy zaliczkach kwartalnych widać 12 miesięcy i podsumowania kwartałów; zaliczka, wpłata i zapis są tylko przy kwartale.
    [Fact]
    public async Task QuarterlyYear_ShowsTwelveMonths_AndQuarterSummaries()
    {
        var (model, api, messages) = Create();
        api.Mode = AdvancePaymentModes.Quarterly;
        api.LastMonth = 5;
        await model.Load();
        string[] names = [.. model.Rows.Select(x => x.Cell("Period")!.ToString()!)];
        Assert.Equal(["01.2027", "02.2027", "03.2027", "1. kwartał 2027", "04.2027", "05.2027", "06.2027", "2. kwartał 2027", "07.2027", "08.2027", "09.2027", "10.2027", "11.2027", "12.2027"], names);
        Assert.Equal("Miesiące: 12 · kwartały: 2", model.CountText);
        Assert.Equal([3, 7], model.Rows.Select((x, i) => (x, i)).Where(x => x.x.IsSummary).Select(x => x.i));
        Assert.Equal("1. kwartał 2027", model.Current!.Cell("Period")!.ToString()); // pierwszy okres do zapisania, nie miesiąc

        // Styczeń 60 000 zł dochodu, potem bez obrotów; kwartał ma sumę swoich miesięcy, a zaliczka jest tylko przy nim.
        var (january, february, first, second) = (model.Rows[0], model.Rows[1], model.Rows[3], model.Rows[7]);
        Assert.Equal((100_000m, 40_000m, 60_000m, 60_000m), (january.Cell("PeriodRevenue"), january.Cell("PeriodCosts"), january.Cell("PeriodIncome"), january.Cell("Income")));
        Assert.Equal((0m, 60_000m, "bez obrotów"), (february.Cell("PeriodIncome"), february.Cell("Income"), february.Cell("State")));
        Assert.Equal((60_000m, 60_000m, 3_600m), (first.Cell("PeriodIncome"), first.Cell("Income"), first.Cell("ToPay")));
        Assert.Equal((0m, 60_000m, 0m), (second.Cell("PeriodIncome"), second.Cell("Income"), second.Cell("Due")));
        foreach (var month in model.Rows.Where(x => !x.IsSummary))
            Assert.All(new[] { "Due", "ToPay", "DueDate", "Tax", "TaxBase", "Paid", "PaidOn", "Remaining" }, column => Assert.Null(month.Cell(column)));
        Assert.Equal((null, "jeszcze nie rozliczany"), (model.Rows[8].Cell("Income"), model.Rows[8].Cell("State")));

        // Zaznaczony miesiąc: własne kwoty, księga tego miesiąca, bez zapisu i wpłaty; przejście do obliczenia kwartału.
        model.Current = january;
        Assert.Equal((false, false, true, (202701, 202701)), (model.CanSave, model.HasDetails, model.ShowsDetails, model.LedgerRange));
        Assert.Contains(model.Steps, x => x.Label == "Dochód za miesiąc" && Plain(x.Amount) == "60 000,00 zł" && x.IsResult);
        Assert.Contains("1. kwartał 2027", model.InfoText);
        Assert.Contains("1. kwartał 2027", model.CellLock(january, "Paid"));
        Assert.Null(model.CellLock(first, "Paid"));
        await Assert.ThrowsAsync<ArgumentException>(() => model.WriteCell(january, "Paid", "100"));
        Assert.Empty(api.Items);
        model.ShowQuarter();
        Assert.Same(first, model.Current);
        Assert.Contains(model.Steps, x => x.Label.StartsWith("Do wpłaty do", StringComparison.Ordinal) && Plain(x.Amount) == "3 600,00 zł");
        Assert.Equal((202701, 202703), model.LedgerRange);

        await model.WriteCell(first, "Paid", "3600");
        await model.WriteCell(model.Rows[3], "PaidOn", "20.04.2027");
        Assert.Equal(202703, Assert.IsType<IncomeTaxWriteRequest<IncomeTaxPaymentDraft>>(Assert.Single(api.Items).Request).Value!.Period);
        Assert.Contains("1. kwartał 2027", messages[^1]);
        model.Current = model.Rows[3];
        await model.Save();
        Assert.Equal(202703, api.Saved!.Period);

        // Arkusz: suma liczy miesiące, bez kwartałów; same kwartały (filtr) dają tę samą kwotę.
        var columns = TableCatalog.Find("IncomeTaxPeriods")!.Columns;
        var (totals, label) = IncomeTaxViewModel.SheetTotals(columns, [.. model.Rows]);
        Assert.Equal(("Razem (miesiące)", 100_000m, 40_000m, 60_000m), (label, totals!["PeriodRevenue"], totals["PeriodCosts"], totals["PeriodIncome"]));
        Assert.DoesNotContain("Income", totals.Keys);
        Assert.DoesNotContain("Due", totals.Keys);
        Assert.Equal(60_000m, IncomeTaxViewModel.SheetTotals(columns, [.. model.Rows.Where(x => x.IsSummary)]).Totals!["PeriodIncome"]);
        Assert.Null(IncomeTaxViewModel.SheetTotals([.. columns.Where(x => x.Id == "Due")], [.. model.Rows]).Totals);
        Assert.NotEmpty(Vatowiec.Desktop.TableSheets.Build("Zaliczki", columns, model.Rows, totals, label));
    }

    // Kolejność według kalendarza także po sortowaniu; filtr według nazwy okresu.
    [Fact]
    public async Task Periods_AreSortedByCalendar()
    {
        var api = new IncomeTaxFakeApi { Mode = AdvancePaymentModes.Quarterly, LastMonth = 12 };
        TableFilter[] filter = [];
        var model = new IncomeTaxViewModel(api, Company, true, action => action(), _ => { }, _ => [new("Period", true)], _ => filter, 2027);
        await model.Load();
        Assert.Equal(["4. kwartał 2027", "12.2027", "11.2027", "10.2027", "3. kwartał 2027"], model.Rows.Take(5).Select(x => x.Cell("Period")!.ToString()));
        Assert.Contains(model.ColumnValues("Period", null, []).Values, x => x.Value == "1. kwartał 2027");
    }

    // Wstrzymane zaliczki i miesiące ryczałtu: rok nadal widać, a stan mówi, dlaczego miesiąca nie ma w zaliczkach.
    [Fact]
    public async Task MonthsOutsideAdvances_ExplainWhy()
    {
        var (model, api, _) = Create();
        api.LumpSumTo = 202701;
        await model.Load();
        Assert.Equal(12, model.Rows.Length);
        Assert.Equal((null, null), (model.Rows[0].Cell("PeriodIncome"), model.Rows[0].Cell("Income")));
        Assert.StartsWith("poza zaliczkami: ", model.Rows[0].Cell("State")!.ToString());
        Assert.Equal("nie zapisano", model.Rows[1].Cell("State"));
        model.Current = model.Rows[0];
        Assert.Null(model.LedgerRange);
        Assert.Contains("nie wchodzi do zaliczek", model.InfoText);
        api.Problem = "Nie ustalono, jak właściciel wpłaca zaliczki.";
        await model.Refresh();
        Assert.Equal((12, api.Problem, ""), (model.Rows.Length, model.Problem, model.ListStatus));
        Assert.All(model.Rows, x => Assert.Null(x.Cell("Due")));
        Assert.Null(model.ShownPeriod);
    }

    [Fact]
    public async Task PaymentFromPeriod_IsEditedInCell()
    {
        var (model, api, _) = Create();
        await model.Load();
        await model.PayCurrent();
        Assert.Equal((IncomeTaxViewModel.Payments, true, "01.2027", "3 600,00"), (model.View, model.IsAdding, model.NewPeriod, Plain(model.NewAmount)));
        model.NewDate = "22.02.2027";
        await model.Add();
        var (path, id, request) = Assert.Single(api.Items);
        var payment = Assert.IsType<IncomeTaxWriteRequest<IncomeTaxPaymentDraft>>(request);
        Assert.Equal((IncomeTaxItems.Payments, (int?)null, 202701, new DateOnly(2027, 2, 22), 3_600m), (path, id, payment.Value!.Period, payment.Value.PaidOn!.Value, payment.Value.Amount!.Value));
        Assert.NotNull(payment.OperationId);
        Assert.Single(model.Rows);

        await model.Back();
        Assert.Equal((3_600m, 0m), (model.Rows[0].Cell("Paid"), model.Rows[0].Cell("Remaining")));
        await model.WriteCell(model.Rows[0], "Paid", "3500.00");
        var update = Assert.IsType<IncomeTaxWriteRequest<IncomeTaxPaymentDraft>>(api.Items[^1].Request);
        Assert.Equal((3_500m, "v1", (Guid?)null), (update.Value!.Amount!.Value, update.RowVersion, update.OperationId));
    }

    // Wpłata powstaje w tabeli okresów, bez „Dodaj wpłatę”; po utraconej odpowiedzi ponowienie ma ten sam klucz.
    [Fact]
    public async Task NewPayment_IsTypedInPeriodRow_AndRepeatedWithTheSameKey()
    {
        var (model, api, messages) = Create();
        await model.Load();
        await model.WriteCell(model.Rows[0], "PaidOn", "22.02.2027");
        Assert.Contains("Wpisz jeszcze kwotę", messages[^1]);
        Assert.Empty(api.Items);
        api.Broken = true;
        await Assert.ThrowsAsync<HttpRequestException>(() => model.WriteCell(model.Rows[0], "Paid", "3600"));
        Assert.Equal((null, new DateOnly(2027, 2, 22)), (model.Rows[0].Cell("Paid"), model.Rows[0].Cell("PaidOn")));
        api.Broken = false;
        await model.WriteCell(model.Rows[0], "Paid", "3600");
        var sent = api.Items.Select(x => Assert.IsType<IncomeTaxWriteRequest<IncomeTaxPaymentDraft>>(x.Request)).ToArray();
        Assert.Equal(new IncomeTaxPaymentDraft(7, 202701, new DateOnly(2027, 2, 22), 3_600m), sent[1].Value);
        Assert.Equal((2, sent[0].OperationId), (sent.Length, sent[1].OperationId));
        Assert.NotNull(sent[0].OperationId);
        Assert.Equal((3_600m, 0m), (model.Rows[0].Cell("Paid"), model.Rows[0].Cell("Remaining")));
        Assert.False(model.HasStartedPayments);
    }

    [Fact]
    public async Task LossesNeedOwnPermission_AndShowLimitForYear()
    {
        var (model, api, _) = Create();
        api.Losses = [new(3, new(7, 2025, 40_000m, 10_000m, Deductions: [new(2026, 5_000m, TaxLossDeductionKinds.Half), new(2027, 20_000m, TaxLossDeductionKinds.Half)]), "L1")];
        api.CanEditLosses = false;
        await model.Load();
        await model.Open(IncomeTaxViewModel.Losses);
        Assert.False(model.CanEditView);
        Assert.Empty(model.EditableColumns);
        var row = Assert.Single(model.Rows);
        Assert.Equal((5_000m, 20_000m, 20_000m, 5_000m, "2030"), (row.Cell("OtherYears"), row.Cell("Deduction"), row.Cell("Limit"), row.Cell("Left"), row.Cell("LastYear")));

        api.CanEditLosses = true;
        await model.Refresh();
        await model.WriteCell(model.Rows[0], "DeductionKind", TaxLossDeductionKinds.OneTime);
        var sent = Assert.IsType<IncomeTaxWriteRequest<TaxLossDraft>>(api.Items[^1].Request).Value!;
        Assert.Equal([new(2026, 5_000m, TaxLossDeductionKinds.Half), new(2027, 20_000m, TaxLossDeductionKinds.OneTime)], sent.Deductions!);
        Assert.Equal(2026, Assert.Single(IncomeTaxViewModel.Changed(api.Losses[0].Value, 2027, "Deduction", null).Deductions!).Year);
    }

    [Fact]
    public async Task UnpaidInvoices_OnlyMarkedOnesBecomeAdjustments()
    {
        var (model, api, messages) = Create();
        var past = new DateOnly(2026, 1, 20);
        IncomeTaxUnpaidCandidate Invoice(int id, decimal? amount, string? exclusion = null, DateOnly? due = null) => new(id, TaxAdjustmentKinds.UnpaidLiability, "FZ", $"F {id}/2026",
            past, "Kontrahent Fikcyjny", 1_230m, "PLN", due ?? past, (due ?? past).AddDays(90), 202704, 1_000m, amount, exclusion, amount is null ? "kilka terminów płatności — wpisz kwotę raty" : null);
        api.Unpaid = [Invoice(1, 1_000m), Invoice(2, null), Invoice(3, 500m, "podmiot powiązany"), Invoice(4, 700m), Invoice(5, 5m, due: DateOnly.FromDateTime(DateTime.Today))];
        await model.Load();
        await model.Open(IncomeTaxViewModel.Unpaid);
        Assert.Equal(("IncomeTaxUnpaid", 28d, "Faktury: 5"), (model.TableId, model.HeaderInset, model.CountText));
        Assert.Equal("90 dni jeszcze nie minęło", model.Rows[4].Cell("State"));
        Assert.False(model.CanApplyUnpaid);
        Assert.False(model.CanDelete);
        model.SelectAllUnpaid(true);
        Assert.Equal([true, true, false, true, false], model.Rows.Select(x => x.Selected)); // wyłączone i przedwczesne zostają bez zaznaczenia
        model.Rows[3].Selected = false;
        await model.WriteCell(model.Rows[0], "Amount", "900");
        Assert.Equal((900m, true), (model.Rows[0].Cell("Amount"), model.Rows[0].Selected));
        Assert.Empty(api.Items);

        await model.ApplyUnpaid();
        var draft = Assert.IsType<IncomeTaxWriteRequest<TaxAdjustmentDraft>>(Assert.Single(api.Items).Request).Value!;
        Assert.Equal((7, 202704, TaxAdjustmentKinds.UnpaidLiability, 900m, 1), (draft.ContactId, draft.Period, draft.Kind, draft.Amount!.Value, draft.DocumentId!.Value));
        Assert.Contains("zapisano: 1, pominięto: 1", messages[^1]);
        Assert.Contains("wpisz kwotę", model.Rows.Single(x => x.Name == "F 2/2026").Cell("State")!.ToString());

        // Zerwane połączenie: ponowienie idzie z tym samym kluczem operacji.
        foreach (var x in model.Rows) x.Selected = x.Name == "F 4/2026";
        api.Broken = true;
        await Assert.ThrowsAsync<HttpRequestException>(model.ApplyUnpaid);
        api.Broken = false;
        Assert.Contains("wynik nieustalony", model.Rows.Single(x => x.Name == "F 4/2026").Cell("State")!.ToString());
        await model.ApplyUnpaid();
        var retried = api.Items.Skip(1).Select(x => ((IncomeTaxWriteRequest<TaxAdjustmentDraft>)x.Request).OperationId).ToArray();
        Assert.Equal(2, retried.Length);
        Assert.Equal(retried[0], retried[1]);
    }

    [Fact]
    public async Task PaidInvoice_PreparesReverseAdjustment()
    {
        var (model, api, _) = Create();
        api.Adjustments = [new(4, new(7, 202704, TaxAdjustmentKinds.UnpaidReceivable, 900m, DocumentId: 12), "A1", "F 1/2027"), new(5, new(7, 202704, TaxAdjustmentKinds.OtherCosts, 1m), "A2")];
        await model.Load();
        await model.Open(IncomeTaxViewModel.Adjustments);
        model.Current = model.Rows[1];
        Assert.False(model.CanSettle);
        model.Current = model.Rows[0];
        model.StartSettlement();
        Assert.Equal((TaxAdjustmentKinds.ReceivablePaid, "", "zapłata F 1/2027"), (model.NewKind.Code, model.NewPeriod, model.NewText));
        await Assert.ThrowsAsync<ArgumentException>(model.Add); // miesiąc zapłaty wpisuje użytkownik
        model.NewPeriod = "06.2027";
        await model.Add();
        var draft = ((IncomeTaxWriteRequest<TaxAdjustmentDraft>)api.Items.Single().Request).Value!;
        Assert.Equal((202706, TaxAdjustmentKinds.ReceivablePaid, 900m, 12), (draft.Period, draft.Kind, draft.Amount!.Value, draft.DocumentId!.Value));
    }

    [Fact]
    public async Task YearEndInventoryIsUsersChoice()
    {
        var (model, api, _) = Create();
        api.December = true;
        model.Year = 2026;
        Assert.Equal(12, model.Rows.Length);
        model.Current = model.Rows[^1];
        Assert.True(model.HasVariant);
        Assert.Contains("pokazano zaliczkę bez spisu", model.VariantText);
        await model.SwitchVariant();
        Assert.True(api.YearEndInventory);
        Assert.Contains("pokazano zaliczkę ze spisem", model.VariantText);
        await model.Save();
        Assert.True(api.Saved!.YearEndInventory);
    }

    [Fact]
    public async Task WithoutPermission_NothingIsSent_AndProblemIsShown()
    {
        var (model, api, _) = Create(canEdit: false);
        await model.Load();
        Assert.False(model.CanSave);
        await model.Save();
        await model.Open(IncomeTaxViewModel.Adjustments);
        model.StartAdding();
        Assert.False(model.IsAdding);
        Assert.Empty(api.Items);
        api.Problem = "Nie ustalono formy opodatkowania na 2027 r.";
        await model.Back();
        Assert.Equal((api.Problem, ""), (model.Problem, model.ListStatus));
        Assert.Throws<ArgumentException>(() => IncomeTaxViewModel.Changed(new TaxAdjustmentDraft(7, 202701, TaxAdjustmentKinds.OtherCosts, 1), "Amount", null));
        Assert.Equal(TaxAdjustmentKinds.OtherDeduction, IncomeTaxViewModel.Changed(new TaxAdjustmentDraft(7, 202701, TaxAdjustmentKinds.OtherCosts, 1), "Kind", TaxAdjustmentKinds.OtherDeduction).Kind);
    }

    [Fact]
    public void EveryTableHasDefinition_AndKnownCells()
    {
        foreach (var table in IncomeTaxViewModel.Tables)
        {
            var definition = TableCatalog.Find(table);
            Assert.NotNull(definition);
            Assert.Equal(definition.Columns.Length, definition.Columns.Select(x => x.Id).Distinct().Count());
            Assert.Equal(definition.Columns.Length, definition.Columns.Select(x => x.Order).Distinct().Count());
        }
    }
}

// Atrapa API zaliczek: jeden podatnik, 60 000 zł dochodu w styczniu (2026: cały rok po 10 000 zł), wpłaty i straty w pamięci.
internal sealed class IncomeTaxFakeApi : IVatowiecApiClient
{
    public readonly List<(string Path, int? Id, object Request)> Items = [];
    public IncomeTaxSaveRequest? Saved;
    public TaxLossItem[] Losses = [];
    public IncomeTaxUnpaidCandidate[] Unpaid = [];
    public TaxAdjustmentItem[] Adjustments = [];
    public IncomeTaxOwner? Partner;
    public bool Broken;
    public bool CanEditLosses = true, Stale, December, YearEndInventory;
    public string Mode = AdvancePaymentModes.Monthly;
    public int LastMonth = 2, LumpSumTo;
    public string? Problem;
    public int Reads, HistoryPeriod;
    private readonly List<IncomeTaxPaymentItem> payments = [];
    private readonly Dictionary<int, IncomeTaxSaved> versions = [];

    public Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory)
    {
        Reads++;
        YearEndInventory = yearEndInventory == true;
        var last = December ? 12 : LastMonth;
        var start = LumpSumTo > 0 ? LumpSumTo + 1 : year * 100 + 1;
        var input = new IncomeTaxInput(year, IncomeTaxForms.Scale, Mode, start, year * 100 + last,
            [.. Enumerable.Range(1, last).Where(m => year * 100 + m >= start).Select(m => December ? new IncomeTaxMonth(year * 100 + m, 10_000, 0) : new IncomeTaxMonth(year * 100 + m, m == 1 ? 100_000 : 0, m == 1 ? 40_000 : 0))],
            [], [], [.. payments.Select(x => new IncomeTaxPaymentAmount(x.Value.Period, x.Value.Amount!.Value))], 0, 1_000,
            December ? [new(year * 100 + 12, KpirInventoryReasons.YearEnd, 11_000)] : null, YearEndInventory);
        IncomeTaxFirmTerms[] firm = [.. LumpSumTo > 0 ? new IncomeTaxFirmTerms[] { new(year * 100 + 1, IncomeTaxForms.LumpSum, null) } : [], new(start, IncomeTaxForms.Scale, Mode)];
        var months = IncomeTaxMonths.Build(new(year, year * 100 + last, 7, [new(7, "Jan Fikcyjny", [])], firm, input.Months, [], [], [], 0, [], [], false),
            Problem is null ? IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input) : []);
        var rows = Problem is null ? IncomeTaxCalculator.Calculate(TaxRuleBook.BuiltIn, input).Select(x => new IncomeTaxRow(x, "T" + x.Period, versions.GetValueOrDefault(x.Period), false, false)).ToArray() : [];
        return Task.FromResult(new IncomeTaxYearResponse(year, [new(7, "Jan Fikcyjny", []), .. Partner is { } p ? new[] { p } : []], contactId ?? 7, Problem is null ? input.Form : null, Problem is null ? input.Mode : null,
            "PIT-2027-1", "źródło", rows, Problem, Adjustments, [.. payments], [], Losses, CanEditLosses)
        { Rules = [TaxRuleBook.BuiltIn.For(IncomeTaxForms.Scale, year * 100 + 1)!], Years = [2026, 2027], Months = months });
    }

    public Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value)
    {
        if (Stale) throw new ApiException(409, "Dane rozliczenia zmieniły się.") { Code = "income_tax_stale" };
        Saved = value;
        var rows = IncomeTaxYear(companyId, value.Period / 100, 7, value.YearEndInventory).Result.Periods;
        return Task.FromResult(versions[value.Period] = new(1, 1, IncomeTaxForms.Scale, Mode, "PIT-2027-1",
            rows.Single(x => x.Values.Period == value.Period).Values, "Jan Fikcyjny", DateTimeOffset.UtcNow));
    }

    public Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) { HistoryPeriod = period; return Task.FromResult(versions.Values.ToArray()); }

    public Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class
    {
        Items.Add((path, id, value));
        if (Broken) throw new HttpRequestException("zerwane połączenie");
        if (value.Value is TaxAdjustmentDraft { DocumentId: { } document }) Unpaid = [.. Unpaid.Where(x => x.DocumentId != document)];
        if (value.Value is IncomeTaxPaymentDraft payment)
        {
            payments.RemoveAll(x => x.Id == id);
            payments.Add(new(id ?? 11, payment, "v1"));
        }
        return Task.CompletedTask;
    }

    public Task<IncomeTaxUnpaidCandidate[]> IncomeTaxUnpaid(Guid companyId, int year, int contactId) => Task.FromResult(Unpaid);

    public Task DeleteIncomeTaxItem(Guid companyId, string path, int id, string rowVersion) => Task.CompletedTask;

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}
