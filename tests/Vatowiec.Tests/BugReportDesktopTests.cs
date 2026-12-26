using System.Text.Json;
using Avalonia.Controls;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using Vatowiec.SharedContracts.BugReports;
using Vatowiec.SharedContracts.Diagnostics;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-090, krok 3: skąd otwiera się „Zgłoś błąd”, co trafia do zgłoszenia i zatwierdzanie podglądu. Wyłącznie dane fikcyjne.
public sealed partial class DesktopTests
{
    private const string ReportCorrelation = "0HNABCDEFGH12:00000007";
    private static ApiException ServerFailure(string message = "Baza danych firmy Przykład Testowy nie odpowiedziała.") =>
        new(503, message) { Code = "database_timeout", CorrelationId = ReportCorrelation, Operation = "GET /api/v1/companies/{companyId}" };

    private sealed partial class FakeApi
    {
        public ServerAboutResponse? AboutData;
        public Exception? AboutError;
        public ServerErrorResponse? ServerErrorData;
        public List<string> ServerErrorReads { get; } = [];
        public int AboutReads;
        public ProductVersionInfo? ServerVersion { get; set; }
        public Task<ServerAboutResponse> About() { AboutReads++; return AboutError != null ? throw AboutError : AboutData != null ? Task.FromResult(AboutData) : throw new NotSupportedException(); }
        public Task<CompanyDatabaseVersionResponse> CompanyAbout(Guid companyId) => Task.FromResult(new CompanyDatabaseVersionResponse(companyId, "20261220080000_LegacyImportAdr080"));
        public Task<ServerErrorResponse> ServerError(string correlationId)
        { ServerErrorReads.Add(correlationId); return ServerErrorData != null ? Task.FromResult(ServerErrorData) : throw new ApiException(404, "Brak opisu."); }
    }

    public static TheoryData<Exception, bool> ReportableErrors => new()
    {
        { ServerFailure(), true },
        { new ApiException(502, "API zwróciło nieprawidłową odpowiedź."), true },
        { new JsonException("tekst"), true },
        { new ApiException(409, "Dane zmieniły się."), false },
        { new ApiException(400, "Sprawdź dane."), false },
        { new HttpRequestException("brak połączenia"), false },
        { new TaskCanceledException(), false }
    };

    [Theory]
    [MemberData(nameof(ReportableErrors))]
    public async Task ReportButton_IsShownOnlyForErrorsOfProgram_UntilNextMessage(Exception error, bool expected)
    {
        var api = new FakeApi { ProfileError = error };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary");
        model.SelectedCompany = model.Companies[0];
        Assert.False(model.CanReportError);
        await model.OpenCompany();
        Assert.NotEmpty(model.Message);
        Assert.Equal(expected, model.CanReportError);

        api.ProfileError = null;
        await model.OpenCompany();
        Assert.False(model.CanReportError);
        // Z menu POMOC: bez opisu dawnego błędu.
        Assert.False(model.CreateBugReport(fromMessage: false).HasErrorMessage);
    }

    [Fact]
    public async Task UnexpectedError_IsReportable_AndItsTextNeverReachesReport()
    {
        using var model = new MainViewModel(_ => new FakeApi());
        try { throw new InvalidOperationException("Faktura FV/1/2026 NIP 0000000019 Przykład Testowy"); }
        catch (InvalidOperationException error) { model.ReportUnexpectedError(error); }
        Assert.True(model.CanReportError);
        var form = model.CreateBugReport(fromMessage: true);
        form.ReportTitle = "Nieoczekiwany błąd"; form.Description = "Błąd po otwarciu ekranu."; form.IncludeErrorMessage = true;
        await form.Load();
        Assert.Contains("System.InvalidOperationException", form.CopyText);
        Assert.Contains("DesktopTests.UnexpectedError_IsReportable_AndItsTextNeverReachesReport", form.CopyText);
        foreach (var secret in new[] { "FV/1/2026", "0000000019", "Przykład" }) Assert.DoesNotContain(secret, form.CopyText);
    }

