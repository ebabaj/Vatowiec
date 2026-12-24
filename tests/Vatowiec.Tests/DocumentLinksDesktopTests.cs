using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.17: z listy dokumentów do wpisu w księdze, ewidencji przychodów i rejestrze VAT — z powrotem do tej samej listy (dane fikcyjne).
public sealed class DocumentLinksDesktopTests
{
    static DocumentLinksDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static DocumentListItem Item(int id, string number, bool ledger = true, bool vat = true, string side = "Sale") =>
        new(id, 1, "FS", side, number, null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=") { InLedger = ledger, InVatRegister = vat };
    private static DocumentResponse Content(int id) => new(id, WorkspaceTestApi.A,
        new DocumentData(new DocumentHeaderData(1, Number: "FV " + id, IssueDate: new(2026, 11, 2)), Lines: [new(1, Name: "Usługa " + id)]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=");
    private static KpirEntryItem Booked(int id, int document, int period) => new(id, document, new KpirEntryDraft(period, new DateOnly(period / 100, period % 100, 5), ProofNumber: "FV " + document), "v" + id, id);
    private static VatRegisterEntryItem VatEntry(int id, int period, string side = "Sale") => new(id, side, period, null, null, null, null, [], []);

    private static async Task<(MainViewModel Model, LinkApi Api, DocumentsViewModel List)> Open()
    {
        var api = new LinkApi
        {
            HasLedgerState = true,
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            DocumentList = [Item(7, "FV 7"), Item(8, "FV 8", ledger: false, vat: false), Item(9, "FV 9")],
            DocumentContents = new() { [7] = Content(7), [8] = Content(8), [9] = Content(9) }
        };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var list = model.Documents!;
        await list.Period.SetRange(202610, 202612);
        list.SearchText = "FV"; await list.Search();
        return (model, api, list);
    }

    private static void ReturnedToList(MainViewModel model, DocumentsViewModel list, int document)
    {
        Assert.Same(list, model.Documents);
        Assert.True(model.IsDocumentsScreen);
        Assert.Equal((202610, 202612, "FV", document), (list.Period.From, list.Period.To, list.SearchText, list.Selected?.Id));
        Assert.Equal((202610, 202612), model.WorkingPeriod);
    }

    [Fact]
    public async Task Ledger_OpensFirstEntry_TellsAboutOthers_AndReturnsToSameList()
    {
        var (model, api, list) = await Open();
        using var _m = model;
        api.KpirRows = [Booked(1, 7, 202611), Booked(3, 9, 202612), Booked(2, 9, 202611)];
        list.Selected = list.Rows[2];
        var operation = model.DocumentOperations.Single(x => x.AutomationId == "ShowDocumentLedger");
        Assert.True(operation.Command.CanExecute(null));
        await model.OpenLedgerOf(list.Selected);
        Assert.True(model.IsKpirScreen); Assert.Null(model.Documents);
        Assert.Equal((202611, 202611, 2), (model.Kpir!.Period.From, model.Kpir.Period.To, model.Kpir.Current!.Item.Id));
        Assert.Contains("2 wpisy", model.Message);
        Assert.Contains(ClosedPeriodAreas.Month(202612), model.Message);

        // Z wpisu można jeszcze otworzyć dokument — powroty idą po kolei: księga, potem ta sama lista.
        await model.OpenDocumentFromKpir(9);
        model.CloseDocumentEditor();
        Assert.True(model.IsKpirScreen);
        var searches = api.DocumentSearches.Count;
        model.CloseDocumentArea();
        ReturnedToList(model, list, 9);
        Assert.True(api.DocumentSearches.Count > searches); // świeże dane
        // Edycja w komórkach działa dalej.
        await list.WriteCell(list.Rows[2], "Description", "Po powrocie", null);
        Assert.Single(api.DocumentPatches);
        model.CloseDocumentArea();
        Assert.False(model.IsDocumentsScreen); // jeden powrót na listę, bez pętli
        Assert.Null(model.Kpir);
    }

    [Fact]
    public async Task Ledger_DocumentOfLumpSumPayer_OpensRevenueRecords_AndClearsHidingFilter()
    {
        var (model, api, list) = await Open();
        using var _m = model;
        api.RevenueRows = [new(4, 7, new RevenueEntryDraft(202611, new DateOnly(2026, 11, 28), [new(8.5m, 100)], new DateOnly(2026, 12, 1), ProofNumber: "FV 7"), "v4", 1),
            new(5, 9, new RevenueEntryDraft(202611, new DateOnly(2026, 11, 29), [new(8.5m, 100)], new DateOnly(2026, 12, 1), ProofNumber: "FV 9"), "v5", 2)];
        await model.OpenRevenue();
        await model.ApplyFilter(RevenueViewModel.TableId, "ProofNumber", new TableFilter("ProofNumber", ["FV 9"]));
        Assert.Single(model.Revenue!.Rows);
        await model.OpenDocuments();
        list = model.Documents!;
        await model.OpenDocumentLink(list.Rows[0], "InLedger");
        Assert.True(model.IsRevenueScreen);
        Assert.Equal(4, model.Revenue!.Current!.Item.Id);
        model.CloseDocumentArea();
        Assert.Same(list, model.Documents);
    }

    [Fact]
    public async Task Vat_OpensSideOfDocument_LoadsUntilRowIsFound_AndReturns()
    {
        var (model, api, list) = await Open();
        using var _m = model;
        // Zakup z VAT należnym ma wiersze po obu stronach; wiersz jest dopiero w drugiej porcji listy.
        api.DocumentList[2] = Item(9, "FV 9", side: "Purchase");
        await list.Search();
        api.VatState = new([VatEntry(1000, 202611), VatEntry(150, 202612, "Purchase")], []);
        api.VatEntryRows = [.. Enumerable.Range(1, 180).Select(i => LinkedDocumentDesktopTests.Entry(i, i == 150 ? 9 : 7))];
        list.Selected = list.Rows[2];
        await model.OpenVatEntryOf(list.Selected);
        var screen = model.VatRegisters!;
        Assert.Equal((false, 202612, 202612, 150), (screen.IsSale, screen.Period.From, screen.Period.To, screen.Current!.Item.Id));
        Assert.Equal(180, screen.Rows.Count);
        Assert.Contains(ClosedPeriodAreas.Month(202611), model.Message);
        model.CloseDocumentArea();
        ReturnedToList(model, list, 9);
    }

    [Fact]
    public async Task WithoutEntry_OperationsAreOff_AndStaleRowIsRefreshed()
    {
        var (model, _, list) = await Open();
        using var _m = model;
        list.Selected = list.Rows[1];
        foreach (var id in new[] { "ShowDocumentLedger", "ShowDocumentVat" }) Assert.False(model.DocumentOperations.Single(x => x.AutomationId == id).Command.CanExecute(null));
        Assert.Null(DocumentsViewModel.CellLink(list.Rows[1], "InLedger"));
        Assert.NotNull(DocumentsViewModel.CellLink(list.Rows[0], "InVatRegister"));
        Assert.Null(DocumentsViewModel.CellLink(list.Rows[0], "Number"));
        // Ktoś wycofał wpis po wczytaniu listy.
        await model.OpenLedgerOf(list.Rows[0]);
        Assert.Same(list, model.Documents);
        Assert.Contains("nie ma już w księdze", model.Message);
    }

    [Fact]
    public async Task RejectedCell_AsksFirst_AndAfterDiscardOpensEntry()
    {
        var (model, api, list) = await Open();
        using var _m = model;
        api.KpirRows = [Booked(1, 7, 202611)];
        list.Selected = list.Rows[0];
        await list.WriteCell(list.Rows[0], "IssueDate", "abc", null);
        Assert.True(list.HasPendingCells);
        await model.OpenLedgerOf(list.Selected);
        Assert.True(model.DiscardPrompt); Assert.False(model.IsKpirScreen);
        model.ConfirmDiscard();
        for (var i = 0; i < 50 && model.Kpir?.Current is null; i++) await Task.Delay(20);
        Assert.Equal(1, model.Kpir!.Current!.Item.Id);
        model.CloseDocumentArea();
        ReturnedToList(model, list, 7);
        Assert.False(list.HasPendingCells);
        Assert.Empty(api.DocumentPatches);
    }

    private sealed class LinkApi : WorkspaceTestApi, IVatowiecApiClient
    {
        Task<RevenueDocumentEntries> IVatowiecApiClient.RevenueState(Guid companyId, int documentId) => Task.FromResult(new RevenueDocumentEntries(documentId, [.. RevenueRows.Where(x => x.DocumentId == documentId)]));
        Task<VatEntryTableItem[]> IVatowiecApiClient.SearchVatEntries(Guid companyId, VatEntrySearchRequest value) => Task.FromResult(VatEntryRows.Skip(value.Offset).Take(value.Limit).ToArray());
    }
}
