using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.28: „Poprzedni dokument” i „Następny dokument” w formularzu — kolejność listy, z której go otwarto, następne porcje, niezapisane zmiany
// i zaznaczenie po zamknięciu (dane fikcyjne).
public sealed class DocumentNavigationDesktopTests
{
    static DocumentNavigationDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static DocumentListItem Item(int id, string side = "Sale") =>
        new(id, 1, "FS", side, "FV " + id, null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=") { InLedger = true, InVatRegister = true };
    private static KpirEntryItem Booked(int id, int document) => new(id, document, new KpirEntryDraft(202611, new DateOnly(2026, 11, 5), ProofNumber: "FV " + document), "v" + id, id);

    private static async Task<(MainViewModel Model, NavigationApi Api)> Open(int documents = 3, params string[] permissions)
    {
        var api = new NavigationApi
        {
            AdditionalPermissions = permissions.Length > 0 ? permissions : ["ViewDocuments", "EditDocuments"],
            DocumentList = [.. Enumerable.Range(1, documents).Select(i => Item(i))]
        };
        return (await TableViewTests.Open(api), api);
    }
    private static WorkspaceOperation? Operation(MainViewModel model, string id) => model.DocumentOperations.SingleOrDefault(x => x.AutomationId == id);
    private static (bool Previous, bool Next) Enabled(MainViewModel model) =>
        (Operation(model, "PreviousDocument")!.Command.CanExecute(null), Operation(model, "NextDocument")!.Command.CanExecute(null));
    private static int? Shown(MainViewModel model) => model.Documents?.Editor?.Response?.Id;

    [Fact]
    public async Task List_FollowsItsOrderAndFilter_StopsAtEnds_AndSelectsLastViewed()
    {
        var (model, api) = await Open(5);
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        await model.ApplyFilter("Documents", "Number", new("Number", ["FV 1", "FV 3", "FV 5"]));
        api.Descending = true; await list.Search();
        Assert.Equal([5, 3, 1], list.Rows.Select(x => x.Id));
        list.Selected = list.Rows[0];
        await list.Open();
        Assert.Equal((false, true), Enabled(model));
        await list.Next();
        Assert.Equal((3, true, true), (Shown(model), Enabled(model).Previous, Enabled(model).Next));
        await list.Next();
        Assert.Equal((1, true, false), (Shown(model), Enabled(model).Previous, Enabled(model).Next));
        await list.Next(); // przycisk nieaktywny — nic się nie dzieje
        await list.Previous();
        Assert.Equal(3, Shown(model));
        var (period, searches) = (list.Period.Value, api.DocumentSearches.Count);
        model.CloseDocumentEditor();
        await list.Closing;
        Assert.Same(list, model.Documents);
        Assert.Equal((3, period, searches), (list.Selected!.Id, list.Period.Value, api.DocumentSearches.Count)); // lista ta sama, bez ponownego odczytu
        Assert.Equal(3, Assert.IsType<DocumentListItem>(Assert.Single(list.Marked)).Id);
    }

    [Fact]
    public async Task Operations_AreAboveClose_AndOnlyForSavedDocument()
    {
        var (model, _) = await Open();
        using var _m = model;
        await model.OpenDocuments();
        Assert.Null(Operation(model, "NextDocument"));
        model.Documents!.New();
        Assert.Null(Operation(model, "NextDocument"));
        model.CloseDocumentEditor(); if (model.DiscardPrompt) model.ConfirmDiscard();
        model.Documents.Selected = model.Documents.Rows[1];
        await model.Documents.Open();
        Assert.Equal(["PreviousDocument", "NextDocument", "CloseDocument"], model.DocumentOperations.TakeLast(3).Select(x => x.AutomationId));
        Assert.Equal(["Poprzedni dokument", "Następny dokument"], model.DocumentOperations.TakeLast(3).Take(2).Select(x => x.Label));
    }

    [Fact]
    public async Task List_ReadsNextChunk_AndSavedDocumentFromItStaysSelected()
    {
        var (model, api) = await Open(230);
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        list.Selected = list.Rows[99];
        await list.Open();
        Assert.Equal((true, true), Enabled(model));
        await list.Next();
        var loaded = list.Rows.Count;
        Assert.Equal((101, true), (Shown(model), loaded > 101));
        list.Editor!.Number = "FV 101/POPRAWIONY";
        await list.Save();
        Assert.Equal(loaded, list.Rows.Count); // zapis nie skraca listy do pierwszej porcji
        await list.Next();
        Assert.Equal(102, Shown(model));
        model.CloseDocumentEditor();
        Assert.Equal(102, list.Selected!.Id);
        // Ostatni dokument całej listy, dopiero po doczytaniu trzeciej porcji.
        list.Selected = list.Rows[^1];
        await list.Open();
        while (Enabled(model).Next) await list.Next();
        Assert.Equal((230, true, false, 230), (Shown(model), Enabled(model).Previous, Enabled(model).Next, list.Rows.Count));
        Assert.Single(api.SavedDocuments);
    }

    [Fact]
    public async Task FailedChunk_KeepsDocument_AndCanBeRepeated()
    {
        var (model, api) = await Open(130);
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        list.Selected = list.Rows[99]; await list.Open();
        api.SearchFails = true;
        await list.Next();
        Assert.Equal((100, true), (Shown(model), Enabled(model).Next));
        Assert.Contains("Odczyt nieudany", model.Message);
        api.SearchFails = false;
        await list.Next();
        Assert.Equal(101, Shown(model));
    }

    [Theory]
    [InlineData(null)] // „Anuluj” albo zamknięcie okna pytania
    [InlineData(0)]
    [InlineData(1)]
    public async Task UnsavedChanges_AreSavedDiscardedOrKept(int? answer)
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        List<string> asked = [];
        list.Choose = (text, answers) => { asked.Add(text); Assert.Equal(["Zapisz i przejdź", "Odrzuć zmiany i przejdź"], answers); return Task.FromResult(answer); };
        list.Selected = list.Rows[0]; await list.Open();
        list.Editor!.Number = "ZMIENIONY";
        await list.Next();
        Assert.Equal(DocumentsViewModel.UnsavedQuestion, Assert.Single(asked));
        Assert.Equal(answer is null ? 1 : 2, Shown(model));
        Assert.Equal(answer is null ? "ZMIENIONY" : "FV 2", list.Editor.Number);
        if (answer != 0) { Assert.Empty(api.SavedDocuments); return; }
        var saved = Assert.Single(api.SavedDocuments);
        Assert.Equal(("ZMIENIONY", "AAAAAAAAAAE="), (saved.Data.Header.Number, saved.RowVersion)); // z wersją, którą użytkownik widział
        await list.Previous();
        Assert.Single(asked); // bez zmian program nie pyta
        Assert.Equal((1, "ZMIENIONY"), (Shown(model), list.Editor.Number));
    }