    [Fact]
    public async Task ReportFromMessage_HasServerDetails_ButNoCompanyUserOrAddress()
    {
        var api = new FakeApi
        {
            ProfileError = ServerFailure(),
            AboutData = new("0.1.3", 3, DateTime.UtcNow, "20261219120000_JpkDefinitionsAdr089", new string('a', 40), ProductVersionInfo.Release),
            ServerErrorData = new(ReportCorrelation, DateTimeOffset.UnixEpoch.AddYears(56), "GET /api/v1/companies/{companyId}", ["Microsoft.Data.SqlClient.SqlException"], -2,
                [new("Vatowiec.Core.Infrastructure.Persistence.CompanyDatabaseResolver.Resolve", "src/Modules/Core/Infrastructure/Persistence/CompanyDatabaseResolver.cs", 12)])
        };
        using var model = new MainViewModel(_ => api) { UserName = "jtestowy" };
        await model.Login("temporary");
        var company = model.Companies[0];
        model.SelectedCompany = company;
        await model.OpenCompany();
        var form = model.CreateBugReport(fromMessage: true);
        Assert.Equal(0, api.AboutReads); // samo otwarcie formularza o nic nie pyta
        await form.Load();
        Assert.Equal([ReportCorrelation], api.ServerErrorReads);

        form.ReportTitle = $"Błąd firmy {company.Name}";
        form.Description = $"Użytkownik JTESTOWY w firmie {company.Name.ToUpperInvariant()} na serwerze localhost.";
        Assert.Equal("Błąd firmy [nazwa]", form.Preview.Title);
        Assert.Contains("Użytkownik [nazwa] w firmie [nazwa] na serwerze [nazwa].", form.Preview.Body);
        foreach (var secret in new[] { company.Name, company.CompanyId.ToString(), "jtestowy", "localhost", Environment.MachineName })
            Assert.DoesNotContain(secret, form.CopyText, StringComparison.OrdinalIgnoreCase);

        var error = form.Report["diagnostics"]!["error"]!;
        Assert.Equal("database_timeout", error["code"]!.GetValue<string>());
        Assert.Equal(-2, error["sqlNumber"]!.GetValue<int>());
        Assert.Equal(ReportCorrelation, error["correlationId"]!.GetValue<string>());
        Assert.Contains("CompanyDatabaseResolver.cs:12", form.Preview.Body);
        Assert.Contains("| 0.1.3 (aaaaaaa) | 3 | database_timeout |", form.Preview.Body);
        Assert.Empty(BugReportSchema.Validate(form.Report));
        Assert.StartsWith("**Miejsce w programie:** Wybór firmy\n\n**Formularz otwarto przez:** przycisk przy komunikacie o błędzie\n\n", form.Preview.Body);
        // Treść komunikatu tylko na wyraźne życzenie.
        Assert.True(form.HasErrorMessage); Assert.False(form.IncludeErrorMessage);
        Assert.DoesNotContain("nie odpowiedziała", form.CopyText);
        form.IncludeErrorMessage = true;
        Assert.Contains("nie odpowiedziała", form.CopyText);
    }

