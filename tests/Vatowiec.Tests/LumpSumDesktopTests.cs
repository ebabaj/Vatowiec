using Vatowiec.Core.Application;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §5: ekran DOKUMENTY → Ryczałt — okresy z obliczeniem, zapis pokazanego wyniku, obliczenie według stawek, najem prywatny
// z progiem, korekty ze stawką, wpłaty i ustawienia roku. Atrapa API liczy prawdziwym kalkulatorem; bez sieci.
public sealed class LumpSumDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();

    private static (LumpSumViewModel Model, LumpSumFakeApi Api, List<string> Messages) Create(bool canEdit = true)
    {
        var api = new LumpSumFakeApi();
        var messages = new List<string>();
        return (new LumpSumViewModel(api, Company, canEdit, action => action(), messages.Add, year: 2026, today: new DateOnly(2026, 3, 10)), api, messages);
    }

    private static string Plain(string text) => text.Replace('\u00a0', ' ').Replace('\u202f', ' ');

    [Fact]
    public async Task PeriodsShowSteps_AndSaveSendsShownResult()
    {
        var (model, api, messages) = Create();
        await model.Load();
        Assert.Equal((2026, 2, "Okresy: 2"), (model.Year, model.Rows.Length, model.CountText));
        Assert.Equal("Wpłaty: miesięcznie", model.TermsText);
        // Styczeń: 10 000 zł po 8,5% = 850 zł.
        var row = model.Current!;
        Assert.Equal(("01.2026", 10_000m, 850m, "nie zapisano"), (row.Cell("Period"), row.Cell("BusinessRevenue"), row.Cell("ToPay"), row.Cell("State")));
        Assert.Contains(model.Steps, x => x.Label.StartsWith("Do wpłaty do", StringComparison.Ordinal) && Plain(x.Amount) == "850,00 zł" && x.IsResult);
        Assert.Contains(model.Steps, x => Plain(x.Label) == "8,5% od 10 000,00 zł");
        Assert.DoesNotContain(model.Steps, x => x.Label == "Najem prywatny");

        await model.Save();
        Assert.Equal((7, 202601, "T202601"), (api.Saved!.ContactId, api.Saved.Period, api.Saved.Token));
        Assert.Contains("Zapisano rozliczenie za 01.2026 (wersja 1)", messages[^1]);
        Assert.False(model.CanSave);

        model.Current = model.Rows[1];
        api.Stale = true;
        var reads = api.Reads;
        await Assert.ThrowsAsync<ApiException>(model.Save);
        Assert.Equal(reads + 1, api.Reads);

        await model.Open(LumpSumViewModel.History);
        Assert.Equal("LumpSumHistory", model.TableId);
        Assert.Single(model.Rows);
        await model.Back();
        Assert.Equal("02.2026", model.Current!.Cell("Period"));
    }

    [Fact]
    public async Task RatesView_ShowsCalculationOfPeriod_AndYearSummary()
    {
        var (model, _, _) = Create();
        await model.Load();
        await model.OpenYearSummary();
        Assert.Equal(("LumpSumRates", "Stawki: 2"), (model.TableId, model.CountText));
        Assert.Equal(["12%", "8,5%"], model.Rows.Select(x => x.Cell("Rate")));
        Assert.Equal((5_000m, 10_000m), (model.Rows[0].Cell("Revenue"), model.Rows[1].Cell("Revenue")));
        Assert.Contains("01–02.2026", model.ViewTitle); // rok jeszcze trwa — to nie jest zestawienie roczne
        Assert.True(model.HasDetails);
        Assert.False(model.CanEditView);
        await model.Back();
        model.Current = model.Rows[0];
        await model.OpenRates();
        Assert.Equal("8,5%", Assert.Single(model.Rows).Cell("Rate"));
    }

    [Fact]
    public async Task PrivateRent_ShowsThreshold_AndIsEditedInCell()
    {
        var (model, api, _) = Create();
        await model.Load();
        await model.Open(LumpSumViewModel.Rents);
        Assert.Contains("Do 100 000,00 zł stawka 8,5%, od nadwyżki 12,5%", Plain(model.ListStatus));
        model.StartAdding();
        model.NewDate = "5.02.2026"; model.NewAmount = "120 000"; model.NewText = "najem lokalu";
        await model.Add();
        var draft = ((IncomeTaxWriteRequest<PrivateRentDraft>)api.Items[^1].Request).Value!;
        Assert.Equal((LumpSumItems.Rents, new DateOnly(2026, 2, 5), 120_000m, false), (api.Items[^1].Path, draft.ReceivedOn!.Value, draft.Amount!.Value, draft.RelatedParty));
        Assert.Contains("próg przekroczono o 20 000,00 zł", Plain(model.ListStatus));
        await model.WriteCell(model.Rows[0], "RelatedParty", "true");
        Assert.True(((IncomeTaxWriteRequest<PrivateRentDraft>)api.Items[^1].Request).Value!.RelatedParty);

        // Najem całego małżeństwa podwaja próg — decyduje użytkownik w ustawieniach roku.
        await model.Back();
        model.StartChoosing();
        model.NewJoint = true;
        model.NewMode = LumpSumViewModel.Modes[2];
        await model.SaveChoice();
        var choice = ((IncomeTaxWriteRequest<LumpSumYearDraft>)api.Items[^1].Request).Value!;
        Assert.Equal((LumpSumItems.Years, 2026, AdvancePaymentModes.Quarterly, true), (api.Items[^1].Path, choice.Year, choice.Mode, choice.JointRent));
        Assert.Contains("najem całego małżeństwa", model.TermsText);
        await model.Open(LumpSumViewModel.Rents);
        Assert.Contains("do progu zostało 80 000,00 zł", Plain(model.ListStatus));
    }

    [Fact]
    public async Task AdjustmentNeedsRate_OnlyForRevenue()
    {
        var (model, api, _) = Create();
        await model.Load();
        await model.Open(LumpSumViewModel.Adjustments);
        model.StartAdding();
        Assert.True(model.NeedsRate);
        model.NewPeriod = "01.2026"; model.NewAmount = "500";
        await Assert.ThrowsAsync<ArgumentException>(model.Add); // przychód bez stawki
        model.NewRate = model.RateChoices.Single(x => x.Code == "3");
        await model.Add();
        Assert.Equal(3m, ((IncomeTaxWriteRequest<LumpSumAdjustmentDraft>)api.Items[^1].Request).Value!.Rate);

        var deduction = LumpSumViewModel.Changed(new LumpSumAdjustmentDraft(7, 202601, LumpSumAdjustmentKinds.OtherRevenue, 5, 3m), "Kind", LumpSumAdjustmentKinds.OtherDeduction);
        Assert.Null(deduction.Rate);
        Assert.Equal(8.5m, LumpSumViewModel.Changed(new LumpSumAdjustmentDraft(7, 202601, LumpSumAdjustmentKinds.OtherRevenue, 5, 3m), "Rate", "8.5").Rate);
        Assert.Throws<ArgumentException>(() => LumpSumViewModel.Changed(new LumpSumAdjustmentDraft(7, 202601, LumpSumAdjustmentKinds.OtherRevenue, 5, 3m), "Rate", "dziewięć"));
    }

    // ADR-086 §6: wielkości z reguł wpisuje się w komórkach; puste pole usuwa wartość, reguły bez własnych danych nie pokazują widoku.
    [Fact]
    public async Task OwnData_RowsFromRulesAndCellSave()
    {
        var (model, api, _) = Create();
        await model.Load();
        Assert.False(model.HasOwnData);
        var rules = TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, 202601)!;
        api.Rules = [rules with { OwnData = [new("ulga", "Ulga na rok"), new("dojazdy", "Dojazdy", true)] }];
        await model.Load();
        Assert.True(model.HasOwnData);
        await model.Open(TaxYearViewModel.OwnData);
        Assert.Equal(("LumpSumOwn", 13), (model.TableId, model.Rows.Length));
        Assert.Equal(("cały rok", "03.2026"), (model.Rows[0].Cell("Month"), model.Rows[3].Cell("Month")));
        await model.WriteCell(model.Rows[3], "Amount", "120,50");
        var (path, id, request) = api.Items[^1];
        Assert.Equal((LumpSumItems.Own, null, new TaxOwnValueDraft(7, 2026, 3, "dojazdy", 120.50m)), (path, id, ((IncomeTaxWriteRequest<TaxOwnValueDraft>)request).Value));
        Assert.Equal(120.50m, model.Rows[3].Cell("Amount"));
        await model.WriteCell(model.Rows[3], "Notes", "bilety");
        Assert.Equal((14, "v1"), (api.Items[^1].Id, ((IncomeTaxWriteRequest<TaxOwnValueDraft>)api.Items[^1].Request).RowVersion));
    }

    [Fact]
    public async Task Method_IsChosenForYear()
    {
        var (model, api, _) = Create();
        await model.Load();
        model.StartChoosing();
        Assert.Null(model.NewMethod.Code);
        model.NewMethod = LumpSumViewModel.Methods.Single(x => x.Code == LumpSumMethods.SeparateCarry);
        await model.SaveChoice();
        Assert.Equal(LumpSumMethods.SeparateCarry, ((IncomeTaxWriteRequest<LumpSumYearDraft>)api.Items[^1].Request).Value!.Method);
        Assert.Contains("każdy okres osobno", model.TermsText);
        Assert.Contains("kwoty tego okresu", model.DetailsTitle);
        Assert.Contains(model.Steps, x => x.Label == "Ryczałt za okres (pełne złote)");
    }

    [Fact]
    public async Task PaymentFromPeriod_IsProposedWithAmountToPay()
    {
        var (model, api, _) = Create();
        await model.Load();
        await model.PayCurrent();
        Assert.Equal((LumpSumViewModel.Payments, true, "01.2026", "850,00"), (model.View, model.IsAdding, model.NewPeriod, Plain(model.NewAmount)));
        model.NewDate = "20.02.2026";
        await model.Add();
        Assert.Equal(LumpSumItems.Payments, api.Items[^1].Path);
        await model.Back();
        Assert.Equal((850m, 0m), (model.Rows[0].Cell("Paid"), model.Rows[0].Cell("Remaining")));
    }

    [Fact]
    public async Task NewPayment_WaitsForDate_AndIsSavedFromCells()
    {
        var (model, api, messages) = Create();
        await model.Load();
        await Assert.ThrowsAsync<ArgumentException>(() => model.WriteCell(model.Rows[0], "Paid", "-5"));
        Assert.False(model.HasStartedPayments);
        await model.WriteCell(model.Rows[0], "Paid", "126");
        Assert.Empty(api.Items);
        Assert.Equal((126m, null, true), (model.Rows[0].Cell("Paid"), model.Rows[0].Cell("PaidOn"), model.HasStartedPayments));
        Assert.Contains("Wpisz jeszcze datę wpłaty", messages[^1]);
        Assert.Contains(model.CellStates, x => x.Key.EndsWith("|PaidOn", StringComparison.Ordinal) && x.Value.Kind == "Warning");
        await model.Refresh(); // odczyt nie gubi wpisanej kwoty
        Assert.Equal(126m, model.Rows[0].Cell("Paid"));

        await model.WriteCell(model.Rows[0], "PaidOn", "20.02.2026");
        var (path, id, request) = Assert.Single(api.Items);
        var sent = Assert.IsType<IncomeTaxWriteRequest<IncomeTaxPaymentDraft>>(request);
        Assert.Equal((LumpSumItems.Payments, null, new IncomeTaxPaymentDraft(7, 202601, new DateOnly(2026, 2, 20), 126m)), (path, id, sent.Value));
        Assert.Equal((126m, 724m, false), (model.Rows[0].Cell("Paid"), model.Rows[0].Cell("Remaining"), model.HasStartedPayments));
        Assert.Empty(model.CellStates);
        Assert.Contains("Zapisano wpłatę za 01.2026: 126,00 zł, 20.02.2026.", Plain(messages[^1]));

        await model.WriteCell(model.Rows[1], "Paid", "10");
        await model.WriteCell(model.Rows[1], "Paid", ""); // wyczyszczenie rozpoczętej wpłaty niczego nie wysyła
        Assert.Equal((1, false), (api.Items.Count, model.HasStartedPayments));
    }

    [Fact]
    public async Task WithoutPermission_NothingIsSent_AndProblemIsShown()
    {
        var (model, api, _) = Create(canEdit: false);
        await model.Load();
        Assert.False(model.CanSave);
        await model.Save();
        model.StartChoosing();
        Assert.False(model.IsChoosing);
        await model.Open(LumpSumViewModel.Rents);
        model.StartAdding();
        Assert.False(model.IsAdding);
        Assert.Empty(api.Items);
        api.Problem = "Firma nie jest na ryczałcie.";
        await model.Back();
        Assert.Equal((api.Problem, ""), (model.Problem, model.ListStatus));
    }

    [Fact]
    public void EveryTableHasDefinition()
    {
        foreach (var table in LumpSumViewModel.Tables)
        {
            var definition = TableCatalog.Find(table);
            Assert.NotNull(definition);
            Assert.Equal(definition.Columns.Length, definition.Columns.Select(x => x.Id).Distinct().Count());
            Assert.Equal(definition.Columns.Length, definition.Columns.Select(x => x.Order).Distinct().Count());
        }
    }
}