    // Dokument zmieniony przez inną osobę albo wstrzymany przez serwer (np. treść faktury z KSeF): przejścia nie ma, a wpisana treść zostaje.
    [Theory]
    [InlineData(409, "document_conflict")]
    [InlineData(422, "document_ksef_locked")]
    public async Task RejectedSave_StaysOnDocument(int status, string code)
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        list.Choose = (_, _) => Task.FromResult<int?>(0);
        list.Selected = list.Rows[0]; await list.Open();
        list.Editor!.Number = "ZMIENIONY";
        api.SaveRefusal = new ApiException(status, "Zapis wstrzymany.") { Code = code };
        await list.Next();
        Assert.Equal((1, "ZMIENIONY", true), (Shown(model), list.Editor.Number, list.IsDirty));
        Assert.True(Enabled(model).Next);
        Assert.NotEmpty(model.Message);
    }

    [Fact]
    public async Task WithoutEditRight_DocumentsAreBrowsed_WithoutSaving()
    {
        var (model, api) = await Open(3, "ViewDocuments");
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        list.Choose = (_, _) => throw new InvalidOperationException("Bez prawa edycji nie ma czego zapisywać.");
        list.Selected = list.Rows[0]; await list.Open();
        await list.Next(); await list.Next();
        Assert.Equal((3, false), (Shown(model), list.CanSave));
        Assert.Empty(api.SavedDocuments);
    }

    [Fact]
    public async Task DeletedDocument_IsSkipped()
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        list.Selected = list.Rows[0]; await list.Open();
        api.Gone = [2];
        await list.Next();
        Assert.Equal(3, Shown(model));
        Assert.Contains("Pominięto dokument", model.Message);
        await list.Previous();
        Assert.Equal(1, Shown(model));
        api.Gone = [2, 3];
        await list.Next();
        Assert.Equal((1, false), (Shown(model), Enabled(model).Next));
    }

    [Fact]
    public async Task VatRegister_KeepsScreen_CountsDocumentOnce_AndSelectsLastViewed()
    {
        var (model, api) = await Open(3);
        using var _m = model;
        // Dokument 7 ma dwa wiersze (dwie daty sprzedaży), a 9 leży dopiero w drugiej porcji listy.
        api.VatEntryRows = [LinkedDocumentDesktopTests.Entry(1, 7), LinkedDocumentDesktopTests.Entry(2, 7), .. Enumerable.Range(3, 98).Select(i => LinkedDocumentDesktopTests.Entry(i, 8)), .. Enumerable.Range(101, 20).Select(i => LinkedDocumentDesktopTests.Entry(i, 9))];
        await model.OpenVatRegisters();
        var screen = model.VatRegisters!;
        Assert.Equal(100, screen.Rows.Count);
        screen.Current = screen.Rows[1];
        await model.OpenDocumentFromVatRegisters(7);
        Assert.Equal((false, true), Enabled(model));
        await model.Documents!.Next();
        await model.Documents.Next();
        Assert.Equal((9, true, false), (Shown(model), Enabled(model).Previous, Enabled(model).Next));
        Assert.StartsWith("Wróć do rejestru VAT", Operation(model, "CloseDocument")!.Label);
        model.CloseDocumentEditor();
        await Until(() => screen.Current?.Item.Id == 101 && screen.Rows.Count == 120);
        Assert.Same(screen, model.VatRegisters);
        Assert.Null(model.Documents);

        // Bez przejścia zostaje dokładnie ten wiersz, z którego otwarto dokument.
        screen.Current = screen.Rows[1];
        await model.OpenDocumentFromVatRegisters(7);
        model.CloseDocumentEditor();
        await Until(() => model.VatRegisters?.Current?.Item.Id == 2);
    }

    [Fact]
    public async Task Ledger_KeepsScreen_FollowsFilter_AndSelectsLastViewed()
    {
        var (model, api) = await Open(3);
        using var _m = model;
        api.KpirRows = [Booked(1, 3), Booked(3, 1), Booked(4, 2)];
        await model.OpenKpir();
        var screen = model.Kpir!;
        await model.ApplyFilter(KpirViewModel.TableId, "ProofNumber", new("ProofNumber", ["FV 3", "FV 2"]));
        screen.Current = screen.Rows[0];
        await model.OpenDocumentFromKpir(3);
        await model.Documents!.Next();
        Assert.Equal((2, true, false), (Shown(model), Enabled(model).Previous, Enabled(model).Next)); // FV 1 ukrywa autofiltr
        model.CloseDocumentEditor();
        await Until(() => screen.Current?.Item.Id == 4);
        Assert.Same(screen, model.Kpir);
        Assert.Equal(2, screen.Rows.Length);
    }

    [Fact]
    public async Task LedgerPendingList_IsFollowed()
    {
        var (model, api) = await Open(3);
        using var _m = model;
        await model.OpenKpir();
        var screen = model.Kpir!;
        screen.View = KpirViewModel.Views.Single(x => x.Code == "Pending");
        await Until(() => screen.PendingRows.Length == 2);
        screen.CurrentPending = screen.PendingRows[0];
        await model.OpenDocumentFromKpir(1);
        await model.Documents!.Next();
        Assert.Equal(3, Shown(model));
        model.CloseDocumentEditor();
        await Until(() => screen.CurrentPending?.Item.DocumentId == 3);
        Assert.True(screen.ShowPending);
    }

    [Fact]
    public async Task UnsavedLedgerProposal_IsNotDroppedSilently()
    {
        var (model, api) = await Open(3);
        using var _m = model;
        await model.OpenDocuments();
        var list = model.Documents!;
        list.Selected = list.Rows[0]; await list.Open();
        var panel = new DocumentKpirViewModel(api, WorkspaceTestApi.A, 1, true, action => action(), _ => { });
        await panel.Propose();
        Assert.True(panel.HasProposal);
        list.Editor!.KpirPanel = panel;
        var answer = (int?)null; List<string> asked = [];
        list.Choose = (text, answers) => { asked.Add(text); Assert.Single(answers); return Task.FromResult(answer); };
        await list.Next();
        Assert.Equal((1, DocumentsViewModel.ProposalQuestion), (Shown(model), asked[0]));
        answer = 0;
        await list.Next();
        Assert.Equal(2, Shown(model));
    }

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 200 && !done(); i++) await Task.Delay(20);
        Assert.True(done());
    }

    private sealed class NavigationApi : WorkspaceTestApi, IVatowiecApiClient
    {
        public bool Descending, SearchFails;
        public int[] Gone = [];
        public ApiException? SaveRefusal;

        public override Task<DocumentListItem[]> SearchDocuments(Guid companyId, DocumentSearchRequest value)
        {
            if (SearchFails) throw new ApiException(500, "Odczyt nieudany.");
            DocumentSearches.Add(value);
            var numbers = value.Filters?.SingleOrDefault(x => x.Column == "Number")?.Values;
            var found = DocumentList.Where(x => numbers is null || numbers.Contains(x.Number));
            return Task.FromResult((Descending ? found.Reverse() : found).Skip(value.Offset).Take(value.Limit).ToArray());
        }
        Task<DocumentResponse> IVatowiecApiClient.Document(Guid companyId, int documentId) => Gone.Contains(documentId)
            ? throw new ApiException(404, "Nie znaleziono dokumentu w tej firmie.") { Code = "document_not_found" }
            : Task.FromResult(DocumentContents.GetValueOrDefault(documentId) ?? new DocumentResponse(documentId, companyId,
                new DocumentData(new DocumentHeaderData(1, Number: "FV " + documentId, IssueDate: new(2026, 11, 2))), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE="));
        Task<DocumentResponse> IVatowiecApiClient.SaveDocument(Guid companyId, int? documentId, DocumentWriteRequest value)
        {
            if (SaveRefusal is { } refusal) throw refusal;
            SavedDocuments.Add(value);
            var saved = new DocumentResponse(documentId!.Value, companyId, value.Data, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAI=");
            DocumentContents[documentId.Value] = saved;
            return Task.FromResult(saved);
        }
        Task<VatEntryTableItem[]> IVatowiecApiClient.SearchVatEntries(Guid companyId, VatEntrySearchRequest value) => Task.FromResult(VatEntryRows.Skip(value.Offset).Take(value.Limit).ToArray());
        Task<KpirProposal> IVatowiecApiClient.KpirPropose(Guid companyId, int documentId) => Task.FromResult(new KpirProposal(documentId, "AAAAAAAAAAE=", [new KpirEntryDraft(202611, new DateOnly(2026, 11, 5), SalesRevenue: 100m)], [], []));
        Task<KpirPendingDocument[]> IVatowiecApiClient.KpirPending(Guid companyId, int from, int to) => Task.FromResult<KpirPendingDocument[]>(
            [new(1, "FS", "FV 1", new(2026, 11, 2), new(2026, 11, 2), "Sale", "Dane fikcyjne", 100m, 123m), new(3, "FS", "FV 3", new(2026, 11, 3), new(2026, 11, 3), "Sale", "Dane fikcyjne", 100m, 123m)]);
    }
}
