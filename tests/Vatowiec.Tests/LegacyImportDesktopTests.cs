using System.IO.Compression;
using Avalonia.Controls;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-080 krok 1: ekran IMPORTY → „Import ze starego VATowca” — pakowanie tylko plików z listy, rozpoznanie, przyjęcie i powrót do przyjętej paczki.
public sealed class LegacyImportDesktopTests : IDisposable
{
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VatowiecLegacyTest", Guid.NewGuid().ToString("N"), "FIKCYJNA")).FullName;
    private readonly List<string> messages = [];
    private readonly LegacyImportFakeApi api = new();

    public LegacyImportDesktopTests() => DeclarationsViewModel.PendingDelay = TimeSpan.Zero;
    public void Dispose() => Directory.Delete(Path.GetDirectoryName(root)!, true);

    private LegacyImportViewModel Screen(bool canImport = true) => new(api, Guid.NewGuid(), canImport, async action =>
    {
        try { await action(); }
        catch (ApiException error) { messages.Add(error.Message); }
    }, messages.Add);

    [Fact]
    public async Task Pack_TakesOnlyListedTables_AlsoWhenOldProgramIsOpen()
    {
        LegacyFixture.Company().WriteTo(root);
        File.WriteAllText(Path.Combine(root, "PRAC.DBF"), "dane osobowe");
        File.WriteAllText(Path.Combine(root, "KD.CDX"), "indeks");
        File.Move(Path.Combine(root, "KD.DBF"), Path.Combine(root, "kd.dbf"));
        using var open = new FileStream(Path.Combine(root, "RV.DBF"), FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite);
        var packed = await LegacyFolder.Pack(root);
        using var archive = new ZipArchive(new MemoryStream(packed.Content));
        Assert.Equal("FIKCYJNA", packed.Name);
        Assert.Equal(packed.Files, archive.Entries.Count);
        Assert.Contains(archive.Entries, x => x.FullName == "KD.DBF");
        Assert.DoesNotContain(archive.Entries, x => x.FullName.StartsWith("PRAC", StringComparison.Ordinal) || !x.FullName.EndsWith(".DBF", StringComparison.Ordinal));
        Assert.False(LegacyScanner.Scan(LegacyPackage.Read(packed.Content), packed.Name).IsBlocked);
    }

    [Fact]
    public async Task Choose_WrongFolder_ExplainsWhatToPick()
    {
        var screen = Screen();
        await screen.Choose(root);
        Assert.Contains("nie ma danych starego VATowca", messages[^1], StringComparison.Ordinal);
        LegacyFixture.Company().WriteTo(root);
        File.Delete(Path.Combine(root, "RVV.DBF"));
        await screen.Choose(root);
        Assert.Contains("brakuje plików starego VATowca: RVV.DBF", messages[^1], StringComparison.Ordinal);
        Assert.Equal((false, 0), (screen.HasScan, api.Scans));
    }

    [Fact]
    public async Task ScanThenAccept_ShowsBatchAndReturnsToIt()
    {
        LegacyFixture.Company().WriteTo(root);
        var screen = Screen();
        await screen.Load();
        Assert.Equal((false, false, "Najpierw wskaż katalog firmy starego programu."), (screen.HasChoices, screen.CanAccept, screen.AcceptHint));
        await screen.Choose(root);
        Assert.Equal((true, "FIKCYJNA — nieprzyjęta", 0), (screen.CanAccept, screen.Selected!.Text, api.Batches.Count));
        Assert.Contains("FIKCYJNA · 2023 · dokumenty w księdze: 2, w rejestrze VAT: 2 · kontrahenci: 3", screen.Header, StringComparison.Ordinal);
        screen.Tab = LegacyImportViewModel.YearsTab;
        Assert.Equal((LegacyImportViewModel.YearsTable, 2023, "Lata: 1"), (screen.TableId, (int?)screen.Rows[0].Cell("Year"), screen.CountText));
        screen.Tab = LegacyImportViewModel.FilesTab;
        Assert.Contains(screen.Rows, x => (string?)x.Cell("Name") == "KD.DBF" && (int?)x.Cell("Records") == 2);

        api.Pending = 1; // baza plików roku jeszcze powstaje
        await screen.AcceptPackage();
        Assert.Equal((1, false, 1), (api.Batches.Count, screen.CanAccept, screen.Batch!.Id));
        Assert.StartsWith("Przyjęto dane FIKCYJNA", messages[^1], StringComparison.Ordinal);

        await screen.Choose(root); // te same dane drugi raz — pokazuje przyjętą paczkę
        Assert.Equal((1, 1), (screen.Batch!.Id, api.Batches.Count));
        Assert.Contains("już przyjęte", messages[^1], StringComparison.Ordinal);
        var later = Screen();
        await later.Load();
        Assert.Equal((1, true), (later.Batch!.Id, later.HasScan));
    }

