using System.Security.Cryptography;
using System.Text;
using Avalonia.Controls;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-096 §3: ekran RAPORTY → „VAT-UE” — miesiąc, wiersze i dokumenty, decyzje z powodem, warunki wytworzenia, zapis w Raporty\VAT-UE
// i zachowanie tabeli Deklaracje. Atrapa API, dane fikcyjne.
public sealed class EuSummaryDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecEuSummaryTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> messages = [], questions = [], opened = [];
    private readonly EuSummaryFakeApi api = new();
    private bool answer = true;

    public EuSummaryDesktopTests() => DeclarationsViewModel.PendingDelay = TimeSpan.Zero;

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        DeclarationsViewModel.LauncherForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private EuSummaryViewModel Screen(bool canEdit = true, (int, int)? period = null)
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        DeclarationsViewModel.LauncherForTests.Value = opened.Add;
        return new(api, Guid.NewGuid(), "Firma: Test", canEdit, Run, messages.Add, today: new(2026, 11, 5), period: period)
        { Confirm = text => { questions.Add(text); return Task.FromResult(answer); } };
    }

    // Jak okno: błąd API to komunikat, nie wyjątek.
    private async Task Run(Func<Task> action)
    {
        try { await action(); }
        catch (ApiException error) { messages.Add(error.Message); }
    }

    [Fact]
    public async Task OpensPreviousMonth_ShowsContractorsAndDocuments_AndTakesOneMonthFromRange()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Equal((202610, "Pozycje: 2", "Informacja VAT-UE · październik 2026 · liczba pozycji: 2"), (api.Previews[0].Period, screen.CountText, screen.Header));
        Assert.Equal(("C — dostawa towarów", "DE", 1501L, 1500.6m, 2, "w pliku"), ((string?)screen.Rows[0].Cell("Part"), (string?)screen.Rows[0].Cell("CountryCode"),
            (long?)screen.Rows[0].Cell("Amount"), (decimal?)screen.Rows[0].Cell("Exact"), (int?)screen.Rows[0].Cell("Documents"), (string?)screen.Rows[0].Cell("State")));
        Assert.Equal((2, (int?)null), (screen.Documents.Length, screen.DocumentToOpen));
        screen.Current = screen.Rows[1];
        Assert.Equal((1, (int?)3), (screen.Documents.Length, screen.DocumentToOpen)); // jedyny dokument jest od razu zaznaczony
        Assert.Contains("Dostawa towarów do UE: w JPK_VAT 1", screen.Comparison[0].Text);
        Assert.EndsWith("— zgodnie.", screen.Comparison[0].Text);
        Assert.DoesNotContain("K_21", screen.Comparison[0].Text); // kod pola tylko w dymku
        Assert.Contains("K_21", screen.Comparison[0].Hint);

        await screen.Period.SetRange(202609, 202609);
        Assert.Equal(202609, api.Previews[^1].Period);
        var ranged = Screen(period: (202601, 202603));
        await ranged.Load();
        Assert.Equal(202603, api.Previews[^1].Period);
    }

    [Fact]
    public async Task Decisions_RequireReason_AndCellExcludesOrRestores()
    {
        var screen = Screen();
        await screen.Load();
        Assert.False(screen.CanExclude);
        screen.Marked = [.. screen.Documents];
        Assert.Equal((true, false, false), (screen.CanExclude, screen.CanInclude, screen.CanForget));
        await screen.Exclude();
        Assert.Empty(api.Decisions);
        Assert.Contains("Wpisz powód", messages[^1]);
        screen.Reason = " zwolniona w kraju nabywcy ";
        await screen.Exclude();
        Assert.Equal([new(1, EuSummaryParts.Supply, false, "zwolniona w kraju nabywcy", null), new(2, EuSummaryParts.Supply, false, "zwolniona w kraju nabywcy", null)], api.Decisions[0].Items);
        Assert.Equal(("", "nie wykazano", 2, true, true), (screen.Reason, (string?)screen.Current!.Cell("State"), screen.Marked.Count, screen.CanInclude, screen.CanForget));

        // Komórka: pusty powód przywraca dokument, wpisany — wyłącza; wersja decyzji idzie z ekranu.
        await screen.WriteCell(screen.Documents[0], "Reason", "");
        Assert.Equal(new(1, EuSummaryParts.Supply, null, null, "v1"), api.Decisions[^1].Items.Single());
        await screen.WriteCell(screen.Documents[0], "Reason", " pomyłka ");
        Assert.Equal(new(1, EuSummaryParts.Supply, false, "pomyłka", null), api.Decisions[^1].Items.Single());
        var count = api.Decisions.Count;
        await screen.WriteCell(screen.Documents[0], "Reason", "pomyłka"); // bez zmiany
        await Screen(canEdit: false).WriteCell(screen.Documents[0], "Reason", "x");
        Assert.Equal(count, api.Decisions.Count);
        Assert.Empty(screen.CellStates);
    }

    [Fact]
    public async Task Generate_NeedsInstructions_SavesInOwnFolder_AndAsksBeforeReplacing()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Contains("pouczenie", screen.GenerateHint);
        await screen.Generate();
        Assert.Empty(api.Generated);
        screen.InstructionsAccepted = true;
        api.Pending = 2;
        await screen.Generate();
        var folder = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "VAT-UE");
        var first = Path.Combine(folder, "VAT-UE-1.xml");
        Assert.True(File.Exists(first));
        Assert.Equal((3, "odcisk", true, false), (api.Generated.Count, api.Generated[0].Fingerprint, api.Generated[0].InstructionsAccepted, api.Generated[0].ReplaceUnsent));
        Assert.Single(api.Generated.Select(x => x.OperationId).Distinct());
        Assert.Equal((DeclarationFields.FilePath, first), (api.Fields[0].Field, api.Fields[0].Value));
        Assert.Contains("Strona wysyłki MF", screen.ResultText);
        Assert.False(screen.InstructionsAccepted); // każdy plik wymaga potwierdzenia

        (screen.InstructionsAccepted, answer) = (true, false);
        await screen.Generate();
        Assert.Contains("Zastąpić", Assert.Single(questions));
        Assert.True(File.Exists(first));
        answer = true;
        await screen.Generate();
        Assert.Equal((false, true), (File.Exists(first), File.Exists(Path.Combine(folder, "VAT-UE-2.xml"))));

        EuSummaryViewModel.OpenUploadPage(); screen.OpenFolder();
        Assert.Equal([EuSummaryForms.UploadPage, folder], opened);
    }

    [Fact]
    public async Task ErrorsStopFile_EmptyMonthHasNothingToFile_CorrectionShowsFiledFiles()
    {
        api.Errors = ["Kontrahent A, dokument FV 1: kontrahent nie ma numeru VAT UE."];
        var screen = Screen();
        await screen.Load();
        Assert.Equal((EuSummaryViewModel.RemarksTab, false, false), (screen.Tab, screen.NeedsInstructions, screen.CanGenerate));
        Assert.Contains("Do poprawy: 1", screen.FooterText);

        (api.Errors, api.Empty) = ([], true);
        await screen.Period.SetRange(202608, 202608);
        Assert.Equal(("", "Za ten miesiąc nie ma czego składać."), (screen.CountText == "Pozycje: 0" ? "" : screen.CountText, screen.GenerateHint));
        Assert.Contains("informacji za ten miesiąc się nie składa", screen.Header);

        api.Filed = ["VAT-UE/2026/08"];
        await screen.Calculate();
        Assert.Contains("korekta nie jest potrzebna", screen.Header);
        api.Empty = false;
        await screen.Calculate();
        Assert.StartsWith("Korekta VAT-UEK · sierpień 2026", screen.Header);
        Assert.Contains("złożono: VAT-UE/2026/08", screen.Header);
        Assert.False(Screen(canEdit: false).CanGenerate);
    }

    [Fact]
    public async Task DeclarationsTable_UsesOwnFolder_AndDoesNotOfferJpkGateway()
    {
        var file = Encoding.UTF8.GetBytes("<Deklaracja xmlns=\"http://crd.gov.pl/wzor/2021/01/12/10293/\"/>");
        var item = EuSummaryFakeApi.Declaration(7, EuSummaryForms.Correction, "korekta.xml", Convert.ToHexString(SHA256.HashData(file))) with { FileAvailable = true, ReferenceNumber = "abc" };
        var row = new DeclarationRow(item);
        Assert.Equal(("korekta", (string?)null), ((string?)row.Cell("Purpose"), (string?)row.Cell("Gateway")));
        api.Stored.Add(item);
        Screen(); // katalog i otwieranie plików testu
        var declarations = new DeclarationsViewModel(api, Guid.NewGuid(), "Firma: Test", true, Run, messages.Add);
        await declarations.Load();
        declarations.Selected = declarations.Rows[0];
        var folder = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "VAT-UE");
        Assert.Equal((false, folder), (declarations.CanOpenSubmission, declarations.Folder));

        // Plik dodany spoza programu trafia do katalogu VAT-UE; usunięcie deklaracji kasuje go tylko stamtąd.
        await declarations.AddFromFile("korekta.xml", file, null, true);
        Assert.Equal(Path.Combine(folder, "korekta.xml"), api.Added.Single().FilePath);
        Assert.True(File.Exists(Path.Combine(folder, "korekta.xml")));
        Assert.Single(DeclarationsViewModel.RemoveLocalFiles(item, "Firma: Test").Removed);
        Assert.False(File.Exists(Path.Combine(folder, "korekta.xml")));
    }
}

