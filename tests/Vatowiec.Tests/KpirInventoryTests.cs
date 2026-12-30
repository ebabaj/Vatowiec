using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-082 §8: spis z natury — reguły kontraktu (wartość pozycji, walidacja, braki, spis na początek i koniec roku,
// wskaźnik kosztów ubocznych), arkusz do wydruku i ekran (lista, nowy spis, pozycje w komórkach, zapis, usunięcie).
// Atrapa API, bez sieci; dane fikcyjne.
public sealed class KpirInventoryTests
{
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public void ValueTotalsAndValidation()
    {
        var item = new KpirInventoryItemDraft(KpirInventoryKinds.Materials, "Blacha", "kg", 12.5m, 7.99m);
        Assert.Equal(99.88m, item.Value);
        Assert.Null((item with { IsForeign = true }).Value);
        Assert.Null((item with { UnitPrice = null }).Value);
        var draft = new KpirInventoryDraft(new DateOnly(2026, 12, 31), KpirInventoryReasons.YearEnd, "Firma Fikcyjna", Reduction22p: 9.88m,
            Items: [item, new(KpirInventoryKinds.TradeGoods, "Śruba", "szt.", 100m, 0.1m)]);
        Assert.Equal((109.88m, 9.88m, 100m), (draft.ItemsValue, draft.Reductions, draft.Total));
        Assert.Empty(draft.Validate());
        Assert.Empty(draft.Gaps());

        Assert.Contains("Date", (draft with { Date = new DateOnly(2026, 12, 30) }).Validate().Keys);
        Assert.Contains("Date", (draft with { Reason = KpirInventoryReasons.YearStart }).Validate().Keys);
        Assert.Empty((draft with { Date = new DateOnly(2027, 1, 1), Reason = KpirInventoryReasons.YearStart }).Validate());
        Assert.Empty((draft with { Date = new DateOnly(2026, 6, 15), Reason = KpirInventoryReasons.Liquidation }).Validate());
        Assert.Contains("Reason", (draft with { Reason = "Inny" }).Validate().Keys);
        Assert.Contains("Date", (draft with { Date = null }).Validate().Keys);
        Assert.Contains("Reduction22p", (draft with { Reduction22p = -1m }).Validate().Keys);
        Assert.Contains("Reduction22p", (draft with { Reduction22p = 0.001m }).Validate().Keys);
        // Pomniejszenie o koszty nieuregulowane — tylko w spisach od 2026 r. (§22 ust. 5 pkt 2 rozporządzenia 2025).
        Assert.Empty((draft with { ReductionUnpaid = 5m }).Validate());
        Assert.Contains("ReductionUnpaid", (draft with { Date = new DateOnly(2025, 12, 31), ReductionUnpaid = 5m }).Validate().Keys);
        Assert.Contains("Items[0].Kind", (draft with { Items = [item with { Kind = null }] }).Validate().Keys);
        Assert.Contains("Items[0].Name", (draft with { Items = [item with { Name = " " }] }).Validate().Keys);
        Assert.Contains("Items[0].Quantity", (draft with { Items = [item with { Quantity = 1.00001m }] }).Validate().Keys);
        Assert.Contains("Items[0].UnitPrice", (draft with { Items = [item with { UnitPrice = 1.001m }] }).Validate().Keys);
        Assert.Contains("Items[0].UnitPrice", (draft with { Items = [item with { IsForeign = true }] }).Validate().Keys);
        Assert.Empty((draft with { Items = [item with { IsForeign = true, UnitPrice = null, ForeignOwner = "Klient" }] }).Validate());

        var gaps = new KpirInventoryDraft(new DateOnly(2026, 12, 31), KpirInventoryReasons.YearEnd, Items:
            [new(Name: "a"), new(Name: "b", Unit: "szt.", Quantity: 1m, IsForeign: true)]).Gaps();
        Assert.Equal(["brak imienia i nazwiska właściciela (firmy)", "pozycje bez jednostki miary: 1", "pozycje bez ilości: 1",
            "pozycje bez ceny: 1", "towary obce bez właściciela: 2"], gaps);
        Assert.Contains("spis nie ma pozycji", new KpirInventoryDraft(null, null).Gaps());
    }

    [Fact]
    public void OpeningClosingRateAndRegulation()
    {
        KpirInventorySummary S(int id, DateOnly date, string reason, decimal total) => new(id, date, reason, null, 1, total, 0, total, null, "AA==");
        var list = new[]
        {
            S(1, new(2025, 12, 31), KpirInventoryReasons.YearEnd, 100m),
            S(2, new(2026, 6, 30), KpirInventoryReasons.PartnerChange, 150m),
            S(3, new(2026, 12, 31), KpirInventoryReasons.YearEnd, 200m)
        };
        Assert.Equal(1, KpirInventoryRules.Opening(2026, list)!.Id);
        Assert.Equal(3, KpirInventoryRules.Closing(2026, list)!.Id);
        Assert.Equal(3, KpirInventoryRules.Opening(2027, list)!.Id);
        Assert.Null(KpirInventoryRules.Closing(2027, list));
        // Spis na 1 stycznia ma pierwszeństwo przed spisem na 31 grudnia roku poprzedniego.
        Assert.Equal(4, KpirInventoryRules.Opening(2026, [.. list, S(4, new(2026, 1, 1), KpirInventoryReasons.YearStart, 90m)])!.Id);

        Assert.Equal(2.5m, KpirInventoryRules.Rate(1000m, 25m));
        Assert.Equal(33.33m, KpirInventoryRules.Rate(300m, 100m));
        Assert.Null(KpirInventoryRules.Rate(0m, 10m));
        Assert.Contains("2025 poz. 1299", KpirInventoryRules.Regulation(new DateOnly(2026, 1, 1)));
        Assert.Contains("2019 poz. 2544", KpirInventoryRules.Regulation(new DateOnly(2025, 12, 31)));
        Assert.Equal(("TradeGoods", "Materials"), (KpirInventoryKinds.Code("towary handlowe"), KpirInventoryKinds.Code("materials")));
        Assert.Null(KpirInventoryKinds.Code("coś"));
    }

    // ADR-083: arkusz tworzy serwer z domyślnego szablonu instalacji (Liquid).
    private static Task<string> Sheet(KpirInventoryDraft draft, string companyName) => PrintEngine.Render(
        PrintKinds.Find(PrintKindCodes.KpirInventory)!.DefaultTemplate,
        KpirInventoryPrintModel.Build(draft, new PrintCompany(companyName, null, null), new DateTimeOffset(2026, 12, 14, 10, 0, 0, TimeSpan.Zero)),
        CancellationToken.None);

    [Fact]
    public async Task PrintSheetHasClauseSignaturesAndEscapedText()
    {
        var draft = new KpirInventoryDraft(new DateOnly(2026, 12, 31), KpirInventoryReasons.YearEnd, "Firma <Fikcyjna>", "Jan Fikcyjny", Reduction22p: 10m, Items:
        [
            new(KpirInventoryKinds.TradeGoods, "Śruba M6", "szt.", 1500m, 0.35m, 0.40m),
            new(KpirInventoryKinds.TradeGoods, "Maszyna klienta", "szt.", 1m, IsForeign: true, ForeignOwner: "Klient Fikcyjny")
        ]);
        var html = await Sheet(draft, "Firma z listy");
        Assert.Contains("Firma &lt;Fikcyjna&gt;", html);
        Assert.Contains("31.12.2026", html);
        Assert.Contains("Spis zakończono na pozycji 2.", html);
        Assert.Contains("525,00", html);
        Assert.Contains("515,00", html);
        Assert.Contains("towar obcy — własność: Klient Fikcyjny", html);
        Assert.Contains("cena zakupu (koszt wytworzenia): 0,40", html);
        Assert.Contains("Pomniejszenie (art. 22p", html);
        Assert.DoesNotContain("osób uczestniczących", html);
        Assert.Contains("2025 poz. 1299", html);
        var old = await Sheet(draft with { Date = new DateOnly(2025, 12, 31), OwnerName = null }, "Firma z listy");
        Assert.Contains("osób uczestniczących", old);
        Assert.Contains("Firma z listy", old);
    }

    [Fact]
    public async Task ListNewEditSaveAndDelete()
    {
        var api = new FakeApi();
        var messages = new List<string>();
        var model = new KpirViewModel(api, Company, true, action => action(), messages.Add, today: new DateOnly(2026, 12, 14));
        await model.Load();
        // Księga: suma okresu z linią spisów roku (spis na początek roku 2026 = spis z 31.12.2025).
        Assert.StartsWith("Spis z natury 2026: na początek roku", model.TotalsInventory);
        Assert.Contains("na koniec roku brak", model.TotalsInventory);

        model.View = KpirViewModel.Views.Single(x => x.Code == "Inventories");
        Assert.True(model.ShowInventories);
        Assert.Equal((null, ""), (model.Totals, model.TotalsInventory));
        Assert.Equal((2026, 2026), api.Years[^1]);
        Assert.Single(model.InventoryRows);
        Assert.Equal("na koniec roku podatkowego", model.InventoryRows[0].Cell("Reason"));
        Assert.Contains("2026: na początek roku", model.InventoryStatus);

        await model.NewInventory();
        Assert.True(model.ShowInventoryEditor);
        var editor = model.Inventory!;
        Assert.True(editor.IsNew);
        Assert.Equal(((DateTime?)new DateTime(2026, 12, 31), "Firma Fikcyjna"), (editor.Date, editor.OwnerName));
        Assert.Equal(new DateOnly(2026, 12, 31), api.PartyDate);
        Assert.Contains("spis nie ma pozycji", editor.GapsText);

        editor.AddItem();
        var first = editor.CurrentItem!;
        editor.SetCell(first, "Name", "Śruba M6");
        editor.SetCell(first, "Unit", "szt.");
        editor.SetCell(first, "Quantity", "1500");
        editor.SetCell(first, "UnitPrice", "0.35");
        editor.AddItem();
        var second = editor.CurrentItem!;
        editor.SetCell(second, "Kind", KpirInventoryKinds.Materials);
        editor.SetCell(second, "Name", "Blacha");
        editor.SetCell(second, "IsForeign", "true");
        Assert.Equal(new[] { 1, 2 }, editor.ItemRows.Select(x => x.Ordinal).ToArray());
        Assert.Equal((525m, KpirInventoryKinds.Materials, true), (first.Item.Value!.Value, second.Item.Kind, second.Item.IsForeign));
        Assert.Contains("spis zakończono na pozycji 2", editor.TotalsText);
        Assert.Contains("towary obce bez właściciela: 2", editor.GapsText);
        Assert.True(editor.IsChanged);
        Assert.True(model.InventoryChanged);
        editor.RemoveItem();
        Assert.Equal(first, editor.CurrentItem);
        Assert.Equal(1, editor.ItemCount);

        await editor.Save();
        var (id, request) = api.Saved[^1];
        Assert.Null(id);
        Assert.NotNull(request.OperationId);
        Assert.Null(request.RowVersion);
        Assert.Equal("Śruba M6", Assert.Single(request.Inventory!.Items!).Name);
        Assert.False(editor.IsNew);
        Assert.False(editor.IsChanged);
        editor.Notes = "po korekcie";
        await editor.Save();
        Assert.Equal(((int?)2, (Guid?)null, (string?)"AAI="), (api.Saved[^1].Id, api.Saved[^1].Value.OperationId, api.Saved[^1].Value.RowVersion));

        await editor.LoadIndex();
        Assert.Contains("2,50%", editor.IndexText);

        await model.CloseInventory();
        Assert.True(model.ShowInventories);
        Assert.Equal(2, model.InventoryRows.Length);
        model.CurrentInventory = model.InventoryRows.Single(x => x.Item.Id == 2);
        await model.OpenInventory();
        Assert.Equal(2, model.Inventory!.Id);
        Assert.False(model.InventoryChanged);
        await model.CloseInventory();

        model.CurrentInventory = model.InventoryRows.Single(x => x.Item.Id == 2);
        await model.DeleteInventory();
        Assert.True(model.DeleteArmed);
        Assert.Empty(api.Deleted);
        await model.DeleteInventory();
        Assert.Equal((2, "AAM="), api.Deleted.Single());
        Assert.Single(model.InventoryRows);
    }

    [Fact]
    public async Task WithoutPermissionInventoryIsReadOnly()
    {
        var api = new FakeApi();
        var model = new KpirViewModel(api, Company, false, action => action(), _ => { }, today: new DateOnly(2026, 12, 14));
        await model.Load();
        model.View = KpirViewModel.Views[2];
        await model.NewInventory();
        Assert.Null(model.Inventory);
        model.CurrentInventory = model.InventoryRows[0];
        Assert.False(model.CanDeleteInventory);
        await model.DeleteInventory();
        await model.OpenInventory();
        var editor = model.Inventory!;
        Assert.Empty(editor.EditableColumns);
        editor.AddItem();
        editor.SetCell(editor.ItemRows[0], "Name", "x");
        await editor.Save();
        Assert.Equal("Towar fikcyjny", editor.ItemRows[0].Item.Name);
        Assert.Empty(api.Saved);
        Assert.Empty(api.Deleted);
    }

    // ADR-089 §12: pole własne spisu na liście — osobny zapis, spis i jego wersja bez zmian.
    [Fact]
    public async Task InventoryOwnField_IsSavedFromCell()
    {
        var (api, messages) = (new FakeApi(), new List<string>());
        api.Own.Fields = [new(OwnFieldPlaces.Inventory, "miejsce", "Miejsce spisu", OwnFieldKinds.Text)];
        var model = new KpirViewModel(api, Company, true, action => action(), messages.Add, today: new DateOnly(2026, 12, 14));
        await model.Load();
        model.View = KpirViewModel.Views.Single(x => x.Code == "Inventories");
        Assert.Equal(["Own:miejsce"], model.InventoryColumns);
        await model.WriteInventoryCell(model.InventoryRows[0], "Own:miejsce", "Magazyn");
        Assert.Equal((OwnFieldPlaces.Inventory, 1, "Magazyn"), (api.Own.Saves.Single().Place, api.Own.Saves.Single().Id, model.InventoryRows[0].Cell("Own:miejsce")));
        Assert.Empty(api.Saved);
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly OwnFieldFake Own = new();
        public Task<OwnFieldsResponse> OwnFields(Guid companyId, string place, int? recordId = null, int? contractorId = null) => Own.Read(place, recordId);
        public Task<OwnFieldsResponse> SaveOwnFields(Guid companyId, string place, int recordId, OwnValuesRequest value) => Own.Save(place, recordId, value);
        public readonly List<(int From, int To)> Years = [];
        public readonly List<(int? Id, KpirInventoryWriteRequest Value)> Saved = [];
        public readonly List<(int Id, string RowVersion)> Deleted = [];
        public DateOnly? PartyDate;
        private int version = 1;
        private readonly Dictionary<int, KpirInventoryResponse> inventories = new()
        {
            [1] = new(1, new KpirInventoryDraft(new DateOnly(2025, 12, 31), KpirInventoryReasons.YearEnd, "Firma Fikcyjna",
                Items: [new(KpirInventoryKinds.TradeGoods, "Towar fikcyjny", "szt.", 10m, 5m)]), "AAE=")
        };

        private KpirInventorySummary Summary(KpirInventoryResponse x) => new(x.Id, x.Inventory.Date!.Value, x.Inventory.Reason!, x.Inventory.OwnerName,
            x.Inventory.Items!.Length, x.Inventory.ItemsValue, x.Inventory.Reductions, x.Inventory.Total, x.Inventory.Notes, x.RowVersion);

        public Task<KpirInventorySummary[]> KpirInventories(Guid companyId, int fromYear, int toYear)
        {
            Years.Add((fromYear, toYear));
            return Task.FromResult(inventories.Values.Where(x => x.Inventory.Date!.Value >= new DateOnly(fromYear - 1, 12, 31)
                && x.Inventory.Date.Value <= new DateOnly(toYear, 12, 31)).Select(Summary).ToArray());
        }

        public Task<KpirInventoryResponse> KpirInventory(Guid companyId, int id) => Task.FromResult(inventories[id]);

        public Task<KpirInventoryResponse> SaveKpirInventory(Guid companyId, int? id, KpirInventoryWriteRequest value)
        {
            Saved.Add((id, value));
            var saved = new KpirInventoryResponse(id ?? 2, value.Inventory!, Convert.ToBase64String([0, (byte)++version]));
            inventories[saved.Id] = saved;
            return Task.FromResult(saved);
        }

        public Task DeleteKpirInventory(Guid companyId, int id, string rowVersion)
        {
            Deleted.Add((id, rowVersion));
            inventories.Remove(id);
            return Task.CompletedTask;
        }

        public Task<KpirIncidentalIndex> KpirIncidentalIndex(Guid companyId, DateOnly date) =>
            Task.FromResult(new KpirIncidentalIndex(date.Year, date.Year * 100 + date.Month, 1000m, 25m, 2.5m));

        public Task<DocumentPartyView[]> DocumentPartyViews(Guid companyId, DocumentPartyViewsRequest value)
        {
            PartyDate = value.IssueDate;
            return Task.FromResult<DocumentPartyView[]>([new(OwnCompanyData.ContractorId, "Firma Fikcyjna", "ul. Fikcyjna 1, 00-001 Miasto", null)]);
        }

        public Task<KpirMonthResponse> KpirMonth(Guid companyId, int from, int to)
        {
            var totals = KpirTotals.Of([]);
            return Task.FromResult(new KpirMonthResponse(from, [], totals, totals, null, null, to));
        }

        public Task<KpirPendingDocument[]> KpirPending(Guid companyId, int from, int to) => Task.FromResult<KpirPendingDocument[]>([]);

        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
