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
        Assert.Contains("Są już w dokumentach i mają własną treść: 1", screen.PreviewText);
        Assert.Contains("(zmieniony w VATowcu)", screen.Rows[1].Text);
        Assert.Contains("Koszt · FZ 9/2099 · Fikcyjny Dostawca", screen.Rows[2].Text);
        // Pytanie o dokument, który już jest: rezygnacja niczego nie zapisuje, „Zostaw” zapisuje resztę, „Zastąp” wysyła zgodę.
        var prompts = new Answers(null, 0); model.AdministrationPrompts = prompts;
        await screen.Save();
        Assert.Null(api.FxlSaved); Assert.True(screen.HasPreview);
        Assert.Contains("FV 2/10/2099 — Fikcyjny Nabywca: zmieniony w VATowcu", prompts.Text);
        await screen.Save();
        Assert.Equal(["zgoda-7"], api.FxlAgreements);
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

// Kolejne odpowiedzi na pytania programu; null — „Anuluj”.
internal sealed class Answers(params int?[] answers) : IAdministrationPrompts
{
    private int next;
    public string Text { get; private set; } = "";
    public Task<bool> Confirm(string text) => Task.FromResult(true);
    public Task<int?> Choose(string text, string[] options) { Text = text; return Task.FromResult(answers[next++]); }
    public Task<TemporaryPasswordChoice?> ChooseTemporaryPassword(string action, string description) => Task.FromResult<TemporaryPasswordChoice?>(null);
    public Task ShowTemporaryPassword(string login, string password, bool generated) => Task.CompletedTask;
}