public sealed class EuSummaryFakeApi : IVatowiecApiClient
{
    public readonly List<EuSummaryRequest> Previews = [], Generated = [];
    public readonly List<EuSummaryDecisionRequest> Decisions = [];
    public readonly List<DeclarationFieldRequest> Fields = [];
    public readonly List<DeclarationAddRequest> Added = [];
    public readonly List<DeclarationResponse> Stored = [];
    public string[] Errors = [], Filed = [];
    public bool Empty;
    public int Pending;
    private int files;
    private readonly Dictionary<(int, string), EuSummaryDecision> decisions = [];

    public static DeclarationResponse Declaration(int id, string form, string file, string? sha = null, int period = 202610) => new(id, form, "5", period,
        1, $"{form}/{id}", "0000000000", "1271", "VATowiec", false, file, null, "PC", sha, 10, null, "Tester", DateTimeOffset.UnixEpoch, DeclarationStatuses.Created, null, null, null, null,
        null, null, null, null, null, null, null, null, null, null, null, null, null, true, "AAAAAAAAAAE=");

    private EuSummaryDocument Document(int id, string part, decimal amount)
    {
        var chosen = decisions.GetValueOrDefault((id, part));
        return new(id, part, $"FV {id}", new(2026, 10, id), amount, chosen?.IsIncluded == false ? EuSummaryStates.Excluded : EuSummaryStates.InFile, null, chosen?.IsIncluded, chosen?.Reason, chosen is null ? null : "v1");
    }

