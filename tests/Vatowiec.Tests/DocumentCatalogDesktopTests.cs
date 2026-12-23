using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §4.7 B: kartoteka towarów i usług w pozycjach dokumentów i edycja samej kartoteki w tabeli (dane fikcyjne).
public sealed class DocumentCatalogDesktopTests
{
    static DocumentCatalogDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    internal static WorkspaceTestApi Api()
    {
        var api = DocumentAssignmentDesktopTests.Api();
        api.CatalogProducts = [new(1, "T1", "Towar 1", "szt.", VatRateId: 2, VatCategoryId: 1, SaleAccountingCategoryId: 1, PurchaseAccountingCategoryId: 2, GtuCodeId: 1),
            new(2, "B", "Usługa B", VatRateId: 1, SaleAccountingCategoryId: 1, PurchaseAccountingCategoryId: 2)];
        // Dokument nr 1: pierwsza pozycja powiązana z towarem nr 1 (inna stawka niż w kartotece).
        var first = api.DocumentContents[1];
        api.DocumentContents[1] = first with { Data = first.Data with { Lines = [first.Data.Lines![0] with { ProductId = 1 }, first.Data.Lines[1]] }, Products = [new(1, "T1", "Towar 1")] };
        return api;
    }

    private static async Task<(MainViewModel Model, DocumentsViewModel Screen)> Open(WorkspaceTestApi api, bool agree = true)
    {
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        model.Documents!.Confirm = _ => Task.FromResult(agree);
        return (model, model.Documents);
    }

    [Fact]
    public async Task FromCatalog_ProposesLinks_FillsOnlyAccepted_AndUndoRevertsAll()
    {
        var api = Api();
        var (model, screen) = await Open(api);
        using var _m = model;
        screen.Marked = [.. screen.Rows];
        await screen.FillFromCatalog();
        var panel = screen.Catalog;
        Assert.True(screen.IsCatalog); Assert.False(screen.ShowsAssignment); Assert.False(screen.ShowsDetails);
        Assert.Empty(api.DocumentBatches);
        // „Usługa B” jest w czterech dokumentach — jedna propozycja, niezaznaczona.
        var proposal = Assert.Single(panel.Proposals);
        Assert.False(proposal.IsAccepted);
        Assert.Contains("„Usługa B” → B · Usługa B (ta sama nazwa, pozycje: 4", proposal.Text);
        Assert.Contains("na dokumencie 23%, w kartotece 8%", Assert.Single(panel.Differences));

        // Bez zatwierdzenia uzupełnia się tylko pozycja już powiązana.
        await panel.Check();
        Assert.Contains("1 dokument.", panel.Status);
        Assert.Equal(3, panel.Reasons.Length);

        panel.AllAccepted = true;
        Assert.True(proposal.IsAccepted); Assert.False(panel.CanSave);
        await panel.Check();
        Assert.Contains("4 dokumenty", panel.Status);
        Assert.All(api.DocumentContents.Values, x => Assert.All(x.Data.Lines!, l => Assert.Null(l.AccountingCategoryId)));
        await panel.Save();
        // Kategoria według strony dokumentu; stawka na dokumencie bez zmian.
        Assert.Equal([1, 1], api.DocumentContents[1].Data.Lines!.Select(x => x.AccountingCategoryId!.Value));
        Assert.Equal([null, 2], api.DocumentContents[2].Data.Lines!.Select(x => x.AccountingCategoryId));
        Assert.Equal([1, 2], api.DocumentContents[1].Data.Lines!.Select(x => x.ProductId!.Value));
        Assert.All(api.DocumentContents.Values, x => Assert.All(x.Data.Lines!, l => Assert.Equal(1, l.VatRateId)));
        Assert.Equal(4, screen.Marked.Count); Assert.True(screen.IsCatalog);
        Assert.Contains("Zapisano: 4 dokumenty", model.Message);

        await screen.Undo();
        Assert.All(api.DocumentContents.Values, x => Assert.All(x.Data.Lines!, l => Assert.Null(l.AccountingCategoryId)));
        // Inne zaznaczenie zamyka panel.
        screen.Marked = [screen.Rows[1]];
        Assert.False(screen.IsCatalog); Assert.True(screen.ShowsDetails);
    }

    [Fact]
    public async Task OneDocument_WithoutProposals_IsCheckedAtOnce()
    {
        var api = Api();
        api.CatalogProducts = [api.CatalogProducts[0]];
        var (model, screen) = await Open(api);
        using var _m = model;
        screen.Selected = screen.Rows[0];
        await screen.Details.Loading;
        await screen.FillFromCatalog();
        Assert.True(screen.Catalog.CanSave);
        await screen.Catalog.Save();
        await screen.CatalogRefreshing;
        Assert.Equal("1", screen.Details.Lines[0].Seen(DocumentFields.AccountingCategory));
        screen.CloseCatalog();
        Assert.True(screen.ShowsDetails);
        Assert.Equal(1, screen.Selected!.Id);
    }

