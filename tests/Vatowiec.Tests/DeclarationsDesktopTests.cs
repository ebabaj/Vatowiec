using System.Text;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-072: ekran RAPORTY → Deklaracje — dodanie z pliku (kopia w Raporty\JPK, ponowienie przy zakładanej bazie plików),
// edycja w komórce z wartością widzianą, UPO obok pliku, pobranie pliku z bazy, usuwanie tylko niewysłanej. Atrapa API.
public sealed class DeclarationsDesktopTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "VatowiecDeclarationsTest", Guid.NewGuid().ToString("N"));
    private readonly List<string> opened = [];
    private readonly List<string> messages = [];
    private readonly FakeApi api = new();

    public DeclarationsDesktopTests()
    {
        PdfPrinter.RendererForTests.Value = html => new(Encoding.UTF8.GetBytes(html)); // UPO w PDF bez przeglądarki (ADR-111)
        DeclarationsViewModel.PendingDelay = TimeSpan.Zero;
    }

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        PdfPrinter.RendererForTests.Value = null;
        JpkViewerRunner.ExecutableForTests.Value = null;
        DeclarationsViewModel.LauncherForTests.Value = null;
        if (Directory.Exists(root)) Directory.Delete(root, true);
    }

    private DeclarationsViewModel Screen(bool canEdit = true)
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        JpkViewerRunner.ExecutableForTests.Value = Path.Combine(root, "brak", "JpkViewer.exe");
        DeclarationsViewModel.LauncherForTests.Value = opened.Add;
        return new DeclarationsViewModel(api, Guid.NewGuid(), "Firma: Test", canEdit, f => f(), messages.Add);
    }

    [Fact]
    public async Task AddFromFile_CopiesIntoReportsFolder_RetriesWhileFileStoreIsCreated()
    {
        var screen = Screen();
        await screen.Load();
        Assert.Equal("Brak deklaracji.", screen.Status);
        var source = Path.Combine(root, "inne", "JPK_V7M_2026_11.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(source)!);
        await File.WriteAllTextAsync(source, "<JPK/>");
        api.PendingBeforeAdd = 2;

        await screen.AddFromFile("JPK_V7M_2026_11.xml", Encoding.UTF8.GetBytes("<JPK/>"), source, isExternal: true);

        var target = Path.Combine(root, "Dokumenty", "Firma_ Test", "Raporty", "JPK", "JPK_V7M_2026_11.xml");
        Assert.True(File.Exists(target));
        Assert.Equal(3, api.Added.Count);
        Assert.Single(api.Added.Select(x => x.OperationId).Distinct());
        var sent = api.Added[^1];
        Assert.Equal(target, sent.FilePath);
        Assert.True(sent.IsExternal);
        Assert.Equal(Environment.MachineName, sent.ComputerName);
        Assert.Equal("<JPK/>", Encoding.UTF8.GetString(Convert.FromBase64String(sent.ContentBase64!)));
        Assert.Contains(messages, m => m.Contains("bazę plików", StringComparison.Ordinal));
        Assert.Contains("brak programu JpkViewer", messages[^1], StringComparison.Ordinal);
        var row = Assert.Single(screen.Rows);
        Assert.Same(row, screen.Selected);
        Assert.Equal("Wytworzony", row.Cell("Status"));
        Assert.Equal("2026-11", row.Cell("Period"));
        Assert.True(screen.CanDelete);
    }

    [Fact]
    public async Task AddFromFile_SameNameOtherContent_GetsNumberedCopy_AndFileInReportsFolderStaysInPlace()
    {
        var screen = Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        var existing = Path.Combine(folder, "JPK.xml");
        await File.WriteAllTextAsync(existing, "<inny/>");

        await screen.AddFromFile("JPK.xml", Encoding.UTF8.GetBytes("<JPK/>"), Path.Combine(root, "JPK.xml"), true);
        Assert.Equal(Path.Combine(folder, "JPK (2).xml"), api.Added[^1].FilePath);
        Assert.Equal("<inny/>", await File.ReadAllTextAsync(existing));

        await screen.AddFromFile("JPK.xml", Encoding.UTF8.GetBytes("<inny/>"), existing, true);
        Assert.Equal(existing, api.Added[^1].FilePath);
    }

    [Fact]
    public async Task WriteCell_SendsSeenServerValue_AndSkipsUnchangedText()
    {
        var screen = Screen();
        api.Items.Add(FakeApi.Item(7, null) with { SentAtUtc = new DateTimeOffset(2026, 12, 20, 9, 30, 0, TimeSpan.Zero) });
        await screen.Load();
        var row = Assert.Single(screen.Rows);
        Assert.Contains("Status", screen.EditableColumns);

        await screen.WriteCell(row, "Status", "Wytworzony");
        Assert.Empty(api.Fields);

        await screen.WriteCell(row, "Status", "wysł");
        var (id, request) = Assert.Single(api.Fields);
        Assert.Equal(7, id);
        Assert.Equal(new DeclarationFieldRequest("Status", "wysł", DeclarationStatuses.Created), request);
        Assert.Equal("Wysłany", screen.Rows[0].Cell("Status"));

        await screen.WriteCell(screen.Rows[0], "SentAtUtc", "2026-12-21 10:00");
        Assert.Equal("2026-12-20T09:30:00.0000000+00:00", api.Fields[^1].Value.Seen);
        Assert.False(screen.CanDelete);

        var readOnly = Screen(canEdit: false);
        await readOnly.Load();
        Assert.Empty(readOnly.EditableColumns);
        await readOnly.WriteCell(readOnly.Rows[0], "Notes", "x");
        Assert.Equal(2, api.Fields.Count);
    }

    [Fact]
    public async Task WriteCell_AsksBeforeDetachingUpoOfAnotherNumber()
    {
        ReportFolders.DocumentsRootForTests.Value = Path.Combine(root, "Dokumenty");
        var (answer, asked) = (false, new List<string>());
        var screen = new DeclarationsViewModel(api, Guid.NewGuid(), "Firma: Test", true, f => f(), messages.Add) { Confirm = x => { asked.Add(x); return Task.FromResult(answer); } };
        api.Items.Add(FakeApi.Item(7, null) with { ReferenceNumber = "ref1", UpoFileName = "UPO.xml" });
        await screen.Load();
        await screen.WriteCell(screen.Rows[0], "ReferenceNumber", "ref2");
        Assert.Equal(("ref1", "UPO.xml"), (screen.Rows[0].Item.ReferenceNumber, screen.Rows[0].Item.UpoFileName));
        Assert.Contains("Nic nie zmieniono", messages[^1]);
        answer = true;
        await screen.WriteCell(screen.Rows[0], "ReferenceNumber", "ref2");
        Assert.Equal(("ref2", null), (screen.Rows[0].Item.ReferenceNumber, screen.Rows[0].Item.UpoFileName));
        Assert.Equal(["Odłączyć UPO?", "Odłączyć UPO?"], asked);
        Assert.Equal("zgoda", api.Fields[^1].Value.Agreement);
    }

    [Fact]
    public async Task AttachUpo_SavesNextToDeclaration_AndOpenDownloadsMissingFileFromDatabase()
    {
        var screen = Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        api.Items.Add(FakeApi.Item(3, Path.Combine(folder, "JPK_V7K.xml")));
        await screen.Load();
        screen.Selected = screen.Rows[0];
        Assert.True(screen.CanAttachUpo);

        await screen.AttachUpo("upo z bramki.pdf", [1, 2, 3]);
        var upo = Path.Combine(folder, "JPK_V7K_UPO.pdf");
        Assert.Equal([1, 2, 3], await File.ReadAllBytesAsync(upo));
        var (_, request) = Assert.Single(api.Upos);
        Assert.Equal(DeclarationFileKinds.UpoPdf, request.Kind);
        Assert.Equal("JPK_V7K_UPO.pdf", request.FileName);
        Assert.Equal("PDF", screen.Rows[0].Upo);
        Assert.True(screen.CanOpenUpo);

        // Pliku deklaracji nie ma na tym komputerze — program pobiera go z bazy, a bez JpkViewer otwiera XML.
        await screen.Open(DeclarationFileKinds.Xml);
        Assert.Equal("<pobrany/>", await File.ReadAllTextAsync(Path.Combine(folder, "JPK_V7K.xml")));
        Assert.Equal(Path.Combine(folder, "JPK_V7K.xml"), opened[^1]);

        await screen.OpenUpo();
        Assert.Equal(upo, opened[^1]);
        Assert.Equal(1, api.Downloads);
    }

    [Fact]
    public async Task OpenUpo_WithoutPdf_SavesXmlAndOpensPdfVisualization_AndUnreadableUpoFallsBackToXml()
    {
        var screen = Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        api.Items.Add(FakeApi.Item(4, Path.Combine(folder, "JPK_V7M.xml")) with { UpoFileName = "UPO_abc.xml", UpoSha256 = Sha("<pobrany/>") });
        await screen.Load();
        screen.Selected = screen.Rows[0];
        Assert.True(screen.CanOpenUpo);

        await screen.OpenUpo();
        var html = JpkPreviews.BasePathOf("Firma: Test", "UPO_abc.xml", Sha("<pobrany/>")) + ".pdf";
        Assert.Equal(Path.Combine(folder, "Podglądy"), Path.GetDirectoryName(html));
        Assert.Equal(html, opened[^1]);
        Assert.Equal("<html>UPO</html>", await File.ReadAllTextAsync(html));
        Assert.Equal("<pobrany/>", await File.ReadAllTextAsync(Path.Combine(folder, "UPO_abc.xml"))); // UPO XML obok deklaracji
        Assert.Equal([DeclarationFileKinds.UpoXml, DeclarationFileKinds.UpoHtml], api.Kinds);

        // Wizualizacja odświeża się przy każdym otwarciu; plik nieczytelny jako UPO — otwiera się XML.
        api.UpoUnreadable = true;
        await screen.OpenUpo();
        Assert.Equal(Path.Combine(folder, "UPO_abc.xml"), opened[^1]);
        Assert.Equal([DeclarationFileKinds.UpoXml, DeclarationFileKinds.UpoHtml, DeclarationFileKinds.UpoHtml], api.Kinds); // XML już na dysku
        Assert.Contains(messages, m => m.Contains("Otwieram plik XML", StringComparison.Ordinal));
    }

    // Program otwiera wyłącznie plik XML, HTML albo PDF z katalogu Raporty\JPK, bez względu na nazwę i ścieżkę zapisaną w tabeli deklaracji.
    [Theory]
    [InlineData("UPO.exe", null)]
    [InlineData(@"..\..\UPO.pdf", null)]
    [InlineData("UPO.pdf ", null)]
    [InlineData("*\\obcy.bat", null)]
    [InlineData(null, "*\\program.exe")]
    [InlineData(null, "*\\inny.xml")]
    [InlineData(null, @"\\serwer-ktorego-nie-ma\udzial\JPK.xml")]
    public async Task Open_UsesOnlyDocumentsFromReportsFolder(string? upoName, string? path)
    {
        var screen = Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        var other = Path.Combine(root, "inne");
        Directory.CreateDirectory(other);
        foreach (var name in new[] { "program.exe", "inny.xml" }) await File.WriteAllTextAsync(Path.Combine(other, name), "obca treść");
        var before = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(x => !x.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).Order().ToArray();
        api.Items.Add(FakeApi.Item(5, path?.Replace("*", other)) with { UpoPdfFileName = upoName?.Replace("*", other), FileSha256 = Sha("<pobrany/>") });
        await screen.Load();
        screen.Selected = screen.Rows[0];
        if (upoName is not null) await screen.OpenUpo();
        else await screen.Open(DeclarationFileKinds.Xml);
        Assert.All(opened, x =>
        {
            Assert.Equal(folder.TrimEnd('\\'), Path.GetDirectoryName(x), ignoreCase: true);
            Assert.Contains(Path.GetExtension(x).ToLowerInvariant(), new[] { ".xml", ".html", ".pdf" });
        });
        Assert.Single(opened);
        Assert.Equal(before, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Where(x => !x.StartsWith(folder, StringComparison.OrdinalIgnoreCase)).Order());
    }

    [Fact]
    public async Task Delete_OnlyNotSentDeclaration()
    {
        var screen = Screen();
        api.Items.Add(FakeApi.Item(1, null));
        api.Items.Add(FakeApi.Item(2, null) with { Status = DeclarationStatuses.Accepted });
        await screen.Load();

        screen.Selected = screen.Rows.Single(x => x.Item.Id == 2);
        Assert.False(screen.CanDelete);
        await screen.Delete();
        Assert.Empty(api.Deleted);

        screen.Selected = screen.Rows.Single(x => x.Item.Id == 1);
        await screen.Delete();
        Assert.Equal([1], api.Deleted);
        Assert.Equal(("", "Deklaracje: 1"), (screen.Status, screen.CountText)); // ADR-079 §10: liczba na pasku stanu
        Assert.Null(screen.Selected);
    }

    internal static string Sha(string text) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    [Fact]
    public async Task Delete_RemovesXmlAndHtmlFromReportsFolder_OnlyForSameContent()
    {
        var screen = Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        var xml = Path.Combine(folder, "JPK_V7M_202611_zlozenie.xml");
        await File.WriteAllTextAsync(xml, "<JPK/>");
        await File.WriteAllTextAsync(Path.ChangeExtension(xml, ".html"), "<html/>");
        var preview = await JpkPreviews.Save("Firma: Test", xml, "<JPK/>"u8.ToArray(), "<html/>"u8.ToArray());
        var otherPreview = await JpkPreviews.Save("Firma: Test", xml, "<zmieniony/>"u8.ToArray(), "<html/>"u8.ToArray());
        var changed = Path.Combine(folder, "JPK_V7M_202611_inny.xml"); // plik o tej nazwie, ale innej treści niż deklaracja
        await File.WriteAllTextAsync(changed, "<zmieniony/>");
        await File.WriteAllTextAsync(Path.ChangeExtension(changed, ".html"), "<html/>");
        api.Items.Add(FakeApi.Item(1, xml) with { FileSha256 = Sha("<JPK/>") });
        api.Items.Add(FakeApi.Item(2, changed) with { FileSha256 = Sha("<JPK/>") });
        await screen.Load();

        screen.Selected = screen.Rows.Single(x => x.Item.Id == 1);
        await screen.Delete();
        Assert.False(File.Exists(xml));
        Assert.False(File.Exists(preview));
        Assert.Contains($"JPK_V7M_202611_zlozenie.xml, {Path.GetFileName(preview)}", messages[^1], StringComparison.Ordinal);
        // HTML obok XML mógł zapisać użytkownik, a drugi podgląd dotyczy innej treści.
        Assert.True(File.Exists(Path.ChangeExtension(xml, ".html")));
        Assert.True(File.Exists(otherPreview));

        screen.Selected = screen.Rows.Single(x => x.Item.Id == 2);
        await screen.Delete();
        Assert.Equal([1, 2], api.Deleted);
        Assert.True(File.Exists(changed));
        Assert.True(File.Exists(Path.ChangeExtension(changed, ".html")));
        Assert.DoesNotContain("Usunięto z dysku", messages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Delete_LeavesFilesOutsideReportsFolder()
    {
        var screen = Screen();
        var outside = Path.Combine(root, "inne", "JPK.xml");
        Directory.CreateDirectory(Path.GetDirectoryName(outside)!);
        await File.WriteAllTextAsync(outside, "<JPK/>");
        await File.WriteAllTextAsync(Path.ChangeExtension(outside, ".html"), "<html/>");
        api.Items.Add(FakeApi.Item(1, outside) with { FileSha256 = Sha("<JPK/>") });
        await screen.Load();
        screen.Selected = screen.Rows[0];
        await screen.Delete();
        Assert.Equal([1], api.Deleted);
        Assert.True(File.Exists(outside));
        Assert.True(File.Exists(Path.ChangeExtension(outside, ".html")));
    }

    [Fact]
    public async Task Delete_FileOpenElsewhere_ReportsIt()
    {
        var screen = Screen();
        var xml = Path.Combine(ReportFolders.EnsureJpk("Firma: Test"), "JPK.xml");
        await File.WriteAllTextAsync(xml, "<JPK/>");
        api.Items.Add(FakeApi.Item(1, xml) with { FileSha256 = Sha("<JPK/>") });
        await screen.Load();
        screen.Selected = screen.Rows[0];
        var preview = await JpkPreviews.Save("Firma: Test", xml, "<JPK/>"u8.ToArray(), "<html/>"u8.ToArray());
        using (new FileStream(preview, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            await screen.Delete();
        Assert.False(File.Exists(xml));
        Assert.Contains($"Nie udało się usunąć pliku {Path.GetFileName(preview)}", messages[^1], StringComparison.Ordinal);
    }

    internal sealed class FakeApi : IVatowiecApiClient
    {
        public readonly List<DeclarationResponse> Items = [];
        public readonly List<DeclarationAddRequest> Added = [];
        public readonly List<(int Id, DeclarationFieldRequest Value)> Fields = [];
        public readonly List<(int Id, DeclarationUpoRequest Value)> Upos = [];
        public readonly List<int> Deleted = [];
        public int PendingBeforeAdd;
        public int Downloads;
        public readonly List<string> Kinds = [];
        public bool UpoUnreadable;

        public static DeclarationResponse Item(int id, string? path) => new(id, "JPK_V7M", "3", 202611, 1, $"JPK_V7M/2026/11/{id}", "6666666666", "1471",
            "Test", true, path is null ? "JPK.xml" : Path.GetFileName(path), path, "PC", Sha("<pobrany/>"), 10, null, "Tester", DateTimeOffset.UtcNow,
            DeclarationStatuses.Created, null, null, null, null, null, null, null, null, null, null, null, null, 100m, null, null, null, null, true, "AAAAAAAAAAE=");

        public Task<DeclarationResponse[]> Declarations(Guid companyId) => Task.FromResult(Items.ToArray());
        public Task<DeclarationResponse> AddDeclaration(Guid companyId, DeclarationAddRequest value)
        {
            Added.Add(value);
            if (PendingBeforeAdd-- > 0) throw new ApiException(409, "Przygotowuję bazę plików za rok 2026 — spróbuj za chwilę.") { Code = "file_store_pending" };
            var item = Item(Items.Count + 1, value.FilePath) with { FileName = value.FileName };
            Items.Add(item);
            return Task.FromResult(item);
        }
        public Task<DeclarationResponse> WriteDeclarationField(Guid companyId, int id, DeclarationFieldRequest value)
        {
            Fields.Add((id, value));
            if (value.Field == "ReferenceNumber" && value.Agreement is null)
                throw new ApiException(409, "Pytanie") { Confirmation = new("zgoda", [new("upo_other_number", "Odłączyć UPO?")]) };
            var index = Items.FindIndex(x => x.Id == id);
            if (value.Field == "ReferenceNumber") Items[index] = Items[index] with { ReferenceNumber = value.Value, UpoFileName = null };
            Items[index] = value.Field == "Status" ? Items[index] with { Status = DeclarationStatuses.FromLabel(value.Value)! } : Items[index];
            return Task.FromResult(Items[index]);
        }
        public Task<DeclarationResponse> AttachDeclarationUpo(Guid companyId, int id, DeclarationUpoRequest value)
        {
            Upos.Add((id, value));
            var index = Items.FindIndex(x => x.Id == id);
            Items[index] = Items[index] with
            {
                UpoPdfFileName = value.FileName,
                UpoPdfSha256 = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Convert.FromBase64String(value.ContentBase64!)))
            };
            return Task.FromResult(Items[index]);
        }
        public Task DeleteDeclaration(Guid companyId, int id, string rowVersion)
        {
            Deleted.Add(id);
            Items.RemoveAll(x => x.Id == id);
            return Task.CompletedTask;
        }
        public Task<DeclarationFileResponse> DeclarationFile(Guid companyId, int id, string kind)
        {
            Downloads++;
            Kinds.Add(kind);
            if (kind == DeclarationFileKinds.UpoHtml)
                return UpoUnreadable
                    ? throw new ApiException(422, "Pliku UPO nie da się odczytać jako poświadczenia z bramki JPK.") { Code = "upo_unreadable" }
                    : Task.FromResult(new DeclarationFileResponse("UPO.html", "text/html", Convert.ToBase64String(Encoding.UTF8.GetBytes("<html>UPO</html>"))));
            return Task.FromResult(new DeclarationFileResponse("JPK_V7K.xml", "application/xml", Convert.ToBase64String(Encoding.UTF8.GetBytes("<pobrany/>"))));
        }

        public void Dispose() { }
        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Stability_BusyCellKeepsDraftAndRetryClearsIt()
    {
        var busy = true;
        var screen = new DeclarationsViewModel(api, Guid.NewGuid(), "Test", true, f => busy ? Task.CompletedTask : f(), messages.Add);
        var row = new DeclarationRow(FakeApi.Item(7, null));
        api.Items.Add(row.Item);
        await screen.WriteCell(row, "Status", "wysł");
        Assert.Empty(api.Fields);
        Assert.Equal("wysł", Assert.Single(screen.CellStates).Value.Text);
        Assert.Contains("Nie rozpoczęto", messages.Last());
        busy = false;
        await screen.Load();
        await screen.WriteCell(screen.Rows[0], "Status", "wysł");
        Assert.Empty(screen.CellStates);
        Assert.Single(api.Fields);
    }

    // Przegląd 98c977d, R22: plik o tej samej nazwie i innej treści (druga firma o tej nazwie, zmiana poza programem) nie jest deklaracją.
    [Fact]
    public async Task Open_FileWithOtherContent_StaysAndOriginalIsSavedBeside()
    {
        var screen = Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        var path = Path.Combine(folder, "JPK_V7M.xml");
        await File.WriteAllTextAsync(path, "<inny/>");
        api.Items.Add(FakeApi.Item(4, path) with { UpoFileName = "UPO_abc.xml", UpoSha256 = Sha("<pobrany/>") });
        await screen.Load();
        screen.Selected = screen.Rows[0];
        var own = Path.Combine(folder, "JPK_V7M (2).xml");
        await screen.Open(DeclarationFileKinds.Xml);
        Assert.Equal(own, opened[^1]);
        Assert.Equal(("<inny/>", "<pobrany/>"), (await File.ReadAllTextAsync(path), await File.ReadAllTextAsync(own)));
        await screen.Open(DeclarationFileKinds.Xml); // drugi raz — bez pobierania i bez kolejnej kopii
        Assert.Equal((own, 1, 2), (opened[^1], api.Downloads, Directory.GetFiles(folder).Length));

        // HTML obok XML nie jest podglądem programu: nie otwiera się i nie znika ani przy udanym, ani przy nieudanym tworzeniu podglądu.
        var html = Path.ChangeExtension(own, ".html");
        await File.WriteAllTextAsync(html, "cudzy podgląd");
        File.SetLastWriteTimeUtc(html, File.GetLastWriteTimeUtc(own).AddMinutes(1));
        await screen.Open(DeclarationFileKinds.Xml);
        Assert.Equal(own, opened[^1]);
        void Viewer(string command) // Bez async: wartość ustawiona w metodzie asynchronicznej nie wraca do testu.
        {
            var viewer = Path.Combine(root, "JpkViewer.cmd");
            File.WriteAllText(viewer, "@echo off\r\n" + command + "\r\n");
            JpkViewerRunner.ExecutableForTests.Value = viewer;
        }
        Viewer("echo nowy> \"%~dpn2.html\"");
        await screen.Open(DeclarationFileKinds.Xml);
        var preview = JpkPreviews.PathOf("Firma: Test", own, Sha("<pobrany/>"));
        Assert.Equal((preview, "nowy"), (opened[^1], (await File.ReadAllTextAsync(preview)).Trim()));
        Assert.Equal("cudzy podgląd", await File.ReadAllTextAsync(html));
        // Program podglądu niczego nie zapisał albo zgłosił błąd — stary podgląd nie udaje nowego, ale nie znika.
        foreach (var failure in new[] { "exit /b 0", "echo zly> \"%~dpn2.html\"\r\nexit /b 1" })
        {
            Viewer(failure);
            await screen.Open(DeclarationFileKinds.Xml);
            Assert.Equal(own, opened[^1]);
            Assert.Equal(("nowy", "cudzy podgląd"), ((await File.ReadAllTextAsync(preview)).Trim(), await File.ReadAllTextAsync(html)));
        }
        Assert.Equal([preview], Directory.GetFiles(Path.GetDirectoryName(preview)!));

        await File.WriteAllTextAsync(Path.Combine(folder, "UPO_abc.xml"), "<cudze/>");
        await File.WriteAllTextAsync(Path.Combine(folder, "UPO_abc (2).html"), "cudzy podgląd");
        await screen.OpenUpo();
        Assert.Equal(JpkPreviews.BasePathOf("Firma: Test", "UPO_abc (2).xml", Sha("<pobrany/>")) + ".pdf", opened[^1]);
        Assert.Equal("cudzy podgląd", await File.ReadAllTextAsync(Path.Combine(folder, "UPO_abc (2).html")));
        Assert.Equal("<cudze/>", await File.ReadAllTextAsync(Path.Combine(folder, "UPO_abc.xml")));
    }

    // Domknięcie przeglądu 98c977d, R22: podgląd deklaracji kwartalnej potrzebuje plików pozostałych miesięcy, a powstaje na kopii.
    [Fact]
    public async Task QuarterlyPreview_GetsOtherMonths_AndLeavesSourceFolderUntouched()
    {
        Screen();
        var folder = ReportFolders.EnsureJpk("Firma: Test");
        var xml = Path.Combine(folder, "V7K_202612.xml");
        await File.WriteAllTextAsync(xml, "<JPK kod='JPK_V7K (3)' m='12'/>");
        await File.WriteAllTextAsync(Path.Combine(folder, "V7K_202611.xml"), "<JPK kod='JPK_V7K (3)' m='11'/>");
        await File.WriteAllTextAsync(Path.Combine(folder, "V7M_202611.xml"), "<JPK kod='JPK_V7M (3)'/>");
        await File.WriteAllTextAsync(Path.Combine(folder, "V7K_202611.html"), "plik użytkownika");
        var before = Directory.GetFiles(folder);
        var viewer = Path.Combine(root, "JpkViewer.cmd");
        await File.WriteAllTextAsync(viewer, "@echo off\r\ndir /b /on \"%~dp2*.xml\"> \"%~dpn2.html\"\r\n");
        JpkViewerRunner.ExecutableForTests.Value = viewer;

        var html = await JpkViewerRunner.Render("Firma: Test", xml);
        Assert.Equal(["V7K_202611.xml", "V7K_202612.xml"], (await File.ReadAllLinesAsync(html!)).Select(x => x.Trim()));
        Assert.Equal(before, Directory.GetFiles(folder));
    }

    [Fact]
    public async Task GeneratedFile_NeverOverwritesOtherContent()
    {
        Screen();
        string Base64(string text) => Convert.ToBase64String(Encoding.UTF8.GetBytes(text));
        var first = await GeneratedJpk.Save("Firma: Test", "JPK_V7M.xml", Base64("<pierwszy/>"));
        var second = await GeneratedJpk.Save("Firma: Test", "JPK_V7M.xml", Base64("<drugi/>"));
        Assert.Equal(first, await GeneratedJpk.Save("Firma: Test", "JPK_V7M.xml", Base64("<pierwszy/>")));
        Assert.Equal(("JPK_V7M.xml", "JPK_V7M (2).xml"), (Path.GetFileName(first), Path.GetFileName(second)));
        Assert.Equal(("<pierwszy/>", "<drugi/>"), (await File.ReadAllTextAsync(first), await File.ReadAllTextAsync(second)));
        // Plik bez zapisanego skrótu: nazwa nie potwierdza, że to plik deklaracji.
        Assert.Null(GeneratedJpk.Existing(first, null));
        Assert.Equal(second, GeneratedJpk.Existing(first, Sha("<drugi/>")));

        // Równoległy zapis pod tą samą nazwą (kilka okien programu): każda treść ma własny plik.
        var texts = Enumerable.Range(1, 12).Select(i => $"<plik nr='{i}'/>").ToArray();
        var paths = await Task.WhenAll(texts.Select(x => Task.Run(() => GeneratedJpk.SaveBeside(Path.Combine(Path.GetDirectoryName(first)!, "Rownolegle.xml"), Encoding.UTF8.GetBytes(x)))));
        Assert.Equal(texts.Length, paths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        for (var i = 0; i < texts.Length; i++) Assert.Equal(texts[i], await File.ReadAllTextAsync(paths[i]));
    }
}
