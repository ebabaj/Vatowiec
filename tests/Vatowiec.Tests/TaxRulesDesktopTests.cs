using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Vatowiec.Core.Application;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-086 §5: ekran Ustawienia instalacji → Reguły podatkowe — lista, szkic z reguł programu, edycja komórek i wierszy, uwagi, zatwierdzenie,
// próbne przeliczenie. Atrapa API trzyma zestawy w pamięci i sprawdza je tym samym walidatorem i kalkulatorem co serwer.
public sealed class TaxRulesDesktopTests
{
    private static readonly Guid Company = Guid.Parse("10000000-0000-4000-8000-000000000001");

    private static (TaxRulesViewModel Model, TaxRulesFakeApi Api, List<string> Messages) Screen()
    {
        var (api, messages) = (new TaxRulesFakeApi(), new List<string>());
        var model = new TaxRulesViewModel(api, async action =>
        {
            try { await action(); }
            catch (Exception error) when (error is ApiException or ArgumentException) { messages.Add(error.Message); }
        }, messages.Add, [new(Company, "Firma A", ["ViewDocuments"]), new(Guid.NewGuid(), "Firma bez dokumentów", ["ViewProfile"])]);
        return (model, api, messages);
    }

    private static object? Cell(TaxRulesViewModel model, int row, string column) => model.Rows[row].Cell(column);
    private static void Section(TaxRulesViewModel model, string code) => model.SelectedSection = TaxRulesViewModel.Sections.Single(x => x.Code == code);

    [Fact]
    public async Task BuiltInSet_IsReadOnlyAndCopiesToNextYear()
    {
        var (model, api, _) = Screen();
        await model.Load();
        Assert.Equal(("TaxRuleSets", TaxRuleDefaults.All.Length, true, false), (model.TableId, model.Rows.Length, model.IsList, model.CanDelete));
        Assert.Equal("program, obowiązuje", Cell(model, 0, "State"));

        model.Current = model.Rows.Single(x => ((TaxRuleSetSummary)x.Item).Version == "RYC-2027-1");
        await model.Open();
        Assert.Equal(("TaxRuleSet", false, false), (model.TableId, model.IsDraft, model.CanTry));
        Assert.Empty(model.EditableColumns);
        Assert.Contains("tylko do odczytu", model.StateText);
        Section(model, TaxRuleSections.Steps);
        Assert.Contains(model.Rows, x => (string?)x.Cell("Name") == "Składka zdrowotna" && (string?)x.Cell("Scope") == "z działalności");
        Assert.Contains("przychod_najem", model.HelpText);

        await model.Copy(true);
        Assert.Equal((true, TaxRuleSections.Set, "2028"), (model.IsDraft, model.Section, model.TrialYear));
        Assert.Equal(("01.2028", "12.2028"), (Cell(model, 1, "Value"), Cell(model, 2, "Value")));
        Assert.True(model.CanApprove);

        // Powrót wskazuje zestaw, z którego się wróciło.
        await model.Back();
        Assert.Equal(api.Own.Keys.Single(), ((TaxRuleSetSummary)model.Current!.Item).Id);
        Assert.True(model.CanDelete);
    }

