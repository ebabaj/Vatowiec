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
        Assert.Equal((2027, 2, "Okresy: 2"), (model.Year, model.Rows.Length, model.CountText));
        Assert.False(model.HasManyOwners);
        Assert.Equal("Zasady ogólne (skala) · zaliczki: miesięcznie", model.TermsText);
        var row = model.Current!;
        Assert.Equal(("01.2027", 60_000m, 3_600m, "nie zapisano"), (row.Cell("Period"), row.Cell("Income"), row.Cell("ToPay"), row.Cell("State")));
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
        Assert.Equal("02.2027", model.Current!.Cell("Period"));
    }

    [Fact]
    public async Task PaymentFromPeriod_IsEditedInCell()
    {
        var (model, api, _) = Create();
        await model.Load();
        await Assert.ThrowsAsync<ArgumentException>(() => model.WriteCell(model.Rows[0], "Paid", "5")); // wpłata wymaga też daty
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
    public bool CanEditLosses = true, Stale, December, YearEndInventory;
    public string? Problem;
    public int Reads, HistoryPeriod;
    private readonly List<IncomeTaxPaymentItem> payments = [];
    private readonly Dictionary<int, IncomeTaxSaved> versions = [];

    public Task<IncomeTaxYearResponse> IncomeTaxYear(Guid companyId, int year, int? contactId, bool? yearEndInventory)
    {
        Reads++;
        YearEndInventory = yearEndInventory == true;
        var last = December ? 12 : 2;
        var input = new IncomeTaxInput(year, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, year * 100 + 1, year * 100 + last,
            [.. Enumerable.Range(1, last).Select(m => December ? new IncomeTaxMonth(year * 100 + m, 10_000, 0) : new IncomeTaxMonth(year * 100 + m, m == 1 ? 100_000 : 0, m == 1 ? 40_000 : 0))],
            [], [], [.. payments.Select(x => new IncomeTaxPaymentAmount(x.Value.Period, x.Value.Amount!.Value))], 0, 1_000,
            December ? [new(year * 100 + 12, KpirInventoryReasons.YearEnd, 11_000)] : null, YearEndInventory);
        var rows = Problem is null ? IncomeTaxCalculator.Calculate(input).Select(x => new IncomeTaxRow(x, "T" + x.Period, versions.GetValueOrDefault(x.Period), false, false)).ToArray() : [];
        return Task.FromResult(new IncomeTaxYearResponse(year, [new(7, "Jan Fikcyjny", [])], 7, Problem is null ? input.Form : null, Problem is null ? input.Mode : null,
            "PIT-2027-1", "źródło", rows, Problem, [], [.. payments], [], Losses, CanEditLosses));
    }

    public Task<IncomeTaxSaved> SaveIncomeTax(Guid companyId, IncomeTaxSaveRequest value)
    {
        if (Stale) throw new ApiException(409, "Dane rozliczenia zmieniły się.") { Code = "income_tax_stale" };
        Saved = value;
        var rows = IncomeTaxYear(companyId, value.Period / 100, 7, value.YearEndInventory).Result.Periods;
        return Task.FromResult(versions[value.Period] = new(1, 1, IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, "PIT-2027-1",
            rows.Single(x => x.Values.Period == value.Period).Values, "Jan Fikcyjny", DateTimeOffset.UtcNow));
    }

    public Task<IncomeTaxSaved[]> IncomeTaxHistory(Guid companyId, int contactId, int period) { HistoryPeriod = period; return Task.FromResult(versions.Values.ToArray()); }

    public Task SaveIncomeTaxItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class
    {
        Items.Add((path, id, value));
        if (value.Value is IncomeTaxPaymentDraft payment)
        {
            payments.RemoveAll(x => x.Id == id);
            payments.Add(new(id ?? 11, payment, "v1"));
        }
        return Task.CompletedTask;
    }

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