    [Fact]
    public async Task DetailLine_ProductIsPickedFromSearch_AndTypedTextIsRefused()
    {
        var api = Api();
        var (model, screen) = await Open(api);
        using var _m = model;
        screen.Selected = screen.Rows[0];
        await screen.Details.Loading;
        var (linked, line) = (screen.Details.Lines[0], screen.Details.Lines[1]);
        Assert.Equal("T1 · Towar 1", linked.Cell(ProductSearch.Column));
        var column = TableCatalog.DocumentLines.Columns.Single(x => x.Id == ProductSearch.Column);
        var editor = screen.CellEditor(line, column)!;
        Assert.Equal(Vatowiec.Desktop.CellEditorKinds.Lookup, editor.Kind);
        Assert.Empty(await editor.Search!("T", default));
        var found = Assert.Single(await editor.Search("Towar", default));
        Assert.Equal("Towar", api.DictionarySearches[^1].Request.Text);
        Assert.Equal("IsActive", Assert.Single(api.DictionarySearches[^1].Request.Filters!).Column);

        await screen.WriteDetail(line, ProductSearch.Column, "cokolwiek", null);
        Assert.Empty(api.DocumentPatches);
        Assert.Equal("Validation", screen.CellStates[line.Key(ProductSearch.Column)].Kind);
        await screen.WriteDetail(linked, ProductSearch.Column, "T1 · Towar 1", null); // bez zmiany
        Assert.Empty(api.DocumentPatches);

        await screen.WriteDetail(line, ProductSearch.Column, found.Value, found);
        var change = Assert.Single(Assert.Single(api.DocumentPatches).Changes);
        Assert.Equal((DocumentFields.Product, "1", (string?)null, 2), (change.Field, change.Value, change.Seen, change.Line!.Value));
        Assert.Equal("1", line.Seen(DocumentFields.AccountingCategory));
    }

    [Fact]
    public async Task EditorLine_ProductFillsOnlyEmptyFields()
    {
        var api = Api();
        var (model, screen) = await Open(api);
        using var _m = model;
        await screen.OpenId(2); // rodzaj FS — sprzedaż
        var editor = screen.Editor!;
        var line = editor.Lines[0];
        line.AccountingCategory = editor.Choices.AccountingCategories.Single(x => x.Id == 2);
        editor.SetLineCell(line, ProductSearch.Column, "1", new("1", "T1 · Towar 1"));
        await editor.ProductLoading;
        Assert.Equal(("T1 · Towar 1", "Usługa A", 2, 1, 1), (line.ProductText, line.Name, line.AccountingCategory.Id, line.VatRate.Id, line.VatCategory.Id));
        Assert.Equal(1, line.GtuCode.Id);

        editor.AddLine();
        var fresh = editor.Lines[^1];
        editor.SetLineCell(fresh, ProductSearch.Column, "2", new("2", "B · Usługa B"));
        await editor.ProductLoading;
        Assert.Equal(("Usługa B", 1, 1), (fresh.Name, fresh.AccountingCategory.Id, fresh.VatRate.Id));
        editor.SetLineCell(fresh, ProductSearch.Column, null);
        Assert.Null(fresh.Product.Id);
    }

    [Fact]
    public async Task Catalog_CellsAreEditable_ForManyRows_AndConflictIsNotOverwritten()
    {
        var api = Api(); api.ProductCount = 4;
        var model = await TableViewTests.Open(api);
        using var _m = model;
        await model.OpenDocumentDictionaries("Products");
        var screen = model.DocumentDictionaries!;
        Assert.Contains("SaleAccountingCategoryId", screen.EditableColumns);
        TableColumn Column(string id) => model.DictionaryColumns.Single(x => x.Id == id);
        // Grupa z listy; kolumna wymagana nie przyjmuje pustej wartości.
        Assert.Equal([null, "4"], screen.CellEditor(screen.Rows[1], Column("ProductGroupId"))!.Choices!.Select(x => x.Value));
        await screen.WriteCell(screen.Rows[0], "Name", null, null, false);
        Assert.Equal("Validation", Assert.Single(screen.CellStates).Value.Kind);
        Assert.Empty(api.SavedDictionaryRows);
        await screen.WriteCell(screen.Rows[0], "Name", "Towar pierwszy", null, false);
        Assert.Equal("Towar pierwszy", screen.Rows[0].Cell("Name"));
        Assert.Equal("4", Assert.Single(api.SavedDictionaryRows).Values["ProductGroupId"]); // pozostałe pola bez zmian

        // Ctrl+Enter: wiersz 1 ma już tę grupę, 2 i 3 są puste.
        screen.Marked = [screen.Rows[0], screen.Rows[1], screen.Rows[2]];
        Assert.False(screen.CanOpen);
        await screen.WriteCell(screen.Rows[1], "ProductGroupId", "4", new("4", "USL · Usługi"), true);
        Assert.Equal(3, api.SavedDictionaryRows.Count);
        Assert.All(screen.Rows.Take(3), x => Assert.Equal("USL · Usługi", x.Cell("ProductGroupId")));
        Assert.Equal(3, screen.Marked.Count); Assert.All(screen.Marked, x => Assert.Contains(x, screen.Rows));

        // Ktoś zmienił inne pole: zapis na świeżej wersji. To samo pole: konflikt.
        var row = screen.Rows[3];
        DocumentDictionaryRow Other(string field, string value) => new(4, new(row.Row.Values) { [field] = value }, "AAAAAAAAAAk=");
        api.DictionaryConflict = (_, request) => request.RowVersion == "AAAAAAAAAAk=" ? null : Other("Pkwiu", "62.01");
        await screen.WriteCell(row, "Unit", "szt.", null, false);
        Assert.Equal(("62.01", "szt."), (api.SavedDictionaryRows[^1].Values["Pkwiu"], api.SavedDictionaryRows[^1].Values["Unit"]));
        api.DictionaryConflict = (_, _) => Other("Unit", "kg");
        await screen.WriteCell(screen.Rows[3], "Unit", "op.", null, false);
        Assert.Equal("kg", screen.Rows[3].Cell("Unit"));
        Assert.Contains(screen.CellStates, x => x.Value is { Kind: "Conflict", Text: "op." });
        Assert.True(screen.HasPendingCells);

        // Słowniki o skutkach podatkowych zostają w formularzu.
        screen.Definition = DocumentDictionaries.Find("VatRates");
        Assert.Empty(screen.EditableColumns);
    }
}