    [Fact]
    public async Task Draft_CellsRowsProblemsApprovalAndStaleVersion()
    {
        var (model, api, messages) = Screen();
        await model.Load();
        model.Current = model.Rows.Single(x => ((TaxRuleSetSummary)x.Item).Version == "RYC-2027-1");
        await model.Copy(true);
        messages.Clear();

        // Pole zestawu z listą wyboru i miesiącem; błędny miesiąc zostaje w komórce z komunikatem.
        Assert.Equal(CellEditorKinds.Choice, model.CellEditor(model.Rows[0], new("Value", "Wartość", "Text", 1))!.Kind);
        await model.WriteCell(model.Rows[4], "Value", "Fikcyjna ustawa");
        Assert.Equal("Fikcyjna ustawa", model.Details!.Set.Source);
        await model.WriteCell(model.Rows[2], "Value", "grudzień");
        Assert.Contains("01.2028", Assert.Single(messages));
        Assert.Single(model.CellStates);
        Assert.Equal(202812, model.Details.Set.ToPeriod);

        // Nowa własna dana i krok, który jej używa: uwaga przy wierszu, dopóki nazwa nie jest znana.
        Section(model, TaxRuleSections.Steps);
        var steps = model.Rows.Length;
        await model.AddRow();
        Assert.Equal((steps + 1, steps), (model.Rows.Length, model.Current!.Index));
        await model.WriteCell(model.Rows[^1], "Formula", "ulga_rodzinna");
        Assert.Contains("ulga_rodzinna", (string)Cell(model, steps, "Problem")!);
        Assert.Contains($"wiersz {steps + 1}", model.ProblemsText);
        Assert.False(model.CanApprove);
        await model.WriteCell(model.Rows[^1], "Place", "od podatku");
        Assert.Equal(TaxRulePlaces.Tax, model.Details.Set.Steps[^1].Place);
        Section(model, TaxRuleSections.OwnData);
        await model.AddRow();
        await model.WriteCell(model.Rows[0], "Name", "Ulga_Rodzinna");
        await model.WriteCell(model.Rows[0], "Description", "Ulga rodzinna na rok");
        Assert.Equal("", model.ProblemsText);

        // Kolejność kroków i usunięcie wiersza.
        Section(model, TaxRuleSections.Steps);
        model.Current = model.Rows[^1];
        Assert.False(model.CanMoveDown);
        await model.Move(-1);
        Assert.Equal((steps - 1, "Nowy krok"), (model.Current!.Index, model.Details.Set.Steps[steps - 1].Name));
        await model.DeleteRow();
        Assert.Equal(steps, model.Details.Set.Steps.Length);
        Assert.DoesNotContain(model.Details.Set.Steps, x => x.Name == "Nowy krok");

        // Stawka i przykład: wynik przykładu liczy serwer; zły wstrzymuje zatwierdzenie.
        Section(model, TaxRuleSections.Examples);
        await model.AddRow();
        await model.WriteCell(model.Rows[^1], "Data", "przychod_12 = 10 000; ulga_rodzinna = 0");
        Assert.Equal((1_200m, "Wychodzi inny podatek."), (Cell(model, model.Rows.Length - 1, "Result"), Cell(model, model.Rows.Length - 1, "Problem")));
        Assert.False(model.CanApprove);
        await model.WriteCell(model.Rows[^1], "Tax", "1 200,00");
        Assert.Null(Cell(model, model.Rows.Length - 1, "Problem"));

        // Ktoś zmienił szkic na innym stanowisku: komunikat i świeża treść, bez nadpisania.
        var id = model.Details.Summary.Id!.Value;
        api.ChangeElsewhere(id, x => x with { Notes = "zmiana z innego stanowiska" });
        messages.Clear();
        await model.WriteCell(model.Rows[^1], "Name", "Mój przykład");
        Assert.Contains("Ktoś zmienił", Assert.Single(messages));
        Assert.Equal("zmiana z innego stanowiska", model.Details.Set.Notes);
    }

    [Fact]
    public async Task Approve_ReplaceTrialAndDelete()
    {
        var (model, api, messages) = Screen();
        await model.Load();
        model.Current = model.Rows.Single(x => ((TaxRuleSetSummary)x.Item).Version == "RYC-2027-1");
        await model.Copy(false);
        await model.Approve();
        Assert.Equal((false, true), (model.IsDraft, model.IsOwn));
        Assert.Contains("obowiązuje dla okresów", messages[^1]);
        Assert.Empty(model.EditableColumns);

        Assert.Equal(["Firma A"], model.Companies.Select(x => x.Label));
        Section(model, TaxRulesViewModel.Trial);
        Assert.Empty(model.Rows);
        await model.Try();
        Assert.Equal((Company, 2027), (api.Tried!.CompanyId, api.Tried.Year));
        Assert.Equal((100m, "TaxRuleTrial"), (Cell(model, 0, "Difference"), model.TableId));
        model.TrialYear = "x";
        await model.Try();
        Assert.Contains("Wpisz rok", messages[^1]);

        await model.Back();
        Assert.Contains(model.Rows, x => (string?)x.Cell("State") == "program, zastąpiony własnym");
        Assert.Contains("wrócą reguły programu", model.DeleteQuestion);
        await model.Delete();
        Assert.Empty(api.Own);
        Assert.Equal(TaxRuleDefaults.All.Length, model.Rows.Length);
    }
}

