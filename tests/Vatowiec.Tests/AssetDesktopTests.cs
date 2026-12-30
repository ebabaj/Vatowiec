using Vatowiec.Core.Application;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-087 §8: ekran DOKUMENTY → Środki trwałe — lista z filtrem statusu, karta z planem i potwierdzaniem uwag, odpisy miesiąca po kolei,
// zestawienia i zdarzenia. Atrapa API liczy prawdziwym kalkulatorem; bez sieci.
public sealed class AssetDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();

    public AssetDesktopTests() => AssetEditor.PreviewDelay = TimeSpan.Zero;

    private static (AssetsViewModel Model, AssetFakeApi Api, List<string> Messages, List<string> Questions) Create(bool canEdit = true, bool answer = true)
    {
        var (api, messages, questions) = (new AssetFakeApi(), new List<string>(), new List<string>());
        return (new AssetsViewModel(api, Company, canEdit, action => action(), messages.Add)
        {
            Confirm = text => { questions.Add(text); return Task.FromResult(answer); }
        }, api, messages, questions);
    }

    private static AssetRow Row(AssetsViewModel model, string number) => model.Rows.Single(x => (string?)x.Cell("InventoryNumber") == number);

    [Fact]
    public async Task ListFiltersStatusAndEditsDescriptiveCells()
    {
        var (model, api, _, _) = Create();
        await model.Load();
        Assert.Equal((2, "Środki: 2", "Assets"), (model.Rows.Length, model.CountText, model.TableId));
        Assert.Equal(("Wyposażenie", (decimal?)null), ((string?)Row(model, "W1").Cell("Status"), (decimal?)Row(model, "W1").Cell("Net")));
        model.Kind = AssetsViewModel.KindChoices.Single(x => x.Code == AssetStatuses.Equipment);
        Assert.Equal("W1", Assert.Single(model.Rows).Cell("InventoryNumber"));
        model.Kind = AssetsViewModel.KindChoices[1]; // środki trwałe i wartości niematerialne
        Assert.Equal("001", Assert.Single(model.Rows).Cell("InventoryNumber"));
        model.State = AssetsViewModel.StateChoices[1];
        Assert.Empty(model.Rows);
        model.State = AssetsViewModel.StateChoices[0];

        await model.WriteCell(model.Rows[0], "Place", "hala 2");
        Assert.Equal((new AssetFieldRequest("Place", "hala 2", null), "hala 2"), (api.Fields.Single(), (string?)Row(model, "001").Cell("Place")));
        await model.WriteCell(model.Rows[0], "Place", "hala 2"); // bez zmiany — bez zapisu
        await model.WriteCell(model.Rows[0], "InitialValue", "1"); // kwoty zmienia karta
        Assert.Single(api.Fields);

        Assert.Empty(Create(canEdit: false).Model.EditableColumns);
    }

    [Fact]
    public async Task NewCard_PlanRatesWarningsAndSave()
    {
        var (model, api, messages, questions) = Create();
        await model.Load();
        await model.NewCard();
        var card = model.Card!;
        Assert.Equal((true, "Nowa karta", "002"), (card.IsUnsaved, model.Title, card.InventoryNumber));
        card.Name = "Regał";
        card.Symbol = "487 — Zespoły komputerowe"; // z listy podpowiedzi zostaje sam symbol
        Assert.Equal("487", card.Symbol);
        card.EnteredOn = new(2026, 1, 15);
        card.ValueText = "12 000";
        card.CurrentTerms.Method = AssetTermsRow.Methods.Single(x => x.Code == DepreciationMethods.Linear);
        await card.Previewing;
        Assert.Equal((true, "01.2026"), (card.HasRates, card.CurrentTerms.FromPeriod));
        Assert.True(model.IsDirty);
        card.CurrentTerms.Rate = "50";
        await card.Previewing;
        Assert.Contains("wyższa niż w Wykazie", card.ProblemText);

        await card.Save();
        Assert.Contains("wyższa niż w Wykazie", Assert.Single(questions));
        Assert.Equal((2, false, true), (api.Saves.Count, api.Saves[0].AcceptWarnings, api.Saves[1].AcceptWarnings));
        Assert.Equal(api.Saves[0].OperationId, api.Saves[1].OperationId); // ta sama operacja — bez drugiej karty
        Assert.Equal(("Zapisano kartę 002.", false, false), (messages[^1], card.IsUnsaved, model.IsDirty));
        card.Open(AssetEditor.Plan);
        Assert.Equal((24, "AssetPlan", 500m), (card.Rows.Length, model.TableId, (decimal?)card.Rows[0].Cell("Amount")));
        Assert.Equal(new DateOnly(2026, 2, 1), card.Rows[0].Cell("Period"));
        await model.CloseCard();
        Assert.Equal((true, "002"), (model.IsList, (string?)model.Current!.Cell("InventoryNumber")));
    }

    [Fact]
    public async Task Card_RefusedWarningsDoNotSave_AndUnreadableNumberIsReported()
    {
        var (model, api, messages, _) = Create(answer: false);
        await model.Load();
        model.Current = Row(model, "001");
        await model.OpenCard();
        var card = model.Card!;
        card.CurrentTerms.Rate = "90";
        await card.Save();
        Assert.Equal((1, "Nie zapisano — uwagi są pod kartą.", true), (api.Saves.Count, messages[^1], card.IsDirty));
        card.CurrentTerms.Rate = "dużo";
        await card.Previewing;
        Assert.Contains("Stawka", card.ProblemText);
        await Assert.ThrowsAnyAsync<ArgumentException>(card.Save);
        Assert.Single(api.Saves);
    }

    [Fact]
    public async Task EquipmentHasNoDepreciation_AndEventsOnlyEnd()
    {
        var (model, api, _, _) = Create();
        await model.Load();
        model.Current = Row(model, "W1");
        await model.OpenCard();
        var card = model.Card!;
        Assert.False(card.IsDepreciated);
        Assert.Equal([AssetEditor.Main, AssetEditor.Items, AssetEditor.Events], card.VisibleTabs.Select(x => x.Code));
        Assert.All(card.EventChoices, x => Assert.True(AssetEventKinds.IsEnd(x.Code)));
        card.StartEvent();
        card.NewEventKind = card.EventChoices.Single(x => x.Code == AssetEventKinds.Liquidation);
        card.NewEventDate = new(2026, 5, 4);
        await card.AddEvent();
        Assert.Equal((AssetEventKinds.Liquidation, true, false), (api.Cards.Single(x => x.Data.InventoryNumber == "W1").Events.Single().Event.Kind, card.IsEnded, card.CanAddEvent));
        // Zmiana statusu na środek trwały odsłania amortyzację tej samej karty.
        card.Status = AssetEditor.Statuses.Single(x => x.Code == AssetStatuses.FixedAsset);
        Assert.Contains(card.VisibleTabs, x => x.Code == AssetEditor.Plan);
    }

    [Fact]
    public async Task Proposal_ApprovesMissingMonthsInOrder_ThenShowsStatements()
    {
        var (model, api, messages, _) = Create();
        await model.Load();
        await model.OpenProposal();
        var first = api.FirstMissing;
        Assert.Equal((true, ClosedPeriodAreas.Month(first), 1), (model.IsProposal, model.Month, model.Rows.Length));
        Assert.Equal((true, "PK — Polecenie księgowania", "AMORTYZACJA — Amortyzacja"), (model.InLedger, model.DocumentKind!.Label, model.Category!.Label));
        Assert.Single(model.DocumentKinds); // faktura nie jest dokumentem wewnętrznym
        await model.Approve();
        Assert.Equal((first, 3, 4), (api.Approvals.Single().Period, api.Approvals.Single().DocumentKindId!.Value, api.Approvals.Single().CategoryId!.Value));
        Assert.Contains("Zatwierdzono odpisy za", messages[^1]);
        Assert.Equal(ClosedPeriodAreas.Month(TablePeriods.Shift(first, 1)), model.Month); // od razu następny zaległy miesiąc

        while (model.IsProposal) await model.Approve();
        Assert.Equal((true, api.Statements.Count), (model.IsStatements, model.Rows.Length));
        await model.Enter();
        Assert.Equal((true, "AssetStatementRows", 1), (model.IsStatementRows, model.TableId, model.Rows.Length));
        await model.Back();
        Assert.Equal(api.Statements[^1].Number, model.Current!.Cell("Number"));
        await model.Withdraw();
        Assert.Contains("Wycofano zestawienie", messages[^1]);
        await model.Back();
        Assert.True(model.IsList);
    }

    [Fact]
    public async Task LockedCard_AllowsOnlyNewTermsAndEvents()
    {
        var (model, api, messages, _) = Create();
        await model.Load();
        await model.OpenProposal();
        await model.Approve();
        await model.Back();
        model.Current = Row(model, "001");
        await model.OpenCard();
        var card = model.Card!;
        Assert.Equal((true, false, false), (card.IsLocked, card.CanEditValue, card.CanDelete));
        card.Open(AssetEditor.Items);
        Assert.Empty(card.EditableColumns);
        card.Open(AssetEditor.Terms);
        Assert.False(card.CanRemoveRow);
        card.SetCell(card.Rows[0], "Rate", "10");
        Assert.Contains("zatwierdzone odpisy", messages[^1]);
        card.AddRow();
        Assert.Equal(2, card.Rows.Length);
        Assert.StartsWith("01.", (string)card.Rows[1].Cell("FromPeriod")!); // nowa stawka od stycznia
        await model.WriteCell(card.Rows[1], "Rate", "10");
        Assert.Equal(10m, card.Rows[1].Cell("Rate"));
        await card.Save();
        Assert.Equal(2, api.Cards.Single(x => x.Data.InventoryNumber == "001").Data.Terms!.Length);
    }

    [Fact]
    public async Task PrintYear_AcceptsOnlyYears()
    {
        var (model, _, _, _) = Create();
        await model.Load();
        Assert.Equal(DateTime.Today.Year, model.PrintYear);
        model.PrintYearText = "20";
        Assert.Null(model.PrintYear);
        model.PrintYearText = "2025";
        Assert.Equal(2025, model.PrintYear);
    }
}