    // Polecenie właściciela 2026-12-26: zgłoszenie samo mówi, którędy użytkownik doszedł do błędu — z samych nazw programu.
    [Fact]
    public async Task Report_FillsStepsFromTrail_AndOffersShownErrorMessage()
    {
        var api = new FakeApi { ProfileError = new ApiException(409, "Nie można otworzyć firmy Przykład Testowy.") };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        await model.Login("temporary"); model.SelectedCompany = model.Companies[0];
        model.Trail.Action(ReportTrail.Button("Otwórz (Ctrl+O)")!);
        await model.OpenCompany();
        var form = model.CreateBugReport(fromMessage: false);
        Assert.True(form.HasTrail); Assert.False(form.HasUnsavedText); // samych kroków z programu nie szkoda stracić
        Assert.EndsWith("Wybór firmy\n3. Przycisk „Otwórz”\n4. " + ReportTrail.ErrorShown, form.Steps);
        await form.Load(); form.ReportTitle = "Firma się nie otwiera"; form.Description = "Po wybraniu firmy jest czerwony komunikat.";
        Assert.Contains("3. Przycisk „Otwórz”", form.Preview.Body); Assert.Empty(BugReportSchema.Validate(form.Report)); Assert.False(form.HasSuspicious);
        // Treść zwykłego komunikatu też można dołączyć, ale nigdy sama z siebie.
        Assert.True(form.HasErrorMessage); Assert.False(form.IncludeErrorMessage); Assert.DoesNotContain("Nie można otworzyć", form.CopyText);
        form.Steps = ""; Assert.DoesNotContain("Przycisk", form.Preview.Body);
    }

    [Fact]
    public void Trail_KeepsLastSteps_AndRejectsCaptionsWithData()
    {
        var trail = new ReportTrail();
        for (var i = 0; i < 40; i++) { trail.Place(i % 2 == 0 ? "Pulpit" : "DOKUMENTY → Dokumenty"); trail.Error("ten sam"); trail.Error("ten sam"); }
        Assert.Equal(ReportTrail.Limit, trail.Text.Split('\n').Length); Assert.DoesNotContain(ReportTrail.ErrorShown, trail.Text);
        trail.Action("Przycisk „Zapisz”"); trail.Error("ten sam"); Assert.EndsWith(ReportTrail.ErrorShown, trail.Text);
        Assert.Equal("Przycisk „Zapisz”", ReportTrail.Button("Zapisz (Ctrl+S)")); Assert.Equal("Przycisk „Wizualizacja PDF”", ReportTrail.Button("Wizualizacja PDF (3)"));
        foreach (var label in new[] { null, "", "▾", "◀", "FV 1/2026", "31" }) Assert.Null(ReportTrail.Button(label));
        Assert.Equal("Zmiana w kolumnie „Kod”", ReportTrail.Cell("Code", "Kod")); Assert.DoesNotContain("Poufne", ReportTrail.Cell("Own:x", "Poufne"));
    }

    [Fact]
    public async Task ReportForm_WorksBeforeLogin_AndWithLastKnownServer()
    {
        var api = new FakeApi { ServerVersion = new("0.1.2", 2, null), AboutError = new HttpRequestException() };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        var offline = model.CreateBugReport(fromMessage: false);
        await offline.Load();
        Assert.Equal("Login", offline.Report["diagnostics"]!["screen"]!.GetValue<string>());
        Assert.StartsWith("**Miejsce w programie:** Ekran logowania\n\n**Formularz otwarto przez:** ekran logowania\n\n", offline.Preview.Body);
        Assert.Null(offline.Report["diagnostics"]!["server"]);
        Assert.Equal(0, api.AboutReads);

        await model.Login("temporary");
        var failing = model.CreateBugReport(fromMessage: false);
        await failing.Load();
        Assert.Equal(1, api.AboutReads);
        Assert.Equal("last-known", failing.Report["diagnostics"]!["server"]!["source"]!.GetValue<string>());
        await model.Logout();
        var after = model.CreateBugReport(fromMessage: false);
        await after.Load();
        Assert.Equal("0.1.2", after.Report["diagnostics"]!["server"]!["version"]!.GetValue<string>());
    }

    private static BugReportViewModel ReportForm(params string[] known) =>
        new(new(new("0.1.3", 3, null, new string('b', 40)), "Kpir", null, known, null, () => Task.FromResult(new BugReportServerInfo())));