internal sealed class TaxRulesFakeApi : IVatowiecApiClient
{
    public readonly Dictionary<int, TaxRuleSetDetails> Own = [];
    public TaxRuleTrialRequest? Tried;
    private int version, next = 1;

    private static TaxRuleSetSummary Summary(int? id, TaxRuleSet x, string status, bool replaced = false) => new(id, x.Form, x.FromPeriod, x.ToPeriod, x.Name, x.Version, x.Source, status, replaced);

    private TaxRuleSetDetails Store(int id, TaxRuleSet set, string status)
    {
        set = set with { Version = "WLASNE-" + id };
        var problems = TaxRuleValidator.Validate(set);
        return Own[id] = new(Summary(id, set, status), set, problems,
            problems.Length == 0 ? TaxRuleExamples.Run(set) : [.. set.Examples.Select(_ => new TaxRuleExampleResult(null, "Najpierw popraw uwagi do zestawu."))], $"{++version}");
    }

    public void ChangeElsewhere(int id, Func<TaxRuleSet, TaxRuleSet> change) => Store(id, change(Own[id].Set), Own[id].Summary.Status);

    public Task<TaxRuleSetSummary[]> TaxRuleSets() => Task.FromResult<TaxRuleSetSummary[]>([.. Own.Values.Select(x => x.Summary), .. TaxRuleDefaults.All.Select(x =>
        Summary(null, x, TaxRuleStatuses.BuiltIn, Own.Values.Any(o => o.Summary.Status == TaxRuleStatuses.Approved && o.Set.Form == x.Form && o.Set.FromPeriod == x.FromPeriod)))]);
    public Task<TaxRuleSetDetails> TaxRuleSet(int id) => Task.FromResult(Own[id]);
    public Task<TaxRuleSetDetails> BuiltInTaxRuleSet(string form, string version)
    {
        var set = TaxRuleDefaults.All.Single(x => x.Form == form && x.Version == version);
        return Task.FromResult(new TaxRuleSetDetails(Summary(null, set, TaxRuleStatuses.BuiltIn), set, [], TaxRuleExamples.Run(set)));
    }
    public Task<TaxRuleSetDetails> CopyTaxRuleSet(TaxRuleCopyRequest value)
    {
        var set = value.SourceId is { } id ? Own[id].Set : TaxRuleDefaults.All.Single(x => x.Form == value.Form && x.Version == value.Version);
        if (value.NextYear) set = set with { FromPeriod = set.FromPeriod + 100, ToPeriod = set.ToPeriod + 100 };
        return Task.FromResult(Store(next++, set, TaxRuleStatuses.Draft));
    }
    public Task<TaxRuleSetDetails> SaveTaxRuleSet(int id, TaxRuleWriteRequest value) => value.RowVersion != Own[id].RowVersion
        ? throw new ApiException(409, "Ktoś zmienił ten zestaw reguł. Odśwież go i ponów zmianę.") { Code = "tax_rules_stale" } : Task.FromResult(Store(id, value.Set!, TaxRuleStatuses.Draft));
    public Task<TaxRuleSetDetails> ApproveTaxRuleSet(int id, TaxRuleVersionRequest value) => Task.FromResult(Store(id, Own[id].Set, TaxRuleStatuses.Approved));
    public Task DeleteTaxRuleSet(int id, string rowVersion)
    {
        Assert.Equal(Own[id].RowVersion, rowVersion);
        Own.Remove(id);
        return Task.CompletedTask;
    }
    public Task<TaxRuleTrialResponse> TryTaxRuleSet(int id, TaxRuleTrialRequest value)
    {
        Tried = value;
        return Task.FromResult(new TaxRuleTrialResponse(value.Year, [new("Jan Fikcyjny", value.Year * 100 + 1, 900, 900, 1_000, 1_000, null)], null));
    }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}

