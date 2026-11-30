using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Tests;

// ADR-053: ekran DOKUMENTY → FakturaXL (model widoku, atrapa API).
public sealed class FakturaXlDesktopTests
{
    [Fact]
    public async Task FakturaXl_FetchShowsProgressThenPreviewAndSaves()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenFakturaXl();
        var screen = Assert.IsType<FakturaXlViewModel>(model.FakturaXl);
        Assert.True(model.IsFakturaXlScreen); Assert.False(model.IsBrowsingWorkspace);
        Assert.True(screen.CanFetch); Assert.False(screen.CanSave);

        screen.Month = "2099-13";
        await screen.Fetch();
        Assert.Contains("RRRR-MM", model.Message);
        screen.Month = "2099-10"; screen.IncludeReceipts = true;
        await screen.Fetch();
        var started = Assert.Single(api.FxlFetches);
        Assert.Equal((209910, true, "Running"), (started.Period, started.IncludeReceipts, started.Status));
        Assert.True(screen.IsRunning); Assert.False(screen.CanFetch);
        Assert.Contains("Pobieranie list", screen.FetchStatus);

        api.FxlFetches[0] = started with { Status = "Ready", Total = 3, Done = 3 };
        await screen.Refresh();
        Assert.True(screen.HasPreview); Assert.True(screen.CanSave);
        Assert.Contains("Nowe: 1 · do uzupełnienia (są bez pozycji): 1", screen.PreviewText);
        Assert.Contains("poprawione ręcznie w Vatowcu (zostają): 1", screen.PreviewText);
        Assert.Contains("Koszt · FZ 9/2099 · Fikcyjny Dostawca", screen.Rows[2].Text);
        await screen.Save();
        Assert.Equal(started.Id, api.FxlSaved);
        Assert.Contains("Zapisano dokumenty z FakturaXL", model.Message);
        Assert.False(screen.HasPreview);
        model.CloseDocumentArea();
        Assert.Null(model.FakturaXl);
    }

    [Fact]
    public async Task FakturaXl_KsefInvoiceAddedToCostsWithChosenKpirKind()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenFakturaXl();
        var screen = model.FakturaXl!;
        screen.Month = "2099-10";
        await screen.LoadKsef();
        var row = Assert.Single(screen.Ksef);
        Assert.Contains("KSEF/1/2099 · Dostawca z KSeF", row.Text);
        Assert.Equal("Pozostałe wydatki", row.Kpir.Label);
        row.Kpir = FakturaXlKsefRow.KpirKinds[1];
        await screen.AddToCosts(row);
        Assert.Equal((900L, 0), Assert.Single(api.FxlAdded));
        Assert.True(row.Added); Assert.False(row.CanAdd);
        Assert.Contains("towary handlowe", model.Message);
        await screen.AddToCosts(row);
        Assert.Single(api.FxlAdded); // drugi raz nie wysyłamy
    }

    [Fact]
    public async Task FakturaXl_WithoutEditRightsCannotFetch()
    {
        var model = await TableViewTests.Open(new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] });
        await model.OpenFakturaXl();
        Assert.False(model.FakturaXl!.CanImport); Assert.False(model.FakturaXl.CanFetch);
    }
}