    [Fact]
    public async Task Approval_IsRequired_AndLostAfterEveryChangeOfPublishedText()
    {
        var form = ReportForm();
        string? clipboard = null;
        form.CopyToClipboard = text => { clipboard = text; return Task.FromResult(true); };
        await form.Load();
        Assert.True(form.HasProblems); Assert.False(form.CanApprove);
        form.Approved = true;
        Assert.False(form.Approved);

        form.ReportTitle = "Pulpit nie działa"; form.Description = "Pulpit jest pusty po otwarciu.";
        Assert.False(form.HasProblems);
        await form.Copy();
        Assert.Null(clipboard); // bez zatwierdzenia nic nie wychodzi
        form.Approved = true;
        Assert.True(form.CanCopy);
        await form.Copy();
        Assert.Equal(form.Preview.Title + "\n\n" + form.Preview.Body, clipboard);
        Assert.False(form.HasUnsavedText);

        Action[] changes =
        [
            () => form.ReportTitle += "!", () => form.Description += " Zawsze.", () => form.Steps = "1. Otwórz firmę.", () => form.Expected = "Widać kafelki.",
            () => form.IncludeDiagnostics = false
        ];
        foreach (var change in changes)
        {
            form.Approved = true;
            Assert.True(form.Approved);
            change();
            Assert.False(form.Approved); Assert.False(form.CanCopy); Assert.True(form.HasUnsavedText);
        }
        Assert.DoesNotContain("diagnostics", form.Report.Select(x => x.Key));
    }

    [Fact]
    public async Task Text_IsAnonymizedInPreview_AndSuspiciousPartsAreReplacedOnRequest()
    {
        var form = ReportForm("Przykład Testowy");
        await form.Load();
        form.ReportTitle = "Błąd faktury NIP 000-000-00-19";
        form.Description = "Faktura FV/12/2026 na 1\u00a0234,56 zł dla Przykład Testowy, jan@przyklad.example";
        Assert.Equal("Błąd faktury NIP [numer]", form.Preview.Title);
        Assert.Contains("dla [nazwa], [e-mail]", form.Preview.Body);
        Assert.Contains("3", form.ReplacedText);
        Assert.Contains("„FV/12/2026”", form.SuspiciousHint); Assert.Contains("„1 234,56 zł”", form.SuspiciousHint);
        Assert.True(form.CanApprove); // decyzja należy do użytkownika
        form.ReplaceSuspicious();
        Assert.False(form.HasSuspicious);
        Assert.Contains("Faktura [numer dokumentu] na [kwota] dla [nazwa], [e-mail]", form.Preview.Body);
    }

    [Fact]
    public async Task FailedCopy_KeepsText()
    {
        var form = ReportForm();
        form.CopyToClipboard = _ => Task.FromResult(false);
        await form.Load();
        form.ReportTitle = "Pulpit nie działa"; form.Description = "Pulpit jest pusty po otwarciu."; form.Approved = true;
        await form.Copy();
        Assert.Contains("Nie udało się skopiować", form.Status);
        Assert.True(form.HasUnsavedText); Assert.True(form.Approved);
        Assert.True(form.Operations[^1].IsClose);
    }