// Ekran w prawdziwym oknie: układ tabeli zmienia się z częścią zestawu, komórka zapisuje się przez okno (VATOWIEC_REAL_UI=1, osobny przebieg).
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task TaxRules_ListDraftSectionsAndCell_InRealWindow()
    {
        var api = new FakeApi { InstallationAdmin = true };
        return InRealWindow(api, "installation-admin", async (window, model) =>
        {
            await model.OpenGusSettings();
            await Shown<Button>(window, "OpenTaxRules");
            InstallationSecurityUiTests.Click(window, "OpenTaxRules");
            var rows = await Shown<ListBox>(window, "TaxRuleRows");
            await InstallationSecurityUiTests.Until(() => rows.ItemCount == TaxRuleDefaults.All.Length);
            Snapshot(window, "reguly-lista");
            var screen = model.TaxRules!;
            screen.Current = screen.Rows.Single(x => ((TaxRuleSetSummary)x.Item).Version == "RYC-2027-1");
            InstallationSecurityUiTests.Click(window, "TaxRulesNextYear");
            await InstallationSecurityUiTests.Until(() => screen.IsDraft && rows.ItemCount == 8);
            Snapshot(window, "reguly-zestaw");
            var sections = InstallationSecurityUiTests.Find<TabStrip>(window, "TaxRulesSections");
            sections.SelectedIndex = 3;
            await InstallationSecurityUiTests.Until(() => screen.Section == TaxRuleSections.Steps && rows.ItemCount == screen.Details!.Set.Steps.Length);
            Assert.Contains(model.TaxRuleTableColumns, x => x.Id == "Condition");
            InstallationSecurityUiTests.Click(window, "TaxRulesAddRow");
            await InstallationSecurityUiTests.Until(() => rows.ItemCount == screen.Details!.Set.Steps.Length && screen.Current?.Index == rows.ItemCount - 1);
            InstallationSecurityUiTests.Click(window, "TaxRulesHelp");
            Snapshot(window, "reguly-kroki");
            sections.SelectedIndex = 1;
            await InstallationSecurityUiTests.Until(() => screen.Section == TaxRuleSections.Parameters);
            Snapshot(window, "reguly-parametry");
            InstallationSecurityUiTests.Click(window, "TaxRulesBack");
            await InstallationSecurityUiTests.Until(() => screen.IsList && rows.ItemCount == TaxRuleDefaults.All.Length + 1);
            InstallationSecurityUiTests.Click(window, "TaxRulesClose");
            await InstallationSecurityUiTests.Until(() => model.IsGusSettings && model.TaxRules == null);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly TaxRulesFakeApi TaxRules = new();
        public Task<TaxRuleSetSummary[]> TaxRuleSets() => TaxRules.TaxRuleSets();
        public Task<TaxRuleSetDetails> TaxRuleSet(int id) => TaxRules.TaxRuleSet(id);
        public Task<TaxRuleSetDetails> BuiltInTaxRuleSet(string form, string version) => TaxRules.BuiltInTaxRuleSet(form, version);
        public Task<TaxRuleSetDetails> CopyTaxRuleSet(TaxRuleCopyRequest value) => TaxRules.CopyTaxRuleSet(value);
        public Task<TaxRuleSetDetails> SaveTaxRuleSet(int id, TaxRuleWriteRequest value) => TaxRules.SaveTaxRuleSet(id, value);
    }
}