// Atrapa API środków: jeden środek trwały (24 000 zł, 20%, od trzech miesięcy) i jedno wyposażenie; plan liczy AssetCard.
internal sealed class AssetFakeApi : IVatowiecApiClient
{
    public readonly OwnFieldFake Own = new();
    public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => Own.Read(place, recordId);
    public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => Own.Save(place, recordId, value);
    public sealed record Card(int Id, AssetData Data, AssetEventItem[] Events, AssetWriteOffItem[] WriteOffs, int Version = 1);

    private static readonly AssetContext Context = new(TaxRuleBook.BuiltIn, _ => IncomeTaxForms.Linear, (_, _) => 0);
    private static readonly DateOnly Entry = DateOnly.FromDateTime(DateTime.Today).AddMonths(-3);
    public readonly List<Card> Cards =
    [
        new(1, new("001", "Regał", Symbol: "800", AcquiredOn: Entry, AcceptedOn: Entry, EnteredOn: Entry, AcquisitionKind: AssetAcquisitions.Invoice, DocumentNumber: "FV 1",
            Items: [new("Cena", 24_000)], Terms: [new(TablePeriods.Of(Entry), DepreciationMethods.Linear, 20)]), [], []),
        new(2, new("W1", "Fotel", AssetStatuses.Equipment, AcquiredOn: new(2026, 1, 5), Items: [new("Cena", 900)]), [], [])
    ];
    public readonly List<AssetWriteRequest> Saves = [];
    public readonly List<AssetFieldRequest> Fields = [];
    public readonly List<AssetStatementRequest> Approvals = [];
    public readonly List<AssetStatementItem> Statements = [];
    public int FirstMissing => Cards.Select(x => Plan(x).Rows.FirstOrDefault(r => !r.Booked)?.Period).OfType<int>().Min();

