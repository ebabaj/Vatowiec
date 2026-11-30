using System.Text;
using Vatowiec.Desktop.ViewModels;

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
        Assert.Contains("K_19: 1 000,00", entry.Replace(' ', ' '));
        Assert.Contains("Oznaczenia: GTU_13", entry);
    }
}
