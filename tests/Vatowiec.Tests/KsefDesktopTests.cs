using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-055: Ustawienia firmy → KSeF (atrapa DesktopTests.FakeApi).
public sealed partial class DesktopTests
{
    [Fact]
    public async Task KsefSettings_SaveTokenOnceThenSettingsOnly_ConfirmDelete()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations"] };
        using var model = await Open(api); await model.OpenDataPortSettings();
        Assert.True(model.CompanyIntegrations!.CanManageKsef);
        Assert.Contains("Brak certyfikatu i tokenu KSeF", model.CompanyIntegrations!.KsefStatus);
        Assert.Equal(("Production", "60", "2026-02-01"), (model.CompanyIntegrations!.KsefEnvironment.Code, model.CompanyIntegrations!.KsefInterval, model.CompanyIntegrations!.KsefDownloadFrom));

        model.CompanyIntegrations!.KsefInterval = "abc";
        await model.CompanyIntegrations!.SaveKsefSettings("token-fikcyjny");
        Assert.Empty(api.KsefSaves);
        model.CompanyIntegrations!.KsefInterval = "30"; model.CompanyIntegrations!.KsefEnabled = true; model.CompanyIntegrations!.KsefEnvironment = CompanyIntegrationsViewModel.KsefEnvironments[2];
        await model.CompanyIntegrations!.SaveKsefSettings("token-fikcyjny");
        var saved = Assert.Single(api.KsefSaves);
        Assert.Equal(("Test", "token-fikcyjny", 30, true, new DateOnly(2026, 2, 1)), (saved.Environment, saved.Token, saved.IntervalMinutes, saved.IsEnabled, saved.DownloadFrom!.Value));
        Assert.Contains("Token zapisany", model.CompanyIntegrations!.KsefStatus);
        Assert.Contains("co 30 min", model.CompanyIntegrations!.KsefStatus);
        Assert.DoesNotContain("token-fikcyjny", model.CompanyIntegrations!.KsefStatus + model.Message);