// Atrapa API ryczałtu: jeden właściciel, styczeń 10 000 zł po 8,5%, luty 5 000 zł po 12%; wpisy użytkownika w pamięci.
internal sealed class LumpSumFakeApi : IVatowiecApiClient
{
    public readonly List<(string Path, int? Id, object Request)> Items = [];
    public LumpSumSaveRequest? Saved;
    public bool Stale;
    public string? Problem;
    public int Reads, Delay; // Delay — odpowiedź serwera po chwili, jak naprawdę
    private readonly List<IncomeTaxPaymentItem> payments = [];
    private readonly List<PrivateRentItem> rents = [];
    private readonly Dictionary<int, LumpSumSaved> versions = [];
    private LumpSumYearItem? choice;
    public TaxRuleSet[]? Rules;
    private readonly List<TaxOwnValueItem> own = [];

    public async Task<LumpSumYearResponse> LumpSumYear(Guid companyId, int year, int? contactId)
    {
        if (Delay > 0) await Task.Delay(Delay);
        Reads++;
        var mode = choice?.Value.Mode ?? AdvancePaymentModes.Monthly;
        var input = new LumpSumInput(year, mode, year * 100 + 1, year * 100 + (mode == AdvancePaymentModes.Quarterly ? 3 : 2),
            [new(year * 100 + 1, [new(8.5m, 10_000)]), new(year * 100 + 2, [new(12m, 5_000)])],
            [.. rents.Select(x => new LumpSumRent(x.Value.ReceivedOn!.Value, x.Value.Amount!.Value, x.Value.RelatedParty))], choice?.Value.JointRent == true,
            [], [], [.. payments.Select(x => new IncomeTaxPaymentAmount(x.Value.Period, x.Value.Amount!.Value))]);
        var rows = Problem is null ? LumpSumCalculator.Calculate(TaxRuleBook.BuiltIn, input).Select(x => new LumpSumPeriodRow(x, "T" + x.Period, versions.GetValueOrDefault(x.Period), false, false)).ToArray() : [];
        return new LumpSumYearResponse(year, [new(7, "Jan Fikcyjny", [])], 7, Problem is null ? mode : null, "RYCZALT-2026-1", "źródło",
            rows, Problem, choice, [], [.. payments], [.. rents])
        { Rules = Rules ?? [TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, year * 100 + 1)!], Years = [2025, 2026, 2027], Own = [.. own], Method = choice?.Value.Method };
    }

    public Task<LumpSumSaved> SaveLumpSum(Guid companyId, LumpSumSaveRequest value)
    {
        if (Stale) throw new ApiException(409, "Dane rozliczenia zmieniły się.") { Code = "lump_sum_stale" };
        Saved = value;
        var row = LumpSumYear(companyId, value.Period / 100, 7).Result.Periods.Single(x => x.Values.Period == value.Period);
        return Task.FromResult(versions[value.Period] = new(1, 1, AdvancePaymentModes.Monthly, "RYCZALT-2026-1", row.Values, "Jan Fikcyjny", DateTimeOffset.UtcNow));
    }

    public Task<LumpSumSaved[]> LumpSumHistory(Guid companyId, int contactId, int period) => Task.FromResult(versions.Values.ToArray());

    public Task SaveLumpSumItem<T>(Guid companyId, string path, int? id, IncomeTaxWriteRequest<T> value) where T : class
    {
        // Jak serwer: wpis z błędem nie jest przyjmowany.
        if (value.Value is LumpSumAdjustmentDraft adjustment && adjustment.Validate() is { Count: > 0 } errors) throw new ArgumentException(errors.First().Value[0]);
        Items.Add((path, id, value));
        switch (value.Value)
        {
            case IncomeTaxPaymentDraft x: payments.RemoveAll(p => p.Id == id); payments.Add(new(id ?? 11, x, "v1")); break;
            case PrivateRentDraft x: rents.RemoveAll(p => p.Id == id); rents.Add(new(id ?? 12, x, "v1")); break;
            case TaxOwnValueDraft x: own.RemoveAll(p => p.Id == id); own.Add(new(id ?? 14, x, "v1")); break;
            case LumpSumYearDraft x: choice = new(id ?? 13, x, "v1"); break;
        }
        return Task.CompletedTask;
    }

    public Task DeleteLumpSumItem(Guid companyId, string path, int id, string rowVersion) => Task.CompletedTask;

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}