    private static AssetPlan Plan(Card x) => AssetCard.Plan(x.Data, AssetCard.Active(x.Events), [.. x.WriteOffs.Select(w => new DepreciationBooked(w.Period, w.Kind, w.Amount, w.Cost))], Context);
    private static AssetDetails Details(Card x)
    {
        var plan = Plan(x);
        var (warnings, info) = AssetCard.Check(x.Data, AssetCard.Active(x.Events), Context);
        return new(x.Id, x.Data, plan, warnings, info, x.Events, x.WriteOffs, x.WriteOffs.Length > 0, AssetCard.State(AssetCard.Active(x.Events), plan), "v" + x.Version);
    }
    private static AssetListItem Item(Card x)
    {
        var (d, plan, active) = (x.Data, Plan(x), AssetCard.Active(x.Events));
        return new(x.Id, d.InventoryNumber!, d.Name!, d.Status, d.Symbol, d.AcquiredOn, d.AcceptedOn, d.EnteredOn, d.Terms?.FirstOrDefault()?.Method, d.Terms?.FirstOrDefault()?.YearlyRate, d.InitialValue,
            AssetCard.Value(d, active, 999_912), x.WriteOffs.Sum(w => w.Amount), x.WriteOffs.Sum(w => w.Cost), plan.Monthly, plan.Rows.FirstOrDefault(r => !r.Booked)?.Period, plan.LastPeriod,
            AssetCard.State(active, plan), d.Place, d.Person, d.DocumentNumber, d.DocumentId, AssetCard.End(active)?.Kind, AssetCard.End(active)?.Date, null, d.Notes, "v" + x.Version);
    }
    private Card Change(int id, Func<Card, Card> change)
    {
        var index = Cards.FindIndex(x => x.Id == id);
        return Cards[index] = change(Cards[index]) with { Version = Cards[index].Version + 1 };
    }