        // ADR-099 §4: wysyłka domyślnie wyłączona, włącza ją dopiero użytkownik.
        Assert.False(saved.SendingEnabled); Assert.Contains("Wysyłka faktur do KSeF wyłączona", model.CompanyIntegrations!.KsefStatus);
        model.CompanyIntegrations!.KsefSending = true;
        await model.CompanyIntegrations!.SaveKsefSettings("");
        Assert.True(api.KsefSaves[^1].SendingEnabled); Assert.Contains("Wysyłka faktur do KSeF włączona", model.CompanyIntegrations!.KsefStatus);
        Assert.Null(api.KsefSaves[^1].Token); // puste pole — token bez zmian
        await model.CompanyIntegrations!.DeleteKsefToken(); Assert.Equal(0, api.KsefDeletes); // bez potwierdzenia
        model.CompanyIntegrations!.RequestKsefDelete(); Assert.True(model.CompanyIntegrations!.ConfirmKsefDelete);
        await model.CompanyIntegrations!.DeleteKsefToken();
        Assert.Equal(1, api.KsefDeletes);
        Assert.Contains("Brak certyfikatu i tokenu KSeF", model.CompanyIntegrations!.KsefStatus);
    }

    [Fact]
    public async Task KsefSettings_ReadOnlyUserCannotSave()
    {
        var api = new FakeApi { Permissions = ["ViewProfile"] };
        using var model = await Open(api); await model.OpenDataPortSettings();
        Assert.False(model.CompanyIntegrations!.CanManageKsef);
        await model.CompanyIntegrations!.SaveKsefSettings("token-fikcyjny");
        Assert.Empty(api.KsefSaves);
    }

    // ADR-099 §1: ostrzeżenie o tokenie miesiąc przed końcem, jak przy certyfikacie; nieużywany token go nie ma.
    [Fact]
    public async Task KsefSettings_WarnsAboutEndingToken()
    {
        var today = DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow, PolishTime.Zone).DateTime);
        async Task<string> Status(DateOnly? validTo, bool certificate = false)
        {
            var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations"], KsefToken = (validTo, certificate) };
            using var model = await Open(api); await model.OpenDataPortSettings();
            return model.CompanyIntegrations!.KsefStatus;
        }
        Assert.Contains($"ważny do {today.AddDays(9):yyyy-MM-dd} — ⚠ zostało dni: 10, wygeneruj nowy", await Status(today.AddDays(9)));
        Assert.Contains("⚠ zostało dni: 1,", await Status(today)); // ostatni dzień jeszcze ważny
        Assert.Contains("⚠ stracił ważność, wygeneruj nowy", await Status(today.AddDays(-1)));
        var later = await Status(today.AddDays(60));
        Assert.Contains($"ważny do {today.AddDays(60):yyyy-MM-dd}", later); Assert.DoesNotContain("⚠", later);
        Assert.Contains("Data końca ważności jest nieznana", await Status(null));
        var unused = await Status(today.AddDays(-1), certificate: true);
        Assert.Contains("nieużywany", unused); Assert.DoesNotContain("⚠", unused);
    }

    // ADR-099: certyfikat z pliku — do .crt program prosi o .key, plik .p12 wystarcza sam.
    [Fact]
    public async Task Certificate_AsksForKeyOnlyWhenFileHasNone()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations"] };
        using var model = await Open(api); await model.OpenDataPortSettings();
        using var own = KsefCertificateTests.Create(true);
        var files = new Queue<byte[]?>([own.RawData, "klucz"u8.ToArray()]);
        model.FilePicker = _ => Task.FromResult(files.Dequeue() is { } file ? new FilePickResult(new("plik", file, null), null) : FilePickResult.Cancelled);
        var ksef = model.CompanyIntegrations!;
        await ksef.SaveKsefCertificate("hasło");
        Assert.Equal((2, "hasło"), (api.KsefCertificates.Single().Key!.Length / 2, api.KsefCertificates.Single().Password));
        Assert.Contains("Program loguje się certyfikatem", ksef.KsefStatus);
        Assert.Contains("⚠ zostało dni: 10", ksef.KsefStatus);

        files.Enqueue(own.Export(System.Security.Cryptography.X509Certificates.X509ContentType.Pkcs12, "x"));
        await ksef.SaveKsefCertificate(null);
        Assert.Null(api.KsefCertificates[1].Key);
        files.Enqueue(own.RawData); files.Enqueue(null); // rezygnacja przy wyborze klucza
        await ksef.SaveKsefCertificate(null);
        Assert.Equal(2, api.KsefCertificates.Count);

        ksef.RequestKsefCertificateDelete(); await ksef.DeleteKsefCertificate();
        Assert.Contains("Brak certyfikatu i tokenu KSeF", ksef.KsefStatus);
    }

    private sealed partial class FakeApi
    {
        private KsefSettingsResponse? ksef;
        public (DateOnly? ValidTo, bool Certificate) KsefToken
        {
            init => ksef = Ksef(Guid.Empty) with
            {
                TokenConfigured = true,
                TokenSavedAtUtc = DateTimeOffset.UtcNow,
                TokenValidTo = value.ValidTo,
                CertificateConfigured = value.Certificate,
                CertificateName = value.Certificate ? "Jan Fikcyjny" : null,
                CertificateValidToUtc = value.Certificate ? DateTimeOffset.UtcNow.AddDays(400) : null
            };
        }
        public List<SaveKsefSettingsRequest> KsefSaves { get; } = [];
        public int KsefDeletes { get; private set; }
        private KsefSettingsResponse Ksef(Guid companyId) => ksef ??= new(companyId, "Production", false, null, 60, false, new DateOnly(2026, 2, 1),
            null, null, null, null, true, null);
        public Task<KsefSettingsResponse> KsefSettings(Guid companyId) => Task.FromResult(ksef = Ksef(companyId) with { CompanyId = companyId });
        public Task<KsefSettingsResponse> SaveKsefSettings(Guid companyId, SaveKsefSettingsRequest value)
        {
            KsefSaves.Add(value);
            var current = Ksef(companyId);
            ksef = current with
            {
                Environment = value.Environment,
                IntervalMinutes = value.IntervalMinutes,
                IsEnabled = value.IsEnabled,
                DownloadFrom = value.DownloadFrom,
                SendingEnabled = value.SendingEnabled ?? current.SendingEnabled,
                TokenConfigured = current.TokenConfigured || value.Token != null,
                TokenSavedAtUtc = value.Token != null ? DateTimeOffset.UtcNow : current.TokenSavedAtUtc,
                RowVersion = Guid.NewGuid().ToString("N")
            };
            return Task.FromResult(ksef);
        }
        public List<SaveKsefCertificateRequest> KsefCertificates { get; } = [];
        public Task<KsefSettingsResponse> SaveKsefCertificate(Guid companyId, SaveKsefCertificateRequest value)
        {
            KsefCertificates.Add(value);
            return Task.FromResult(ksef = Ksef(companyId) with { CertificateConfigured = true, CertificateName = "Jan Fikcyjny", CertificateValidToUtc = DateTimeOffset.UtcNow.AddDays(9.5) });
        }
        public Task<KsefSettingsResponse> DeleteKsefCertificate(Guid companyId, DeleteKsefTokenRequest value) =>
            Task.FromResult(ksef = Ksef(companyId) with { CertificateConfigured = false, CertificateName = null, CertificateValidToUtc = null });
        public Task<KsefSettingsResponse> DeleteKsefToken(Guid companyId, DeleteKsefTokenRequest value)
        {
            KsefDeletes++;
            ksef = Ksef(companyId) with { TokenConfigured = false, TokenSavedAtUtc = null, NextRunAtUtc = null };
            return Task.FromResult(ksef);
        }
    }
}

