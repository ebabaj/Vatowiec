using System.Text;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-051: ekran DOKUMENTY → Import rejestru VAT i zakładka „Rejestr VAT” (model widoku, bez serwera).
public sealed class VatImportDesktopTests
{
    [Fact]
    public async Task VatImport_PreviewThenImportWithGusAndResume()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments", "VerifyRegistries"] };
        var model = await TableViewTests.Open(api);
        await model.OpenVatImport();
        var screen = Assert.IsType<VatImportViewModel>(model.VatImport);
        Assert.True(model.IsVatImportScreen); Assert.False(model.IsBrowsingWorkspace);
        Assert.True(screen.CanGus); Assert.False(screen.CanImport);

        await screen.SetFile("zly.xml", Encoding.UTF8.GetBytes("<x"));
        Assert.False(screen.HasPreview); Assert.Contains("XML", screen.PreviewError);

        await screen.SetFile("jpk.xml", Encoding.UTF8.GetBytes("<JPK/>"));
        Assert.True(screen.CanImport);
        Assert.Contains("Okres: 2099-10", screen.PreviewText);
        Assert.Contains("Nowi kontrahenci: 4", screen.PreviewText);
        Assert.Contains("Uwaga: Nie można sprawdzić NIP.", screen.PreviewText);
        var previewKey = api.VatImportRequests[^1].OperationId;

        screen.EnrichFromGus = true;
        await screen.Import();
        var sent = api.VatImportRequests[^1];
        Assert.True(sent.EnrichFromGus); Assert.Equal(previewKey, sent.OperationId);
        Assert.Equal("<JPK/>", Encoding.UTF8.GetString(Convert.FromBase64String(sent.ContentBase64)));
        Assert.Contains("nowe dokumenty 5", model.Message);
        Assert.False(screen.CanImport);
        var row = Assert.Single(screen.Imports);
        Assert.Equal(row, screen.Selected);
        Assert.Contains("wstrzymane", row.Gus);
        Assert.True(screen.CanResumeGus);
        await screen.ResumeGus();
        Assert.Equal(1, api.GusResumes);