    public Task<AssetListItem[]> Assets(Guid companyId) => Task.FromResult(Cards.Select(Item).ToArray());
    public Task<AssetDetails> Asset(Guid companyId, int id) => Task.FromResult(Details(Cards.Single(x => x.Id == id)));
    public Task<AssetDraft> NewAsset(Guid companyId, int? documentId = null, int? lineId = null) => Task.FromResult(new AssetDraft(new("002", null), []));
    public Task<AssetPreview> PreviewAsset(Guid companyId, AssetPreviewRequest value)
    {
        var (data, errors) = (value.Data!, value.Data!.Validate());
        var rates = FixedAssetClasses.Rates(TaxRuleBook.BuiltIn.For(AssetRules.Form, data.EntryPeriod ?? 202601), data.Symbol);
        if (errors.Keys.Any(x => x is not ("InventoryNumber" or "Name"))) return Task.FromResult(new AssetPreview(new([], [], []), [], [], rates, 0, errors));
        var current = Cards.FirstOrDefault(x => x.Id == value.Id);
        var details = Details(new(0, data, current?.Events ?? [], current?.WriteOffs ?? []));
        return Task.FromResult(new AssetPreview(details.Plan, details.Warnings, details.Info, rates, data.InitialValue, errors));
    }
    public Task<AssetDetails> SaveAsset(Guid companyId, int? id, AssetWriteRequest value)
    {
        Saves.Add(value);
        if (value.Data!.Validate() is { Count: > 0 } errors) throw new ApiException(400, errors.First().Value[0]);
        if (!value.AcceptWarnings && AssetCard.Check(value.Data, [], Context).Warnings is { Length: > 0 } warnings)
            throw new ApiException(409, "Sprawdź uwagi.") { Code = "asset_warnings", Errors = new() { ["Warnings"] = warnings } };
        if (id is { } existing) return Task.FromResult(Details(Change(existing, x => x with { Data = value.Data })));
        Cards.Add(new(Cards.Count + 1, value.Data, [], []));
        return Task.FromResult(Details(Cards[^1]));
    }
    public Task<AssetListItem> SaveAssetField(Guid companyId, int id, AssetFieldRequest value)
    {
        Fields.Add(value);
        return Task.FromResult(Item(Change(id, x => x with { Data = x.Data with { Place = value.Value } })));
    }
    public Task<AssetDetails> AddAssetEvent(Guid companyId, int id, AssetEventRequest value)
    {
        if (value.Event!.Validate() is { Count: > 0 } errors) throw new ApiException(400, errors.First().Value[0]);
        return Task.FromResult(Details(Change(id, x => x with { Events = [.. x.Events, new(x.Events.Length + 1, value.Event, null, null, "Jan Fikcyjny", DateTimeOffset.UtcNow)] })));
    }
    public Task<AssetProposal> AssetProposal(Guid companyId, int period) => Task.FromResult(new AssetProposal(period,
        [.. Cards.SelectMany(x => Plan(x).Rows.Where(r => !r.Booked && r.Period == period).Select(r => new AssetProposalRow(x.Id, x.Data.InventoryNumber!, x.Data.Name!, r.Kind, r.Amount, r.Cost)))],
        true, [], [], "T" + period, $"AM/{period % 100:00}/{period / 100}", 3, 4));
    public async Task<AssetStatementItem> ApproveAssetStatement(Guid companyId, AssetStatementRequest value)
    {
        Approvals.Add(value);
        var p = await AssetProposal(companyId, value.Period);
        var id = Statements.Count + 1;
        foreach (var row in p.Rows) Change(row.AssetId, x => x with { WriteOffs = [.. x.WriteOffs, new(id * 10 + x.WriteOffs.Length, p.Period, row.Kind, row.Amount, row.Cost, id, p.Number, null)] });
        var saved = new AssetStatementItem(id, p.Period, AssetStatementKinds.Monthly, p.Number!, true, p.Amount, p.Cost, null, null, "Jan Fikcyjny", DateTimeOffset.UtcNow, "v1",
            [.. p.Rows.Select(x => new AssetStatementRow(x.AssetId, x.InventoryNumber, x.Name, p.Period, x.Kind, x.Amount, x.Cost))]);
        Statements.Add(saved);
        return saved;
    }
    public Task<AssetStatementItem[]> AssetStatements(Guid companyId, int? year = null) => Task.FromResult(Statements.AsEnumerable().Reverse().ToArray());
    public Task WithdrawAssetStatement(Guid companyId, int id, string rowVersion)
    {
        Statements.RemoveAll(x => x.Id == id);
        for (var i = 0; i < Cards.Count; i++) Cards[i] = Cards[i] with { WriteOffs = [.. Cards[i].WriteOffs.Where(w => w.StatementId != id)] };
        return Task.CompletedTask;
    }
    public Task<DocumentLookups> DocumentLookups(Guid companyId) => Task.FromResult(new DocumentLookups(
        [new(1, "FZ", "Faktura zakupu", "Purchase", null, null, null, true), new(3, "PK", "Polecenie księgowania", "Internal", null, null, null, true)],
        [], [], [], [], [], [], [], [], [new(4, "AMORTYZACJA", "Amortyzacja", true)], [], [], []));

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}