// ADR-055: ekran DOKUMENTY → Faktury z KSeF (atrapa WorkspaceTestApi).
public sealed class KsefScreenTests
{
    [Fact]
    public async Task Ksef_ListsMonthSelectsMissingPreviewsAndAdds()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenKsef();
        var screen = Assert.IsType<KsefViewModel>(model.Ksef);
        Assert.True(model.IsKsefScreen); Assert.False(model.IsBrowsingWorkspace);
        Assert.Contains("nowych faktur sprzedaży 1, kosztów 2", screen.DownloadStatus);
        Assert.Equal(2, screen.Rows.Count);
        // ADR-057 krok 5: bieżący miesiąc według daty wystawienia, porcja 100 + 1.
        var first = api.KsefSearches[^1];
        Assert.Equal((TablePeriods.Issue, TablePeriods.Of(DateOnly.FromDateTime(DateTime.Today)), 101), (first.Period.DateKind, first.Period.From, first.Limit));
        Assert.Equal(("Buyer", "w dokumentach", "brak w dokumentach"), (api.KsefRole, screen.Rows[0].State, screen.Rows[1].State));
        Assert.Equal("FZ 9/2099", screen.Rows[1].Name);
        Assert.False(screen.CanAdd);

        screen.SelectMissing();
        Assert.Equal((false, true), (screen.Rows[0].Selected, screen.Rows[1].Selected));
        await screen.Preview();
        Assert.Contains("Nowe dokumenty: 1", screen.PreviewText);
        Assert.Equal("nowy dokument", screen.Rows[1].State);
        await screen.Add();
        Assert.Equal([12], Assert.Single(api.KsefAdded));
        Assert.Contains("Dodano do dokumentów: nowe 1, zastąpione 0", model.Message);
        Assert.DoesNotContain("uwagi", model.Message);
        // §10: faktura zapisana z błędem — podgląd opisuje problem przed dodaniem, wynik wskazuje, co poprawić.
        api.KsefAttention = "Wybierz stawkę w stopce VAT.";
        screen.SelectMissing();
        await screen.Preview();
        Assert.Contains("FZ 9/2099 — zapisze się z oznaczeniem „Wymaga uwagi”: Wybierz stawkę w stopce VAT.", screen.PreviewText);
        await screen.Add();
        Assert.Contains("Wymagają uwagi (1): FZ 9/2099", model.Message);
        api.KsefAttention = null; api.KsefAdded.RemoveAt(1);