    [Fact]
    public async Task BlockedDataAndMissingRights_CannotBeAccepted()
    {
        LegacyFixture.Company().Set("DK", 0, "DST_KLI", "0009").WriteTo(root);
        var screen = Screen();
        await screen.Choose(root);
        Assert.Equal((false, "wstrzymuje"), (screen.CanAccept, (string?)screen.Rows[0].Cell("Kind")));
        Assert.Contains("Uwagi wstrzymujące: 1", screen.FooterText, StringComparison.Ordinal);
        var reader = Screen(false);
        await reader.Choose(root);
        Assert.Contains("prawa do edycji", reader.AcceptHint, StringComparison.Ordinal);
    }
}

// Atrapa API: rozpoznaje paczkę tym samym kodem co serwer, a przyjęte paczki trzyma w pamięci.
public sealed class LegacyImportFakeApi : IVatowiecApiClient
{
    public readonly List<(LegacyBatch Batch, byte[] Content)> Batches = [];
    public int Pending, Scans;

    private static LegacyPackage Read(byte[] content) => LegacyPackage.Read(content);
    private LegacyScan Describe(byte[] content, string name)
    {
        var package = Read(content);
        return LegacyScanner.Scan(package, name) with { BatchId = Batches.Where(x => Read(x.Content).ContentSha256.AsSpan().SequenceEqual(package.ContentSha256)).Select(x => (int?)x.Batch.Id).FirstOrDefault() };
    }

    Task<LegacyScan> IVatowiecApiClient.ScanLegacyPackage(Guid companyId, LegacyPackageRequest value)
    {
        Scans++;
        return Task.FromResult(Describe(Convert.FromBase64String(value.ContentBase64!), value.SourceName!));
    }
    Task<LegacyBatch> IVatowiecApiClient.AcceptLegacyPackage(Guid companyId, LegacyPackageRequest value)
    {
        if (Pending-- > 0) throw new ApiException(409, "Przygotowuję bazę plików.") { Code = "file_store_pending" };
        var content = Convert.FromBase64String(value.ContentBase64!);
        var batch = new LegacyBatch(Batches.Count + 1, value.SourceName!, LegacyBatchStates.Open, content.Length, DateTimeOffset.UnixEpoch, "Tester", "AAAAAAAAAAE=");
        Batches.Add((batch, content));
        return Task.FromResult(batch);
    }
    Task<LegacyBatch[]> IVatowiecApiClient.LegacyBatches(Guid companyId) => Task.FromResult(Batches.Select(x => x.Batch).Reverse().ToArray());
    Task<LegacyScan> IVatowiecApiClient.LegacyBatchScan(Guid companyId, int batchId)
    {
        var (batch, content) = Batches.Single(x => x.Batch.Id == batchId);
        return Task.FromResult(Describe(content, batch.SourceName));
    }

    public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
    public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
    public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
    public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
    public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
    public Task Logout() => throw new NotSupportedException();
    public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
    public void Dispose() { }
}

// Ekran w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg): wskazanie katalogu, uwagi, zakładki i przyjęcie danych.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task LegacyImport_ChooseAndAccept_InRealWindow()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "ViewDocuments", "EditDocuments"] };
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "VatowiecLegacyTest", Guid.NewGuid().ToString("N"), "FIKCYJNA")).FullName;
        LegacyFixture.Company().Set("KP", 0, "KWOTA", "999.99").WriteTo(root);
        return InRealWindow(api, "operator", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany();
            await model.OpenLegacyImport();
            var rows = await Shown<ListBox>(window, "LegacyImportRows");
            await Until(() => Find<Button>(window, "LegacyImportChoose").IsEffectivelyEnabled);
            Assert.False(Find<Button>(window, "LegacyImportAccept").IsEffectivelyEnabled);
            model.FolderPicker = _ => Task.FromResult<string?>(root);
            Click(window, "LegacyImportChoose");
            await Until(() => rows.ItemCount > 0 && Find<Button>(window, "LegacyImportAccept").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-uwagi");
            Click(window, "LegacyImportAccept");
            await Until(() => model.LegacyImport!.Batch is not null && !Find<Button>(window, "LegacyImportAccept").IsEffectivelyEnabled);
            model.LegacyImport!.Tab = LegacyImportViewModel.FilesTab;
            await Until(() => rows.ItemCount > 5);
            Assert.Equal(model.LegacyImport!.Selected, Find<ComboBox>(window, "LegacyImportBatch").SelectedItem);
            Snapshot(window, "import-starego-pliki");
            await Until(() => Find<Button>(window, "LegacyImportClose").IsEffectivelyEnabled);
            Click(window, "LegacyImportClose");
            await Until(() => model.IsDashboard);
            Directory.Delete(Path.GetDirectoryName(root)!, true);
        });
    }

    private sealed partial class FakeApi
    {
        private readonly IVatowiecApiClient legacy = new LegacyImportFakeApi();
        public Task<LegacyBatch[]> LegacyBatches(Guid companyId) => legacy.LegacyBatches(companyId);
        public Task<LegacyScan> LegacyBatchScan(Guid companyId, int batchId) => legacy.LegacyBatchScan(companyId, batchId);
        public Task<LegacyScan> ScanLegacyPackage(Guid companyId, LegacyPackageRequest value) => legacy.ScanLegacyPackage(companyId, value);
        public Task<LegacyBatch> AcceptLegacyPackage(Guid companyId, LegacyPackageRequest value) => legacy.AcceptLegacyPackage(companyId, value);
    }
}
