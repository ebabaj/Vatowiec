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

    private async Task<LegacyImportViewModel> Accepted(string tab, bool canImport = true)
    {
        if (api.Batches.Count == 0)
        {
            LegacyFixture.Company().WriteTo(root);
            var first = Screen();
            await first.Choose(root);
            Assert.Equal(3, first.Tabs.Length); // słowniki i kontrahenci dopiero po przyjęciu danych
            await first.AcceptPackage();
            Assert.Equal(5, first.Tabs.Length);
        }
        var screen = Screen(canImport);
        await screen.Load();
        screen.Tab = tab;
        return screen;
    }

    [Fact]
    public async Task Mappings_ProposalIsApprovedOnlyByUser_AndOwnChoiceReplacesIt()
    {
        var screen = await Accepted(LegacyImportViewModel.MappingsTab);
        Assert.Equal((LegacyImportViewModel.MappingsTable, 4), (screen.TableId, screen.Rows.Length));
        Assert.Equal(["propozycja", "do decyzji", "do decyzji", "propozycja"], screen.Rows.Select(x => (string?)x.Cell("State")));
        Assert.Contains("Zatwierdzone: 0 z 4. Propozycje do zatwierdzenia: 2. Do decyzji: 2.", screen.FooterText, StringComparison.Ordinal);
        await screen.ApproveMappings(); // pozycje „do decyzji” zostają
        Assert.Equal(2, screen.Rows.Count(x => (string?)x.Cell("State") == "zatwierdzone"));
        Assert.False(screen.CanApproveMappings);

        screen.Current = screen.Rows[1];
        Assert.Equal((true, false), (screen.Mapping!.IsVat, screen.CanApproveMapping));
        screen.Mapping.VatCategory = screen.Mapping.VatCategories[0];
        screen.Mapping.VatRate = screen.Mapping.VatRates[0];
        Assert.False(screen.CanApproveMapping); // brak decyzji o rejestrze nie znaczy „poza ewidencją”
        screen.Mapping.VatRegister = screen.Mapping.VatRegisters.Single(x => x.Text == LegacyMappingEditor.NoRegisterText);
        Assert.True(screen.CanApproveMapping);
        await screen.ApproveMapping();
        Assert.Equal(("Zatwierdzono odpowiednik.", "Vat"), (messages[^1], ((LegacyMappingRow)screen.Current!.Item).Kind));
        Assert.Equal("TAXABLE, bez stawki, poza ewidencją VAT", screen.Current.Cell("Target"));
        Assert.False(screen.CanApproveMapping);

        screen.Current = screen.Rows[0];
        screen.Mapping!.Kind = screen.Mapping.Kinds[0];
        Assert.Equal((true, false), (screen.Mapping.IsNewKind, screen.CanApproveMapping));
        screen.Mapping.NewSymbol = " FSX ";
        await screen.ApproveMapping();
        Assert.Equal(new LegacyTarget(NewSymbol: "FSX"), api.SavedMappings[^1].Target);

        var reader = await Accepted(LegacyImportViewModel.MappingsTab, false);
        reader.Current = reader.Rows[2];
        reader.Mapping!.Category = reader.Mapping.Categories[0];
        Assert.Equal((false, false), (reader.CanApproveMapping, reader.CanApproveMappings));
    }

    [Fact]
    public async Task StepTab_ChosenWhileBusy_OrWithAnotherBatch_IsRead()
    {
        var screen = await Accepted(LegacyImportViewModel.MappingsTab);
        // Jak w oknie: w trakcie czynności program nie zaczyna drugiej.
        var (busy, gate) = (false, Task.CompletedTask);
        var window = new LegacyImportViewModel(api, Guid.NewGuid(), true, async action =>
        {
            if (busy) return;
            busy = true;
            try { await gate; await action(); } finally { busy = false; }
        }, messages.Add);
        await window.Load();
        var release = new TaskCompletionSource();
        gate = release.Task;
        var loading = window.Load();
        window.Tab = LegacyImportViewModel.ContractorsTab;
        Assert.Empty(window.Rows);
        release.SetResult();
        await loading;
        Assert.Equal((LegacyImportViewModel.ContractorsTab, 3), (window.Tab, window.Rows.Length));
        await screen.Load(); // ponowny odczyt paczki na zakładce słowników
        Assert.Equal((LegacyImportViewModel.MappingsTab, 4), (screen.Tab, screen.Rows.Length));
    }

    [Fact]
    public async Task Contractors_DecisionThenMove_AndStalePlanIsExplained()
    {
        var screen = await Accepted(LegacyImportViewModel.ContractorsTab);
        Assert.Equal((LegacyImportViewModel.ContractorsTable, "gotowy: 1 · do decyzji: 2"), (screen.TableId, screen.FooterText));
        Assert.Equal("Propozycja: Nowy kontrahent", screen.Rows[1].Cell("Target"));
        screen.Current = screen.Rows[2];
        Assert.Equal((true, false, false), (screen.Contractor!.CanEdit, screen.Contractor.HasCode, screen.CanDecide));
        screen.Contractor.Choice = screen.Contractor.Options[1];
        Assert.False(screen.Contractor.HasCode); // ten sam co inny kontrahent — kod należy do tamtego
        screen.Contractor.Choice = screen.Contractor.Options[0];
        screen.Contractor.Code = " dostawca 2 ";
        await screen.Decide();
        Assert.Equal(new LegacyContractorChoice("Create", Code: "DOSTAWCA 2"), api.Decisions[^1].Choice);
        Assert.Equal(("0002", "gotowy", true), (screen.Contractor!.Row.Key, (string?)screen.Current!.Cell("State"), screen.CanUndoDecision));
        await screen.UndoDecision();
        Assert.Equal(("do decyzji", null), ((string?)screen.Current!.Cell("State"), api.Decisions[^1].Choice));
        await screen.DecideAll(); // tylko wiersz z propozycją
        Assert.Equal("gotowy: 2 · do decyzji: 1", screen.FooterText);

        api.Stale = true;
        await screen.Move();
        Assert.Contains("Odśwież", messages[^1], StringComparison.Ordinal);
        api.Stale = false;
        await screen.Refresh();
        await screen.Move();
        Assert.Equal("Przeniesiono kontrahentów. Nowi: 1, połączeni z istniejącymi: 1. Czekają na decyzję: 1.", messages[^1]);
        Assert.Equal(("przeniesiony: 2 · do decyzji: 1", false), (screen.FooterText, screen.CanMove));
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

    // Krok 2: niezależne od paczki pozycje pokazujące każdy rodzaj panelu; zapis działa jak na serwerze — zmienia stan wiersza.
    public bool Stale;
    public readonly List<LegacyMappingWrite> SavedMappings = [];
    public readonly List<LegacyContractorDecisionWrite> Decisions = [];
    private LegacyMappingRow[] mappings = [
        new(LegacyMappingKinds.DocumentKind, "FS|S", "FS", "Faktura sprzedaży", 120, 2021, 2023, null, new(1), null, null),
        new(LegacyMappingKinds.Vat, "S|K|23", "S / K / 23", "Sprzedaż, rodzaj K, stawka 23", 4, 2022, 2022, null, null, "Wybierz kategorię VAT, stawkę i rejestr.", null),
        new(LegacyMappingKinds.Category, "S9|0", "S9", "Kategoria spoza słownika", 2, 2021, 2021, null, null, "Wybierz kategorię albo „bez ujęcia w księdze”.", null),
        new(LegacyMappingKinds.Country, "PL", "PL", "Polska", 3, null, null, null, new(CountryCode: "PL"), null, null)];
    private static readonly LegacyContractorOption[] ContractorOptions = [new(new("Create"), "Nowy kontrahent"), new(new("SameAs", SameAsKey: "0001"), "Ten sam co 0001 Odbiorca")];
    private LegacyContractorRow[] contractors = [
        new("0000", "Własna firma", "FIRMA", null, "PL", LegacyContractorStates.Ready, new("Own"), null, [], "własna firma", null, false),
        new("0001", "Odbiorca", "ODBIORCA", "1111111111", "PL", LegacyContractorStates.Decision, null, new("Create", Code: "ODBIORCA"), ContractorOptions[..1], "", "Nie ma numeru w rejestrze.", false),
        new("0002", "Dostawca", "DOSTAWCA", "1111111111", "PL", LegacyContractorStates.Decision, null, null, ContractorOptions, "", "Ten sam NIP ma kontrahent 0001.", false)];

    private LegacyMappingView MappingView => new(mappings, [new(1, "FS — Faktura sprzedaży")], [new(1, "SPRZEDAZ")], [new(1, "TAXABLE")], [new(1, "23%")], [new(1, "Sprzedaż")]);
    private LegacyContractorView ContractorView => new(contractors, $"plan-{Decisions.Count}");
    private void Check(string? token) { if (Stale || token != ContractorView.PlanToken) throw new ApiException(409, "Dane zmieniły się od pokazania listy. Odśwież ją.") { Code = "legacy_plan_stale" }; }

    Task<LegacyMappingView> IVatowiecApiClient.LegacyMappings(Guid companyId, int batchId) => Task.FromResult(MappingView);
    Task<LegacyMappingView> IVatowiecApiClient.SaveLegacyMappings(Guid companyId, int batchId, LegacyMappingWrite[] values)
    {
        SavedMappings.AddRange(values);
        mappings = [.. mappings.Select(x => values.FirstOrDefault(v => (v.Kind, v.Key) == (x.Kind, x.Key)) is { } v ? x with { Target = v.Target, Proposal = null, Remark = null, RowVersion = $"v{SavedMappings.Count}" } : x)];
        return Task.FromResult(MappingView);
    }
    Task<LegacyContractorView> IVatowiecApiClient.LegacyContractors(Guid companyId, int batchId) => Task.FromResult(ContractorView);
    Task<LegacyContractorView> IVatowiecApiClient.DecideLegacyContractors(Guid companyId, int batchId, LegacyContractorDecisions value)
    {
        Check(value.PlanToken);
        Decisions.AddRange(value.Items);
        contractors = [.. contractors.Select(x => value.Items.FirstOrDefault(v => v.Key == x.Key) is { } v
            ? x with { Choice = v.Choice, IsDecided = v.Choice is not null, State = v.Choice is null ? LegacyContractorStates.Decision : LegacyContractorStates.Ready } : x)];
        return Task.FromResult(ContractorView);
    }
    Task<LegacyContractorMoved> IVatowiecApiClient.MoveLegacyContractors(Guid companyId, int batchId, LegacyContractorMove value)
    {
        Check(value.PlanToken);
        var ready = contractors.Where(x => x.State == LegacyContractorStates.Ready).ToArray();
        contractors = [.. contractors.Select(x => x.State == LegacyContractorStates.Ready ? x with { State = LegacyContractorStates.Moved, IsDecided = false } : x)];
        return Task.FromResult(new LegacyContractorMoved(ready.Count(x => x.Choice!.Action == "Create"), ready.Count(x => x.Choice!.Action != "Create"), ContractorView));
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

            // Krok 2: panel pod tabelą zatwierdza odpowiednik, potem decyzja i przeniesienie kontrahentów.
            model.LegacyImport!.Tab = LegacyImportViewModel.MappingsTab;
            await Until(() => rows.ItemCount == 4 && Find<Button>(window, "LegacyMappingApproveAll").IsEffectivelyEnabled);
            rows.SelectedIndex = 1;
            await Until(() => Find<Border>(window, "LegacyMappingPanel").IsEffectivelyVisible);
            Find<ComboBox>(window, "LegacyMappingVatCategory").SelectedIndex = 0;
            Find<ComboBox>(window, "LegacyMappingVatRate").SelectedIndex = 1;
            Find<ComboBox>(window, "LegacyMappingVatRegister").SelectedIndex = 1;
            await Until(() => Find<Button>(window, "LegacyMappingApprove").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-slowniki");
            Click(window, "LegacyMappingApprove");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "zatwierdzone");
            model.LegacyImport!.Tab = LegacyImportViewModel.ContractorsTab;
            await Until(() => rows.ItemCount == 3 && Find<Button>(window, "LegacyContractorMove").IsEffectivelyEnabled);
            rows.SelectedIndex = 1;
            await Until(() => Find<TextBox>(window, "LegacyContractorCode").IsEffectivelyVisible && Find<Button>(window, "LegacyContractorDecide").IsEffectivelyEnabled);
            Assert.Equal("ODBIORCA", Find<TextBox>(window, "LegacyContractorCode").Text);
            Snapshot(window, "import-starego-kontrahenci");
            Click(window, "LegacyContractorDecide");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "gotowy" && Find<Button>(window, "LegacyContractorMove").IsEffectivelyEnabled);
            Click(window, "LegacyContractorMove");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "przeniesiony");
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
        public Task<LegacyMappingView> LegacyMappings(Guid companyId, int batchId) => legacy.LegacyMappings(companyId, batchId);
        public Task<LegacyMappingView> SaveLegacyMappings(Guid companyId, int batchId, LegacyMappingWrite[] values) => legacy.SaveLegacyMappings(companyId, batchId, values);
        public Task<LegacyContractorView> LegacyContractors(Guid companyId, int batchId) => legacy.LegacyContractors(companyId, batchId);
        public Task<LegacyContractorView> DecideLegacyContractors(Guid companyId, int batchId, LegacyContractorDecisions value) => legacy.DecideLegacyContractors(companyId, batchId, value);
        public Task<LegacyContractorMoved> MoveLegacyContractors(Guid companyId, int batchId, LegacyContractorMove value) => legacy.MoveLegacyContractors(companyId, batchId, value);
    }
}