        // ADR-092 §11.30: faktura, która ma już dokument z własną treścią — pytanie, a rezygnacja niczego nie dodaje.
        api.KsefQuestion = new("jest w rejestrze VAT (10.2099)", "zgoda-9");
        var prompts = new Answers(null, 1, 0); model.AdministrationPrompts = prompts;
        screen.SelectMissing();
        await screen.Preview();
        Assert.Contains("FZ 9/2099: jest w rejestrze VAT (10.2099)", screen.PreviewText);
        await screen.Add();
        Assert.Single(api.KsefAdded); Assert.Contains("treścią z KSeF", prompts.Text);
        await screen.Add();
        Assert.Empty(api.KsefAgreements!);
        screen.SelectMissing();
        await screen.Add();
        Assert.Equal(["zgoda-9"], api.KsefAgreements!);
        api.KsefQuestion = null; api.KsefAdded.RemoveRange(1, 2);

        Assert.False(screen.CanShowXml);
        screen.Current = screen.Rows[1];
        await screen.ShowXml();
        Assert.Contains("<Faktura", screen.Xml);
        screen.HideXml(); Assert.False(screen.HasXml);

        // Poprzedni miesiąc, data wpływu, sprzedaż, sortowanie i autofiltr z nagłówka — każda zmiana czyta listę od nowa.
        await screen.Period.Previous();
        Assert.Equal(TablePeriods.Shift(first.Period.From, -1), api.KsefSearches[^1].Period.From);
        screen.Period.Kind = screen.Period.Kinds.Single(x => x.Code == TablePeriods.Received);
        Assert.Equal(TablePeriods.Received, api.KsefSearches[^1].Period.DateKind);
        screen.Role = KsefViewModel.Roles[1];
        Assert.Equal("Seller", api.KsefSearches[^1].Role);
        await model.ChangeSort("KsefInvoices", "GrossAmount", false);
        Assert.Equal([new TableSort("GrossAmount")], api.KsefSearches[^1].Sort!);
        await model.ApplyFilter("KsefInvoices", "Currency", new TableFilter("Currency", ["PLN"]));
        Assert.Equal("Currency", Assert.Single(api.KsefSearches[^1].Filters!).Column);
        Assert.Equal("PLN", Assert.Single((await model.ColumnValues("KsefInvoices", "Currency", null)).Values).Value);
        model.CloseDocumentArea();
        Assert.Null(model.Ksef);
    }

    // ADR-092 §11.10 i ADR-055 §11: żółta liczba w menu i powiązanie faktur z dokumentami — dopiero po zgodzie użytkownika.
    [Fact]
    public async Task Ksef_BadgeCountsMissingAndLinkAsksFirst()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], PendingKsef = new(4, 3) };
        api.KsefLinkRows =
        [
            new(11, 71, "K-11", "FV 1/2099", "Seller", "Nabywca fikcyjny", true, null) { Questions = ["Ewidencja za 01-2099 została wysłana."], Agreement = "zgoda" },
            new(12, 72, "K-12", "FZ 2/2099", "Buyer", "Dostawca fikcyjny", false, null),
            new(13, 73, "K-13", "FZ 3/2099", "Buyer", "Dostawca fikcyjny", true, "Różni się kwota brutto.")
        ];
        var model = await TableViewTests.Open(api);
        Assert.Equal("4", model.KsefBadge);
        Assert.Contains("bez powiązania z istniejącym dokumentem: 3", model.KsefBadgeHint);
        await model.OpenKsef();
        var prompts = new List<string>(); var answer = false;
        var screen = new KsefViewModel(api, Guid.NewGuid(), true, x => x(), _ => { }) { Confirm = text => { prompts.Add(text); return Task.FromResult(answer); } };
        await screen.Show();
        Assert.True(screen.CanLink); Assert.Contains("3", screen.LinkStatus);
        await screen.Link();
        Assert.Empty(api.KsefLinked);
        Assert.Contains("FV 1/2099 — Nabywca fikcyjny", prompts[0]); Assert.Contains("została wysłana", prompts[0]); Assert.DoesNotContain("FZ 3/2099", prompts[0]);
        Assert.Contains("FZ 3/2099: Różni się kwota brutto.", screen.UnclearText);
        // R21: dokumenty bez wystawcy są nazwane w pytaniu — zgoda użytkownika potwierdza wystawcę.
        var known = api.KsefLinkRows;
        api.KsefLinkRows = [known[0] with { MissingAuthor = true, AddsAuthor = true }, new(14, 74, "K-14", "FV 4/2099", "Seller", null, true, null) { MissingAuthor = true }];
        await screen.Link();
        Assert.Contains("FV 1/2099 — Nabywca fikcyjny (bez wystawcy)", prompts[^1]); Assert.Contains("według faktury w KSeF (sprzedawca): 1.", prompts[^1]);
        Assert.Contains("wystawca zostanie pusty", prompts[^1]);
        api.KsefLinkRows = known;
        answer = true;
        await screen.Link();
        Assert.Equal([new(11, 71, "zgoda"), new(12, 72)], api.KsefLinked);
        Assert.True(screen.HasUnclear); Assert.False(screen.CanLink);
        await model.Ksef!.Show();
        Assert.Equal("2", model.KsefBadge);
        api.PendingKsef = new(0, 0);
        await model.Ksef.Show();
        Assert.Null(model.KsefBadge); Assert.Null(model.KsefBadgeHint);
    }

    [Fact]
    public async Task Ksef_PdfFollowsSelectionThenCurrentRowAndReportsFailures()
    {
        var temp = Vatowiec.Desktop.Services.DocumentTempFiles.RootForTests.Value = Path.Combine(Path.GetTempPath(), "VatowiecTempFilesTest", Guid.NewGuid().ToString("N"));
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenKsef();
        var screen = model.Ksef!;
        var opened = new List<string>();
        Task Open(string path) { opened.Add(path); return Task.CompletedTask; }
        try
        {
            Assert.False(screen.CanShowPdf); // nic nie wskazano ani nie zaznaczono

            screen.Current = screen.Rows[1];
            Assert.Equal((true, "Wizualizacja PDF"), (screen.CanShowPdf, screen.PdfLabel));
            await screen.ShowPdf(Open);
            Assert.Equal([12], api.KsefPdfs);
            Assert.EndsWith("5555555555-20990106-0123456789AB-02.pdf", Assert.Single(opened));
            Assert.Equal("%PDF-fikcyjny"u8.ToArray(), await File.ReadAllBytesAsync(opened[0]));

            // Zaznaczone mają pierwszeństwo przed wskazanym wierszem; błąd jednej nie zatrzymuje drugiej.
            api.KsefPdfs.Clear(); opened.Clear();
            screen.Rows[0].Selected = true; screen.Rows[1].Selected = true;
            Assert.Equal("Wizualizacja PDF (2)", screen.PdfLabel);
            await screen.ShowPdf(Open);
            Assert.Equal([11, 12], api.KsefPdfs);
            Assert.Single(opened);
            Assert.Contains("Nie utworzono wizualizacji: FZ 8/2099: generator fikcyjny", model.Message);

            // Bez zaznaczenia wraca wskazany wiersz.
            screen.Rows[0].Selected = false; screen.Rows[1].Selected = false;
            screen.Current = screen.Rows[0];
            Assert.Equal(screen.Rows[0], Assert.Single(screen.PdfTargets));
        }
        finally { if (Directory.Exists(temp)) Directory.Delete(temp, true); }
    }

    [Fact]
    public async Task Ksef_DownloadNowRequestsOnceAndWithoutEditRightsIsReadOnly()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenKsef();
        await model.Ksef!.RequestDownload();
        Assert.Equal(1, api.KsefRequests);
        Assert.True(model.Ksef.IsDownloading); Assert.False(model.Ksef.CanDownload);
        await model.Ksef.RequestDownload();
        Assert.Equal(1, api.KsefRequests);
        model.CloseDocumentArea();

        var reader = await TableViewTests.Open(new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] });
        await reader.OpenKsef();
        Assert.False(reader.Ksef!.CanImport); Assert.False(reader.Ksef.CanDownload);
    }
}