    public Task<EuSummaryPreviewResponse> EuSummaryPreview(Guid companyId, EuSummaryRequest value)
    {
        Previews.Add(value);
        EuSummaryDocument[] supply = [Document(1, EuSummaryParts.Supply, 1000.3m), Document(2, EuSummaryParts.Supply, 500.3m)];
        var included = supply.Where(x => x.State == EuSummaryStates.InFile).ToArray();
        EuSummaryRow[] rows = Empty ? [] : [
            new("C|DE", EuSummaryParts.Supply, "DE", "123456789", false, 5, "Kontrahent A", included.Sum(x => x.Amount), included.Length == 0 ? null : (long)Math.Round(included.Sum(x => x.Amount)), null,
                included.Length == 0 ? EuSummaryStates.Excluded : EuSummaryStates.InFile, null, supply),
            new("E|FR", EuSummaryParts.Service, "FR", "12345678901", false, 6, "Kontrahent B", 200m, 200, null, EuSummaryStates.InFile, null, [Document(3, EuSummaryParts.Service, 200m)])];
        return Task.FromResult(new EuSummaryPreviewResponse(value.Period, Empty ? null : Filed.Length > 0 ? EuSummaryForms.Correction : EuSummaryForms.Summary, Filed.Length > 0 ? 1 : null, Filed, rows,
            Empty ? [] : [new("K_21", "Dostawa towarów do UE", 1501, 1501, null)], rows.Length, Stored.Count, Errors, [], Errors.Length > 0 || Empty ? null : "odcisk"));
    }