        model.CloseDocumentArea();
        Assert.Null(model.VatImport);
    }

    [Fact]
    public async Task VatImport_ProblemsShowReasonAndUserChoosesEntity()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments", "VerifyRegistries"] };
        api.VatImportList.Add(WorkspaceTestApi.ImportItem(3, true, 0) with
        {
            Gus = new(0, 9, 1, 0, 0, false, null, 1)
        });
        var model = await TableViewTests.Open(api);
        await model.OpenVatImport();
        var screen = model.VatImport!;
        var row = Assert.Single(screen.Imports);
        Assert.Contains("do wyboru podmiotu 1", row.Gus); Assert.Contains("nieznany NIP 1", row.Gus);
        screen.Selected = row;
        Assert.Equal(2, screen.Problems.Length); Assert.True(screen.HasProblemRows);
        var choice = screen.Problems[0];
        Assert.Contains("Wybierz właściwy podmiot", choice.Message);
        Assert.False(choice.CanChoose); Assert.False(screen.Problems[1].HasCandidates);
        choice.Candidate = choice.Candidates[1];
        await screen.Choose(choice);
        Assert.Equal((3, 31, "222222222"), Assert.Single(api.GusChoices));
        Assert.Contains("BETA", model.Message);
        Assert.Empty(screen.Problems);
    }

    [Fact]
    public async Task VatImport_InvoiceFilePreviewAndHistoryDescribeJpkFa()
    {
        // ADR-052: ten sam ekran — podgląd i historia JPK_FA mówią o fakturach, nie o rejestrze VAT.
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        api.VatImportList.Add(WorkspaceTestApi.ImportItem(5, false, 0) with
        {
            FormCode = "JPK_FA (4)",
            SaleRows = 34,
            PurchaseRows = 0,
            DocumentsCompleted = 1,
            DateFrom = new(2099, 4, 1),
            DateTo = new(2099, 6, 30)
        });
        var model = await TableViewTests.Open(api);
        await model.OpenVatImport();
        var screen = model.VatImport!;
        await screen.SetFile("fa.xml", Encoding.UTF8.GetBytes("<JPK/>"));
        Assert.Contains("Faktury sprzedaży (JPK_FA): 2099-04-01 – 2099-06-30", screen.PreviewText);
        Assert.Contains("do uzupełnienia (są w kartotece bez pozycji) 1", screen.PreviewText);
        Assert.Contains("nie tworzy wierszy rejestru VAT", screen.PreviewText);
        var row = Assert.Single(screen.Imports);
        Assert.Equal("JPK_FA 2099-04-01 – 2099-06-30", row.Period);
        Assert.Contains("faktury 34", row.Summary); Assert.Contains("uzupełnione 1", row.Summary);
    }

    [Fact]
    public async Task DocumentLine_SavedToProductsOnlyOnExplicitRequest()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        await model.Documents!.OpenId(7);
        var line = Assert.Single(model.Documents.Editor!.Lines);
        Assert.Empty(api.SavedDictionaryRows); Assert.True(line.CanSaveAsProduct);
        await model.Documents.SaveLineAsProduct(line);
        var saved = Assert.Single(api.SavedDictionaryRows);
        Assert.Equal(("Usługa", "true"), (saved.Values["Name"], saved.Values["IsActive"]));
        Assert.Equal("2", line.ProductId); Assert.False(line.CanSaveAsProduct);
        Assert.True(model.Documents.IsDirty); Assert.Contains("kartotece towarów", model.Message);
    }

    [Fact]
    public void AddressEditor_KeepsValidFromDate()
    {
        var row = new DetailResponse(3, Guid.NewGuid(), 1, "addresses", new DetailValues { Street = "ul. Długa 5", ValidFrom = new DateOnly(2099, 4, 9) }, "AAAAAAAAAAE=");
        var editor = new DetailEditor(row);
        Assert.Equal(new DateTime(2099, 4, 9), editor.ValidFromDate);
        editor.ValidFromDate = new DateTime(2099, 5, 1);
        Assert.Equal(new DateOnly(2099, 5, 1), editor.Values().ValidFrom);
        Assert.Contains("obowiązuje od 2099-04-09", row.ToString());
    }

    [Fact]
    public async Task VatImport_WithoutRightsCannotImportOrUseGus()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenVatImport();
        var screen = model.VatImport!;
        Assert.False(screen.CanImportRights); Assert.False(screen.CanGus);
        screen.EnrichFromGus = true;
        Assert.False(screen.EnrichFromGus);
    }

    [Fact]
    public async Task DocumentForm_ShowsVatRegisterEntries()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        await model.Documents!.OpenId(7);
        var entry = Assert.Single(model.Documents.Editor!.VatRegister);
        Assert.Contains("Sprzedaż · okres 2099-10 · wiersz 12 importu nr 3", entry);
        Assert.Contains("Netto 23%: 1 000,00", entry.Replace(' ', ' '));
        Assert.Contains("Oznaczenia: GTU_13", entry);
    }

    // ADR-057 krok 6b: lista importów na wspólnej tabeli — sortowanie i autofiltr w pamięci, bez zapytań.
    [Fact]
    public async Task VatImports_SortAndFilterInMemory()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] };
        api.VatImportList.AddRange([
            WorkspaceTestApi.ImportItem(1, false, 0),
            WorkspaceTestApi.ImportItem(2, true, 3) with { FormCode = "JPK_FA (4)", FileName = "faktury.xml" },
            WorkspaceTestApi.ImportItem(10, false, 0) with { FileName = null }]);
        var model = await TableViewTests.Open(api);
        await model.OpenVatImport();
        var screen = Assert.IsType<VatImportViewModel>(model.VatImport);
        Assert.Equal(new[] { 1, 2, 10 }, screen.Imports.Select(x => x.Item.Id));
        Assert.Equal(("Importy: 3", "Importy: 3"), (screen.CountText, model.StatusCountText));

        await model.ChangeSort("VatImports", "Id", false); await model.ChangeSort("VatImports", "Id", false);
        Assert.Equal(new[] { 10, 2, 1 }, screen.Imports.Select(x => x.Item.Id));
        // Pusta nazwa pliku — na końcu także przy sortowaniu malejącym.
        await model.ChangeSort("VatImports", "FileName", false);
        Assert.Equal(new[] { 2, 1, 10 }, screen.Imports.Select(x => x.Item.Id));
        await model.ChangeSort("VatImports", "FileName", false);
        Assert.Equal(new[] { 1, 2, 10 }, screen.Imports.Select(x => x.Item.Id));

        var values = await model.ColumnValues("VatImports", "FormCode", null);
        Assert.Equal(new[] { ("JPK_FA (4)", 1), ("JPK_V7M (3)", 2) }, values.Values.Select(v => (v.Value!, v.Count)));
        await model.ApplyFilter("VatImports", "FormCode", new("FormCode", ["JPK_V7M (3)"]));
        Assert.Equal(new[] { 1, 10 }, screen.Imports.Select(x => x.Item.Id).Order());
        Assert.Equal(("Importy: 2 z 3", "Importy: 2 z 3"), (screen.CountText, model.StatusCountText));
        await model.ApplyFilter("VatImports", "Gus", new("Gus", Empty: true));
        Assert.Equal(new[] { 1, 10 }, screen.Imports.Select(x => x.Item.Id).Order());
        await model.ClearFilters("VatImports");
        Assert.Equal(3, screen.Imports.Length);
        screen.Selected = screen.Imports.Single(x => x.Item.Id == 2);
        Assert.Equal("wstrzymane", screen.Selected!.Cell("Gus"));
        Assert.Contains("Nr 2 ·", screen.SelectedSummary);
        Assert.Contains("GUS: wstrzymane", screen.SelectedSummary);
    }
}