    [RealSecurityUiFact]
    public Task BugReportWindow_BindsToModel_InRealWindow()
    {
        var api = new FakeApi { ProfileError = ServerFailure(), AboutData = new("0.1.3", 3, null, null) };
        return InRealWindow(api, "operator", async (window, model) =>
        {
            Assert.False(Find<Button>(window, "ReportShownError").IsEffectivelyVisible);
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await Until(() => Find<Button>(window, "ReportShownError").IsEffectivelyVisible);
            Snapshot(window, "komunikat-zglos-blad");
            var form = new BugReportWindow(model.CreateBugReport(fromMessage: true));
            form.Show(window);
            var view = (BugReportViewModel)form.DataContext!;
            await Until(() => !view.IsLoading && view.DiagnosticLines.Length > 0);
            Find<TextBox>(form, "BugReportTitle").Text = "Błąd przy otwieraniu firmy";
            Find<TextBox>(form, "BugReportDescription").Text = "Po wybraniu firmy pojawia się komunikat. Faktura FV/12/2026, NIP 000-000-00-19.";
            await Until(() => Find<TextBox>(form, "BugReportPreviewBody").Text?.Contains("NIP [numer]", StringComparison.Ordinal) == true);
            Assert.False(Find<Button>(form, "BugReportCopy").IsEffectivelyEnabled);
            Find<CheckBox>(form, "BugReportApproved").IsChecked = true;
            await Until(() => Find<Button>(form, "BugReportCopy").IsEffectivelyEnabled);
            Snapshot(form, "zglos-blad");
            Find<TextBox>(form, "BugReportTitle").Text = "Inny tytuł zgłoszenia";
            await Until(() => Find<CheckBox>(form, "BugReportApproved").IsChecked == false);
            Assert.False(Find<Button>(form, "BugReportCopy").IsEffectivelyEnabled);
            // Zamknięcie z wpisaną treścią wymaga potwierdzenia.
            Click(form, "BugReportClose");
            await Until(() => form.OwnedWindows.Count == 1);
            Click((Window)form.OwnedWindows[0], "ConfirmAdministration");
            await Until(() => !form.IsVisible);
        });
    }

    private sealed class ScriptedSender(params BugReportSendResult[] answers) : IBugReportSender
    {
        private int next;
        public Task<BugReportSendResult> Send(System.Text.Json.Nodes.JsonObject report) => Task.FromResult(answers[next++]);
    }

    [RealSecurityUiFact]
    public Task BugReportWindow_SendsAndShowsIssue_InRealWindow() => InRealWindow(new FakeApi(), "operator", async (window, _) =>
    {
        var sender = new ScriptedSender(new(BugReportSendStatus.Unknown), new(BugReportSendStatus.Created, 12, "https://github.com/proba/Zgloszenia/issues/12"));
        var form = new BugReportWindow(new(new(new("0.1.3", 3, null, new string('b', 40)), "Kpir", null, [], null, () => Task.FromResult(new BugReportServerInfo()), sender)));
        form.Show(window);
        var view = (BugReportViewModel)form.DataContext!;
        await Until(() => !view.IsLoading && view.DiagnosticLines.Length > 0);
        Find<TextBox>(form, "BugReportTitle").Text = "Pulpit nie działa";
        Find<TextBox>(form, "BugReportDescription").Text = "Pulpit jest pusty po otwarciu firmy.";
        Assert.False(Find<Button>(form, "BugReportSend").IsEffectivelyEnabled);
        Find<CheckBox>(form, "BugReportApproved").IsChecked = true;
        await Until(() => Find<Button>(form, "BugReportSend").IsEffectivelyEnabled);
        Click(form, "BugReportSend");
        await Until(() => view.IsUnsettled);
        await Until(() => !Find<TextBox>(form, "BugReportTitle").IsEffectivelyEnabled);
        Assert.True(Find<Button>(form, "BugReportSendAsNew").IsEffectivelyEnabled);
        Snapshot(form, "zglos-blad-nieustalony");
        Click(form, "BugReportSend");
        await Until(() => view.HasIssue);
        await Until(() => Find<HyperlinkButton>(form, "BugReportIssue").IsEffectivelyVisible);
        Assert.Equal(view.IssueUrl, Find<HyperlinkButton>(form, "BugReportIssue").NavigateUri);
        Assert.Equal(BugReportViewModel.PrivacyUrl, Find<HyperlinkButton>(form, "BugReportPrivacy").NavigateUri);
        Assert.False(Find<Button>(form, "BugReportSend").IsEffectivelyEnabled);
        Snapshot(form, "zglos-blad-wyslany");
        form.Close();
        await Until(() => !form.IsVisible); // po wysłaniu bez pytania o utratę treści
    });
}