    public Task<EuSummaryGenerateResponse> GenerateEuSummary(Guid companyId, EuSummaryRequest value)
    {
        Generated.Add(value);
        if (Pending-- > 0) throw new ApiException(409, "Przygotowuję bazę plików za rok 2026.") { Code = "file_store_pending" };
        if (Stored.Count > 0 && !value.ReplaceUnsent) throw new ApiException(409, "Jest niewysłany plik. Zastąpić go nowym?") { Code = "eu_summary_unsent_exists" };
        Stored.Clear();
        var content = Encoding.UTF8.GetBytes($"<Deklaracja>{++files}</Deklaracja>");
        var saved = Declaration(files, EuSummaryForms.Summary, $"VAT-UE-{files}.xml", Convert.ToHexString(SHA256.HashData(content)), value.Period);
        Stored.Add(saved);
        return Task.FromResult(new EuSummaryGenerateResponse(saved, saved.FileName!, Convert.ToBase64String(content), []));
    }

    public Task DecideEuSummary(Guid companyId, EuSummaryDecisionRequest value)
    {
        Decisions.Add(value);
        foreach (var x in value.Items)
            if (x.IsIncluded is null) decisions.Remove((x.DocumentId, x.Part)); else decisions[(x.DocumentId, x.Part)] = x;
        return Task.CompletedTask;
    }

    public Task<DeclarationResponse[]> Declarations(Guid companyId) => Task.FromResult(Stored.ToArray());
    public Task<DeclarationResponse> AddDeclaration(Guid companyId, DeclarationAddRequest value) { Added.Add(value); return Task.FromResult(Stored[0]); }
    public Task<DeclarationResponse> WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value) { Fields.Add(value); return Task.FromResult<DeclarationResponse>(null!); }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg): menu, tabela, decyzja, uwagi, dokument i powrót.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task EuSummary_MenuTablesDecisionAndClose_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "ViewDocuments", "EditDocuments"] };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenEuSummary();
            var rows = await Shown<ListBox>(window, "EuSummaryRows");
            await Until(() => rows.ItemCount == 2);
            var screen = model.EuSummary!;
            var documents = await Shown<ListBox>(window, "EuSummaryDocumentRows");
            Assert.False(Find<Button>(window, "EuSummaryPeriodFrom").IsVisible);
            Assert.False(Find<Button>(window, "EuSummaryGenerate").IsEffectivelyEnabled);
            Snapshot(window, "vat-ue");
            documents.SelectAll();
            await Until(() => screen.Marked.Count == 2);
            screen.Reason = "zwolniona w kraju nabywcy";
            await Until(() => Find<Button>(window, "EuSummaryExclude").IsEffectivelyEnabled);
            Click(window, "EuSummaryExclude");
            await Until(() => api.Eu.Decisions.Count == 1 && (string?)screen.Current?.Cell("State") == "nie wykazano");
            screen.Tab = EuSummaryViewModel.RemarksTab;
            await Shown<ScrollViewer>(window, "EuSummaryRemarks");
            screen.InstructionsAccepted = true;
            await Until(() => Find<Button>(window, "EuSummaryGenerate").IsEffectivelyEnabled);
            Snapshot(window, "vat-ue-uwagi");
            Click(window, "EuSummaryClose");
            await Until(() => model.IsDashboard);
        });
    }

    private sealed partial class FakeApi
    {
        public readonly EuSummaryFakeApi Eu = new();
        public Task<EuSummaryPreviewResponse> EuSummaryPreview(Guid companyId, EuSummaryRequest value) => Eu.EuSummaryPreview(companyId, value);
        public Task DecideEuSummary(Guid companyId, EuSummaryDecisionRequest value) => Eu.DecideEuSummary(companyId, value);
    }
}
