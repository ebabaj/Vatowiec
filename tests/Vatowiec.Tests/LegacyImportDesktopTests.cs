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

    private LegacyImportViewModel Screen(bool canImport = true, string? catalog = null) => new(api, Guid.NewGuid(), canImport, async action =>
    {
        try { await action(); }
        catch (ApiException error) { messages.Add(error.Message); }
    }, messages.Add, catalog: catalog);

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
            Assert.Equal(12, first.Tabs.Length);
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
        // Rodzaj sprzedaży da się oznaczyć jako faktury do paragonów także po zatwierdzeniu.
        screen.Current = screen.Rows[0];
        Assert.True(screen.Mapping!.Row.CanBeReceiptInvoice);
        screen.Mapping.IsReceiptInvoice = true;
        Assert.True(screen.CanApproveMapping);
        await screen.ApproveMapping();
        Assert.True(api.SavedMappings[^1].Target.IsReceiptInvoice);
        Assert.EndsWith(", faktury do paragonów (FP)", (string?)screen.Rows[0].Cell("Target"), StringComparison.Ordinal);

        var reader = await Accepted(LegacyImportViewModel.MappingsTab, false);
        reader.Current = reader.Rows[2];
        reader.Mapping!.Category = reader.Mapping.Categories[0];
        Assert.Equal((false, false), (reader.CanApproveMapping, reader.CanApproveMappings));
    }

    // Uwaga właściciela 2026-12-20: od pozycji „do decyzji” użytkownik sam dochodzi do dokumentu i widzi, co zapisał o nim stary program.
    [Fact]
    public async Task Mappings_LeadToTheirRecords_AndOldProgramEntry()
    {
        var screen = await Accepted(LegacyImportViewModel.MappingsTab);
        Assert.False(screen.CanShowUses);
        screen.Current = screen.Rows[1];
        Assert.Equal("Dokumenty w starym programie: nr wewnętrzny S1 z 01.03.2022 (1/2022); nr wewnętrzny S2 z 11.03.2023 (2/2023); nr wewnętrzny S3 z 12.03.2023 (3/2023) i jeszcze 1.", screen.Mapping!.UsesText);
        screen.Current = screen.Rows[2];
        Assert.Equal("Dokumenty w starym programie: nr wewnętrzny Z1 z 20.03.2023 (bez numeru dokumentu).", screen.Mapping!.UsesText);
        Assert.Equal((true, "Pokaż dokumenty", LegacyImportViewModel.DocumentsTable), (screen.CanShowUses, screen.UsesText, screen.UsesTableId));

        await screen.ShowUses();
        Assert.Equal((LegacyImportViewModel.DocumentsTab, true, "Z1"), (screen.Tab, screen.HasScope, (string?)Assert.Single(screen.Rows).Cell("Key")));
        Assert.Equal("Tylko dokumenty z pozycją słownika „Kategoria księgi: S9”.", screen.ScopeText);
        Assert.Equal(["Księga dokumentów: Data: 20.03.2023 · Kontrahent: —", "Rejestr VAT: brak"], screen.Source.Select(x => $"{x.Title}: {x.Text}"));
        await screen.Refresh();
        Assert.Equal((1, false, true), (screen.Rows.Length, screen.HasSource, screen.HasScope));

        await screen.BackToMappings();
        Assert.Equal((LegacyImportViewModel.MappingsTab, false, "S9"), (screen.Tab, screen.HasScope, ((LegacyMappingRow)screen.Current!.Item).Source));
        await screen.ShowUses();
        await screen.ShowAllRows();
        Assert.Equal((4, "Z1", true), (screen.Rows.Length, screen.Document!.Row.Key, screen.HasSource));
        screen.Current = screen.Rows[0];
        Assert.Equal((false, true), (screen.HasSource, screen.CanShowSource)); // zapis dotyczy tylko zaznaczonego dokumentu
        await screen.ShowSource();
        Assert.Equal((true, false), (screen.HasSource, screen.CanShowSource));

        screen.Tab = LegacyImportViewModel.MappingsTab;
        screen.Current = screen.Rows[3];
        Assert.Equal(("Kontrahenci: nr 0002 Dostawca.", "Pokaż kontrahentów"), (screen.Mapping!.UsesText, screen.UsesText));
        await screen.ShowUses();
        Assert.Equal((LegacyImportViewModel.ContractorsTab, "0002"), (screen.Tab, (string?)Assert.Single(screen.Rows).Cell("Key")));
        screen.Tab = LegacyImportViewModel.DocumentsTab; // zmiana zakładki znosi zawężenie
        Assert.Equal((4, false), (screen.Rows.Length, screen.HasScope));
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

    // ADR-080 §10.12: sama kartoteka — bez zaznaczenia nic się nie przenosi, przenoszą się tylko zaznaczeni „gotowi”.
    [Fact]
    public async Task CatalogContractors_MoveOnlyMarkedRows_AllYears()
    {
        await Accepted(LegacyImportViewModel.ContractorsTab);
        var screen = Screen(catalog: LegacyImportViewModel.ContractorsTab);
        await screen.Load();
        Assert.Equal((LegacyImportViewModel.ContractorsTab, "LegacyContractors", "Kontrahenci ze starego VATowca", false), (screen.Tab, screen.ScreenKey, screen.Title, screen.HasStartYear));
        Assert.Equal([LegacyImportViewModel.FindingsTab, LegacyImportViewModel.ContractorsTab], screen.Tabs);
        Assert.True(api.ContractorReads[^1]);
        Assert.False(screen.CanMoveMarked);
        screen.Current = screen.Rows[1]; // do decyzji — sam nie przejdzie
        Assert.False(screen.CanMoveMarked);
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        Assert.True(screen.CanMoveMarked);
        await screen.MoveMarked();
        Assert.Equal(["0000", "0001"], api.Moves[^1].Keys!);
        Assert.True(api.Moves[^1].AllYears);
        Assert.Contains("Zaznaczonych nieprzeniesionych: 1", messages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task CatalogProducts_DecisionNeedsApproval_ThenMovesWithApprovedTarget()
    {
        await Accepted(LegacyImportViewModel.ProductsTab);
        var screen = Screen(catalog: LegacyImportViewModel.ProductsTab);
        await screen.Load();
        Assert.Equal((LegacyImportViewModel.ProductsTab, LegacyImportViewModel.ProductsTable, "LegacyProducts"), (screen.Tab, screen.TableId, screen.ScreenKey));
        Assert.Equal(("gotowy", "„17” — do wyboru", "usługa"), ((string?)screen.Rows[0].Cell("State"), (string?)screen.Rows[1].Cell("Rate"), (string?)screen.Rows[0].Cell("Type")));
        screen.Marked = screen.Rows;
        Assert.True(screen.CanMoveProducts); // gotowy — tak, do decyzji i przeniesiony — nie
        screen.Marked = [screen.Rows[1]];
        Assert.False(screen.CanMoveProducts);
        var editor = screen.Product!;
        Assert.True(editor.CanEdit);
        Assert.True(screen.CanApproveProduct); // pytanie bez odpowiedzi — zatwierdzenie jest odpowiedzią
        editor.VatRate = editor.VatRates.Single(x => x.Id == 2);
        await screen.ApproveProduct();
        Assert.Equal("zatwierdzony", (string?)screen.Rows[1].Cell("State"));
        Assert.Equal("8", (string?)screen.Rows[1].Cell("Rate"));
        screen.Marked = screen.Rows;
        await screen.MoveProducts();
        var moved = api.ProductMoves[^1].Items;
        Assert.Equal(["1", "2"], moved.Select(x => x.Key));
        Assert.Equal((null, 2), (moved[0].Target, moved[1].Target!.VatRateId));
        Assert.Contains("Przeniesiono do kartoteki towarów i usług: 2", messages[^1], StringComparison.Ordinal);
        Assert.All(screen.Rows, x => Assert.Equal("przeniesiony", (string?)x.Cell("State")));
    }

    [Fact]
    public async Task Contractors_CanBeSkipped_OneByOneOrAllWithoutDocuments()
    {
        var screen = await Accepted(LegacyImportViewModel.ContractorsTab);
        screen.Current = screen.Rows[0];
        Assert.False(screen.CanSkipContractor); // własna firma
        screen.Current = screen.Rows[1];
        await screen.SkipContractor();
        Assert.Equal((new LegacyContractorChoice("Skip"), "pominięty", 2), (api.Decisions[^1].Choice!, (string?)screen.Current!.Cell("State"), (int)screen.Current.Cell("Documents")!));
        Assert.Equal((false, true, false), (screen.CanSkipContractor, screen.CanUndoDecision, screen.Contractor!.CanEdit));
        Assert.Equal("gotowy: 1 · do decyzji: 1 · pominięty: 1", screen.FooterText);

        string? question = null;
        var agree = false;
        Assert.False(screen.CanSkipUnused); // bez okna pytania nie ma zbiorczego pomijania
        screen.Confirm = text => { question = text; return Task.FromResult(agree); };
        await screen.SkipUnused();
        Assert.Equal(("pominięty: 1", true), (screen.FooterText[^12..], question!.Contains("starego programu: 1.", StringComparison.Ordinal)));
        agree = true;
        await screen.SkipUnused();
        Assert.Equal(("gotowy: 1 · pominięty: 2", "0002", false), (screen.FooterText, api.Decisions[^1].Key, screen.CanSkipUnused));
        screen.Marked = screen.Rows;
        await screen.TakeContractor();
        Assert.Equal(("gotowy: 1 · do decyzji: 2", 3), (screen.FooterText, screen.Marked.Count));

        screen.Tab = LegacyImportViewModel.DocumentsTab;
        screen.Current = screen.Rows[3]; // czeka na słowniki — pominąć można od razu
        await screen.SkipDocument();
        Assert.Equal((new LegacyDocumentChoice("Skip"), "pominięty", true, false), (api.DocumentDecisions[^1].Choice!, (string?)screen.Current!.Cell("State"), screen.CanUndoDocument, screen.CanSkipDocument));
    }

    [Fact]
    public async Task ManyMarkedRows_ShareOneDecision()
    {
        var screen = await Accepted(LegacyImportViewModel.ContractorsTab);
        screen.Current = screen.Rows[1];
        await screen.Decide();
        screen.Marked = screen.Rows;
        Assert.Equal((true, false, false, true), (screen.HasMany, screen.HasContractor, screen.CanDecide, screen.CanSkipContractor));
        Assert.Contains("Zaznaczono kontrahentów: 3 (gotowy: 2 · do decyzji: 1)", screen.ManyText, StringComparison.Ordinal);
        Assert.EndsWith(" · zaznaczone: 3", screen.CountText, StringComparison.Ordinal);
        var saved = api.Decisions.Count;

        await screen.SkipContractor(); // także zatwierdzony wcześniej; własna firma zostaje bez zmian
        Assert.Equal(["0001", "0002"], api.Decisions.Skip(saved).Select(x => x.Key));
        Assert.Equal(("gotowy: 1 · pominięty: 2", "Tylko w starym programie zostają kontrahenci: 2. Bez zmian: 1.", 3), (screen.FooterText, messages[^1], screen.Marked.Count));

        await screen.TakeContractor(); // pominięci wracają, propozycje program najpierw pokazuje
        Assert.Equal("gotowy: 1 · do decyzji: 2", screen.FooterText);
        Assert.StartsWith("Do przeniesienia: 0. Do decyzji: 2 — sprawdź propozycje", messages[^1], StringComparison.Ordinal);
        await screen.UndoDecision();
        screen.Marked = [screen.Rows[0], screen.Rows[1]];
        await screen.DecideAll(); // tylko zaznaczeni
        Assert.Equal("gotowy: 2 · do decyzji: 1", screen.FooterText);

        screen.Tab = LegacyImportViewModel.DocumentsTab;
        Assert.Empty(screen.Marked);
        screen.Marked = [screen.Rows[2], screen.Rows[3]];
        Assert.Equal((false, true, true), (screen.HasDocument, screen.CanSkipDocument, screen.CanTakeDocument));
        await screen.SkipDocument();
        Assert.Contains("pominięty: ", screen.FooterText, StringComparison.Ordinal);
        await screen.UndoDocument();
        Assert.Equal("Cofnięto decyzje: " + api.DocumentDecisions.Count(x => x.Choice is null) + ".", messages[^1][..messages[^1].IndexOf('.')] + ".");
        screen.Current = screen.Rows[2];
        screen.Document!.Choice = screen.Document.Options[0];
        await screen.TakeDocument(); // przy jednym zaznaczonym liczy się wybór spod tabeli, nie propozycja
        Assert.Equal((new LegacyDocumentChoice("Create"), "gotowy"), (api.DocumentDecisions[^1].Choice!, (string?)screen.Current!.Cell("State")));

        screen.Tab = LegacyImportViewModel.MappingsTab; // tu odpowiednik wybiera się dla jednej pozycji
        screen.Marked = screen.Rows;
        Assert.Equal((false, 1), (screen.CanMarkMany, screen.Marked.Count));
    }

    // Zgłoszenie #2: rok początkowy ma być widoczny od razu po przyjęciu danych, a nie dopiero w zakładce „Dokumenty”.
    [Fact]
    public async Task StartYear_IsChosenOnAnyTab_AndOpenListFollowsIt()
    {
        var screen = await Accepted(LegacyImportViewModel.ContractorsTab);
        Assert.Equal((true, 3), (screen.HasStartYear, screen.Rows.Length));
        screen.StartYear = screen.StartYears[1];
        Assert.Equal((2023, 2023, 2), (api.StartYear!.Value, screen.StartYear!.Year!.Value, screen.Rows.Length)); // otwarta zakładka ma świeżą listę
        Assert.Equal("Program zaimportuje dane od 2023 r. Już przeniesione zostają.", messages[^1]);
        screen.Tab = LegacyImportViewModel.FindingsTab;
        screen.StartYear = screen.StartYears[0];
        Assert.Equal((null, (int?)null), (api.StartYear, screen.StartYear!.Year));
        screen.Tab = LegacyImportViewModel.ContractorsTab;
        Assert.Equal(3, screen.Rows.Length);
    }

    [Fact]
    public async Task Documents_YearDecisionAndMoveInPortions_ThenVatCheck()
    {
        var screen = await Accepted(LegacyImportViewModel.DocumentsTab);
        Assert.Equal((LegacyImportViewModel.DocumentsTable, "gotowy: 2 · do decyzji: 1 · czeka: 1"), (screen.TableId, screen.FooterText));
        Assert.Equal(["cała historia", "2023"], screen.StartYears.Select(x => x.Text));
        Assert.Equal((true, (int?)null), (screen.HasStartYear, screen.StartYear!.Year));
        screen.StartYear = screen.StartYears[1];
        Assert.Equal((2023, 2023), (api.StartYear!.Value, screen.StartYear!.Year!.Value));
        Assert.Equal("gotowy: 1 · do decyzji: 1 · czeka: 1 · poza zakresem lat: 1", screen.FooterText);
        screen.StartYear = screen.StartYears[0];

        Assert.Equal("Propozycja: Ten sam co FS 3/2023", screen.Rows[2].Cell("Target"));
        screen.Current = screen.Rows[2];
        Assert.Equal(("FS 3/2023 z 12.03.2023, nr wewnętrzny S3 — Odbiorca", true), (screen.Document!.Title, screen.CanDecideDocument));
        screen.Document.Choice = screen.Document.Options[0];
        await screen.DecideDocument();
        Assert.Equal(("gotowy", true, false), ((string?)screen.Current!.Cell("State"), screen.CanUndoDocument, screen.CanDecideDocument));
        await screen.UndoDocument();
        await screen.DecideDocuments();
        Assert.Equal((new LegacyDocumentChoice("Link", 7), false), (api.DocumentDecisions[^1].Choice, screen.CanDecideDocuments));
        screen.Current = screen.Rows[3];
        Assert.Equal((true, "Nie przenoś"), (screen.Document!.CanEdit, Assert.Single(screen.Document.Options).Text)); // „czeka” — można najwyżej pominąć

        await screen.MoveDocuments(); // atrapa przenosi po jednym — jedno kliknięcie wystarcza
        Assert.Equal(3, api.Portions);
        Assert.Contains("Przenoszenie dokumentów… przeniesiono 1, zostało 2.", messages);
        Assert.Equal("Przeniesiono dokumenty. Nowe: 2, połączone z istniejącymi: 1, odświeżone: 0. Czekają na decyzję albo uzupełnienie: 1. Sprawdź zakładkę „Uzgodnienie VAT”.", messages[^1]);
        Assert.False(screen.CanMoveDocuments);
        screen.Current = screen.Rows[0];
        Assert.Equal(1, screen.DocumentToOpen);

        screen.Tab = LegacyImportViewModel.VatCheckTab;
        Assert.Equal((LegacyImportViewModel.VatCheckTable, 2, "zgodne", "różnica"), (screen.TableId, screen.Rows.Length, (string?)screen.Rows[0].Cell("State"), (string?)screen.Rows[1].Cell("State")));
        Assert.Contains("Zgodne: 1 z 2", screen.FooterText, StringComparison.Ordinal);
        Assert.Contains("z 06.2023: 12,34 zł", screen.FooterText, StringComparison.Ordinal);

        var reader = await Accepted(LegacyImportViewModel.DocumentsTab, false);
        Assert.Equal((false, false), (reader.CanMoveDocuments, reader.CanDecideDocuments));
    }

    [Fact]
    public async Task Ledger_FormsMoveAndDecision_ThenTaxCheck()
    {
        var screen = await Accepted(LegacyImportViewModel.LedgerTab);
        Assert.Equal((LegacyImportViewModel.LedgerTable, true, false), (screen.TableId, screen.CanAcceptForms, screen.CanMoveLedger));
        Assert.Contains($"od 01.2023 {IncomeTaxForms.Label(IncomeTaxForms.Scale)} (w Vatowcu nie ustalono)", screen.FooterText, StringComparison.Ordinal);
        await screen.AcceptForms();
        Assert.Equal((false, true), (screen.CanAcceptForms, screen.CanMoveLedger));
        await screen.MoveLedger(); // porcje jednym kliknięciem
        Assert.Contains("Przenoszenie księgi… przeniesiono 1, zostało 1.", messages);
        Assert.Equal("Przeniesiono księgę. Nowe wpisy: 2, odświeżone: 0. Czekają: 1. Sprawdź zakładkę „Uzgodnienie podatku”.", messages[^1]);

        screen.Current = screen.Rows[0];
        Assert.Equal((false, false, 1), (screen.CanTakeOldEntry, screen.CanKeepNewEntry, screen.LedgerDocumentToOpen!.Value));
        screen.Current = screen.Rows[2];
        Assert.Equal((true, true), (screen.CanTakeOldEntry, screen.CanKeepNewEntry));
        await screen.KeepNewEntry();
        Assert.Equal((new LegacyLedgerResolve("ledger-2", "L3", false), "przeniesiony"), (api.Resolved, (string?)screen.Current!.Cell("State")));

        screen.Tab = LegacyImportViewModel.TaxCheckTab;
        Assert.Equal((LegacyImportViewModel.TaxCheckTable, "zgodne", 800m), (screen.TableId, (string?)screen.Rows[0].Cell("State"), (decimal?)screen.Rows[0].Cell("Income")));
        Assert.Equal((null, "nie ustalono"), (screen.Rows[1].Cell("Tax"), (string?)screen.Rows[1].Cell("Form")));
        Assert.StartsWith("Zgodne miesiące: 1 z 2.", screen.FooterText, StringComparison.Ordinal);
        screen.Current = screen.Rows[1];
        Assert.Equal((true, "Nieprzeniesione dokumenty: 1."), (screen.HasRemarkPanel, screen.CurrentRemark));
    }

    [Fact]
    public async Task Closing_ProposedAtOnce_DifferentOnlyWithNote_ThenImportEnds()
    {
        var screen = await Accepted(LegacyImportViewModel.ClosingTab);
        Assert.Equal("do zamknięcia: 1 · wymaga wyjaśnienia: 1" + Environment.NewLine + "Nieprzeniesione pozycje — Dokumenty: 2.", screen.FooterText);
        List<string> questions = [];
        var answer = false;
        screen.Confirm = text => { questions.Add(text); return Task.FromResult(answer); };
        await screen.CloseMonths();
        Assert.Null(api.Closed); // bez zgody nic się nie zamyka
        answer = true;
        await screen.CloseMonths();
        Assert.Equal(new LegacyClosingMonth(ClosedPeriodAreas.Vat, 202301), Assert.Single(api.Closed!.Months!));

        screen.Current = screen.Rows[1];
        Assert.Equal((true, false, "Różnica: koszt -5,00. Inna kwota."), (screen.AsksClosingNotes, screen.CanCloseMonth, screen.CurrentRemark));
        screen.ClosingNotes = "poprawka z korekty";
        await screen.CloseMonth();
        Assert.Equal(("poprawka z korekty", (string?)null), (api.Closed!.Notes, screen.ClosingNotes));

        await screen.Complete();
        Assert.Contains("Nie wszystko przeniesiono — Dokumenty: 2.", questions[^1], StringComparison.Ordinal);
        Assert.Equal((false, true, true), (screen.CanComplete, screen.CanResume, screen.CanImport));
        Assert.Equal(LegacyBatchStates.Completed, screen.Batch!.State);
        screen.Tab = LegacyImportViewModel.AssetsTab;
        Assert.False(screen.CanMoveAssets); // po zakończeniu kroki są tylko do wglądu
        screen.Tab = LegacyImportViewModel.ClosingTab;
        await screen.Resume();
        Assert.Equal((true, LegacyBatchStates.Open), (screen.CanComplete, screen.Batch!.State));
    }

    // ADR-080 §10.11: wycofanie pyta po podglądzie, mówi, co zniknie i co zostaje, a zgoda na otwarcie miesięcy idzie tylko z pytaniem o nie.
    [Fact]
    public async Task Rollback_ShowsWhatGoesAndStays_ThenAsksOnce()
    {
        var screen = await Accepted(LegacyImportViewModel.ClosingTab);
        List<string> questions = [];
        var answer = false;
        screen.Confirm = text => { questions.Add(text); return Task.FromResult(answer); };
        Assert.True(screen.CanRollback);
        await screen.Rollback();
        Assert.Null(api.RolledBack); // bez zgody nic nie znika
        var question = Assert.Single(questions);
        Assert.Contains("dokumenty: 2, wiersze ewidencji VAT: 3, wpisy w księdze: 1", question, StringComparison.Ordinal);
        Assert.Contains("Kontrahenci założeni przez import (4) zostają", question, StringComparison.Ordinal);
        Assert.Contains("FS 7/2023 — zmieniony w Vatowcu po przeniesieniu", question, StringComparison.Ordinal);
        Assert.Contains("zostaną otwarte: VAT 01.2023", question, StringComparison.Ordinal);
        Assert.Contains("Deklaracje JPK_V7 zapisane za 01.2023 zostają bez zmian", question, StringComparison.Ordinal);
        answer = true;
        await screen.Rollback();
        Assert.Equal(("rollback", true), (api.RolledBack!.PlanToken, api.RolledBack.ReopenPeriods));
        Assert.StartsWith("Import wycofany — usunięto: dokumenty: 2", messages[^1], StringComparison.Ordinal);

        api.Rollback = api.Rollback with { Documents = 0, VatEntries = 0, LedgerEntries = 0 };
        questions.Clear();
        await screen.Rollback();
        Assert.Empty(questions);
        Assert.StartsWith("Nie ma nic do wycofania", messages[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Assets_Move_ThenEndKindIsChosenByUser()
    {
        var screen = await Accepted(LegacyImportViewModel.AssetsTab);
        Assert.Equal((LegacyImportViewModel.AssetsTable, true, "gotowy: 1 · czeka: 1"), (screen.TableId, screen.CanMoveAssets, screen.FooterText));
        Assert.Equal((9000m, 202303), ((decimal?)screen.Rows[0].Cell("Net"), (int?)screen.Rows[0].Cell("LastPeriod")));
        await screen.MoveAssets();
        Assert.Equal("Przeniesiono środki trwałe. Nowe karty: 1, odświeżone: 0. Czekają: 1. Sprawdź karty w DOKUMENTY → Środki trwałe.", messages[^1]);
        screen.Current = screen.Rows[0];
        Assert.Equal((false, false, false), (screen.CanTakeOldAsset, screen.CanKeepNewAsset, screen.AsksEndKind));

        screen.Current = screen.Rows[1];
        Assert.Equal((true, false, true), (screen.AsksEndKind, screen.CanTakeOldAsset, screen.HasRemarkPanel));
        screen.EndKind = AssetEventKinds.Label(AssetEventKinds.Sale);
        Assert.True(screen.CanTakeOldAsset);
        await screen.TakeOldAsset();
        Assert.Equal((new LegacyAssetResolve("assets", "002", true, AssetEventKinds.Sale), "przeniesiony"), (api.ResolvedAsset, (string?)screen.Current!.Cell("State")));
        Assert.Null(screen.EndKind);
        Assert.False((await Accepted(LegacyImportViewModel.AssetsTab, false)).CanMoveAssets);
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
        new(LegacyMappingKinds.Vat, "S|K|23", "S / K / 23", "Sprzedaż, rodzaj K, stawka 23", 4, 2022, 2022, null, null, "Wybierz kategorię VAT, stawkę i rejestr.", null)
        { Records = ["S1", "S2", "S3", "Z1"], Examples = [new("S1", new(2022, 3, 1), "1/2022"), new("S2", new(2023, 3, 11), "2/2023"), new("S3", new(2023, 3, 12), "3/2023")] },
        new(LegacyMappingKinds.Category, "S9|0", "S9", "Kategoria spoza słownika", 2, 2021, 2021, null, null, "Wybierz kategorię albo „bez ujęcia w księdze”.", null) { Records = ["Z1"], Examples = [new("Z1", new(2023, 3, 20), "")] },
        new(LegacyMappingKinds.Country, "PL", "PL", "Polska", 3, null, null, null, new(CountryCode: "PL"), null, null) { Records = ["0002"], Examples = [new("0002", null, "Dostawca")] }];
    private static readonly LegacyContractorOption[] ContractorOptions = [new(new("Create"), "Nowy kontrahent"), new(new("SameAs", SameAsKey: "0001"), "Ten sam co 0001 Odbiorca"), new(new("Skip"), "Nie przenoś")];
    private LegacyContractorRow[] contractors = [
        new("0000", "Własna firma", "FIRMA", null, "PL", LegacyContractorStates.Ready, new("Own"), null, [], "własna firma", null, false),
        new("0001", "Odbiorca", "ODBIORCA", "1111111111", "PL", LegacyContractorStates.Decision, null, new("Create", Code: "ODBIORCA"), [ContractorOptions[0], ContractorOptions[2]], "", "Nie ma numeru w rejestrze.", false, 2),
        new("0002", "Dostawca", "DOSTAWCA", "1111111111", "PL", LegacyContractorStates.Decision, null, null, ContractorOptions, "", "Ten sam NIP ma kontrahent 0001.", false)];

    private LegacyMappingView MappingView => new(mappings, [new(1, "FS — Faktura sprzedaży")], [new(1, "SPRZEDAZ")], [new(1, "TAXABLE")], [new(1, "23%")], [new(1, "Sprzedaż")]);
    private LegacyContractorView ContractorView => new(StartYear is null ? contractors : contractors[..2], $"plan-{Decisions.Count}");
    private void Check(string? token) { if (Stale || token != ContractorView.PlanToken) throw new ApiException(409, "Dane zmieniły się od pokazania listy. Odśwież ją.") { Code = "legacy_plan_stale" }; }

    Task<LegacyMappingView> IVatowiecApiClient.LegacyMappings(Guid companyId, int batchId) => Task.FromResult(MappingView);
    Task<LegacyMappingView> IVatowiecApiClient.SaveLegacyMappings(Guid companyId, int batchId, LegacyMappingWrite[] values)
    {
        SavedMappings.AddRange(values);
        mappings = [.. mappings.Select(x => values.FirstOrDefault(v => (v.Kind, v.Key) == (x.Kind, x.Key)) is { } v ? x with { Target = v.Target, Proposal = null, Remark = null, RowVersion = $"v{SavedMappings.Count}" } : x)];
        return Task.FromResult(MappingView);
    }
    public readonly List<bool> ContractorReads = [];
    Task<LegacyContractorView> IVatowiecApiClient.LegacyContractors(Guid companyId, int batchId, bool allYears) { ContractorReads.Add(allYears); return Task.FromResult(ContractorView); }
    Task<LegacyContractorView> IVatowiecApiClient.DecideLegacyContractors(Guid companyId, int batchId, LegacyContractorDecisions value)
    {
        Check(value.PlanToken);
        Decisions.AddRange(value.Items);
        contractors = [.. contractors.Select(x => value.Items.FirstOrDefault(v => v.Key == x.Key) is { } v
            ? x with { Choice = v.Choice, IsDecided = v.Choice is not null, State = v.Choice is null ? LegacyContractorStates.Decision : v.Choice.Action == "Skip" ? LegacyContractorStates.Skipped : LegacyContractorStates.Ready } : x)];
        return Task.FromResult(ContractorView);
    }
    Task<LegacyContractorMoved> IVatowiecApiClient.MoveLegacyContractors(Guid companyId, int batchId, LegacyContractorMove value)
    {
        Check(value.PlanToken);
        Moves.Add(value);
        bool Goes(LegacyContractorRow x) => x.State == LegacyContractorStates.Ready && (value.Keys is null || value.Keys.Contains(x.Key));
        var ready = contractors.Where(Goes).ToArray();
        contractors = [.. contractors.Select(x => Goes(x) ? x with { State = LegacyContractorStates.Moved, IsDecided = false } : x)];
        return Task.FromResult(new LegacyContractorMoved(ready.Count(x => x.Choice!.Action == "Create"), ready.Count(x => x.Choice!.Action != "Create"), ContractorView));
    }

    public readonly List<LegacyContractorMove> Moves = [];

    // §10.12: towary i usługi — pozycja 2 ma pytanie o stawkę, pozycja 3 jest już przeniesiona.
    public readonly List<LegacyProductMove> ProductMoves = [];
    private LegacyProductRow[] products = [
        new("1", "Usługa próbna", "USL", "U", "usł", "23", null, true, LegacyProductStates.Ready, new("Usługa próbna", "USL", "Service", "usł", VatRateId: 1), [], null, null),
        new("2", "Towar próbny", null, "T", "szt", "17", null, true, LegacyProductStates.Decision, new("Towar próbny", null, "Goods", "szt"), [new(LegacyProductFields.VatRate, "Stawki „17” nie ma w słowniku — wybierz stawkę.")], null, null),
        new("3", "Towar przeniesiony", null, "T", "kg", "5", null, true, LegacyProductStates.Moved, new("Towar przeniesiony", null, "Goods", "kg"), [], null, 9)];
    private LegacyProductView ProductView => new(products, $"products-{ProductMoves.Count}", [new(1, "23"), new(2, "8")], [new(1, "TAXABLE")], [new(1, "Sprzedaż towarów")], [new(1, "GTU_01")]);
    Task<LegacyProductView> IVatowiecApiClient.LegacyProducts(Guid companyId, int batchId) => Task.FromResult(ProductView);
    Task<LegacyProductMoved> IVatowiecApiClient.MoveLegacyProducts(Guid companyId, int batchId, LegacyProductMove value)
    {
        if (value.PlanToken != ProductView.PlanToken) throw new ApiException(409, "Dane zmieniły się od pokazania listy. Odśwież ją.") { Code = "legacy_plan_stale" };
        ProductMoves.Add(value);
        products = [.. products.Select(x => value.Items.Any(i => i.Key == x.Key) ? x with { State = LegacyProductStates.Moved, ProductId = 20 } : x)];
        return Task.FromResult(new LegacyProductMoved(value.Items.Length, ProductView));
    }

    // Krok 3: porcja atrapy to jeden dokument.
    public int? StartYear;
    public int Portions;
    public readonly List<LegacyDocumentDecisionWrite> DocumentDecisions = [];
    private static readonly LegacyDocumentOption[] DocumentOptions = [new(new("Create"), "Nowy dokument"), new(new("Link", 7), "Ten sam co FS 3/2023")];
    private LegacyDocumentRow[] documents = [
        new("S1", new(2022, 3, 1), "FS", "1/2022", "Odbiorca", 1230m, 202203, 1000m, 230m, LegacyDocumentStates.Ready, new("Create"), null, DocumentOptions[..1], "Nowy dokument", null, false, null),
        new("S2", new(2023, 3, 11), "FS", "2/2023", "Odbiorca", 123m, 202303, 100m, 23m, LegacyDocumentStates.Ready, new("Create"), null, DocumentOptions[..1], "Nowy dokument", null, false, null),
        new("S3", new(2023, 3, 12), "FS", "3/2023", "Odbiorca", 246m, 202303, 200m, 46m, LegacyDocumentStates.Decision, null, new("Link", 7), DocumentOptions, "", "Taki dokument jest już w Vatowcu — ten sam kontrahent, numer i data.", false, null),
        new("Z1", new(2023, 3, 20), "FZ", "A/4", "Dostawca", 50m, null, null, null, LegacyDocumentStates.Waiting, null, null, [new(new("Skip"), "Nie przenoś")], "", "Najpierw zatwierdź rodzaj dokumentu w zakładce „Słowniki”.", false, null)];
    private LegacyDocumentView DocumentView => new([.. documents.Select(x => x.State == LegacyDocumentStates.Ready && x.Date!.Value.Year < StartYear ? x with { State = LegacyDocumentStates.Outside, Choice = null } : x)],
        $"docs-{StartYear}-{DocumentDecisions.Count}-{Portions}", StartYear, [2022, 2023]);
    private void CheckDocuments(string? token) { if (token != DocumentView.PlanToken) throw new ApiException(409, "Lista dokumentów zmieniła się w tym czasie. Odśwież ją i sprawdź jeszcze raz.") { Code = "legacy_plan_stale" }; }

    Task<LegacyDocumentView> IVatowiecApiClient.LegacyDocuments(Guid companyId, int batchId) => Task.FromResult(DocumentView);
    Task<LegacySourceRecord> IVatowiecApiClient.LegacyDocumentSource(Guid companyId, int batchId, string key) => Task.FromResult(new LegacySourceRecord(key,
        [new("Księga dokumentów", [[new("Data", "20.03.2023"), new("Kontrahent", "—")]]), new("Rejestr VAT", [])]));
    Task<LegacyDocumentView> IVatowiecApiClient.SetLegacyStartYear(Guid companyId, int batchId, LegacyStartYear value)
    {
        StartYear = value.Year;
        for (var i = 0; i < Batches.Count; i++) Batches[i] = (Batches[i].Batch with { StartYear = value.Year }, Batches[i].Content);
        return Task.FromResult(DocumentView);
    }
    Task<LegacyDocumentView> IVatowiecApiClient.DecideLegacyDocuments(Guid companyId, int batchId, LegacyDocumentDecisions value)
    {
        CheckDocuments(value.PlanToken);
        DocumentDecisions.AddRange(value.Items);
        documents = [.. documents.Select(x => value.Items.FirstOrDefault(v => v.Key == x.Key) is { } v
            ? x with { Choice = v.Choice, IsDecided = v.Choice is not null, State = v.Choice is null ? LegacyDocumentStates.Decision : v.Choice.Action == "Skip" ? LegacyDocumentStates.Skipped : LegacyDocumentStates.Ready } : x)];
        return Task.FromResult(DocumentView);
    }
    Task<LegacyDocumentMoved> IVatowiecApiClient.MoveLegacyDocuments(Guid companyId, int batchId, LegacyDocumentMove value)
    {
        CheckDocuments(value.PlanToken);
        Portions++;
        var one = documents.First(x => x.State == LegacyDocumentStates.Ready);
        documents = [.. documents.Select(x => x.Key == one.Key ? x with { State = LegacyDocumentStates.Moved, IsDecided = false, DocumentId = one.Choice!.DocumentId ?? Portions } : x)];
        var isNew = one.Choice!.Action == LegacyDocumentActions.Create;
        return Task.FromResult(new LegacyDocumentMoved(isNew ? 1 : 0, isNew ? 0 : 1, 0, documents.Count(x => x.State == LegacyDocumentStates.Ready), DocumentView));
    }
    Task<LegacyVatCheck> IVatowiecApiClient.LegacyVatCheck(Guid companyId, int batchId) => Task.FromResult(new LegacyVatCheck([
        new(202303, VatRegisterSides.Sale, 2, 300m, 69m, 69m, 2, 300m, 69m, null),
        new(202303, VatRegisterSides.Purchase, 1, 40m, 10m, null, 0, 0m, 0m, "Nieprzeniesione dokumenty: 1.")], 202306, 12.34m));

    public LegacyRollbackRequest? RolledBack;
    public LegacyRollbackView Rollback = new(2, 3, 1, 0, 0, 0, [new("FS 7/2023", "zmieniony w Vatowcu po przeniesieniu")], [new(ClosedPeriodAreas.Vat, 202301)], [202301], 4, "rollback");
    Task<LegacyRollbackView> IVatowiecApiClient.LegacyRollback(Guid companyId) => Task.FromResult(Rollback);
    Task<LegacyRollbackView> IVatowiecApiClient.RollbackLegacyImport(Guid companyId, LegacyRollbackRequest value) { RolledBack = value; return Task.FromResult(Rollback); }
    public LegacyClosingRequest? Closed;
    private bool completed;
    private LegacyClosingRow[] months = [new(ClosedPeriodAreas.Vat, 202301, LegacyClosingStates.Proposed, null, null, null, null),
        new(ClosedPeriodAreas.Pit, 202301, LegacyClosingStates.Differs, "koszt -5,00", "Inna kwota.", null, null)];
    private LegacyClosingView ClosingView() => new(months, [new("Dokumenty", 2)], completed, "closing");
    Task<LegacyClosingView> IVatowiecApiClient.LegacyClosing(Guid companyId, int batchId) => Task.FromResult(ClosingView());
    Task<LegacyClosingView> IVatowiecApiClient.CloseLegacyMonths(Guid companyId, int batchId, LegacyClosingRequest value)
    {
        Closed = value;
        months = [.. months.Select(x => value.Months!.Contains(new(x.Area, x.Period)) ? x with { State = LegacyClosingStates.Closed, Notes = value.Notes, ActorName = "Anna" } : x)];
        return Task.FromResult(ClosingView());
    }
    Task<LegacyClosingView> IVatowiecApiClient.CompleteLegacyImport(Guid companyId, int batchId, LegacyCompletion value)
    {
        completed = value.Completed;
        for (var i = 0; i < Batches.Count; i++) Batches[i] = (Batches[i].Batch with { State = completed ? LegacyBatchStates.Completed : LegacyBatchStates.Open }, Batches[i].Content);
        return Task.FromResult(ClosingView());
    }
    public LegacyAssetResolve? ResolvedAsset;
    private LegacyAssetRow[] assets = [
        new("001", LegacyLedgerStates.Ready, AssetStatuses.FixedAsset, "1", "Frezarka", "412", new(2022, 12, 5), 12000m, 10m, 3, 3000m, 3000m, 202303, null, null, null, null),
        new("002", LegacyLedgerStates.Waiting, AssetStatuses.FixedAsset, "2", "Laptop", "487", new(2020, 1, 5), 5000m, 30m, 12, 1500m, 1500m, 202101, new(2021, 1, 20), "sprzedany",
            "Wybierz rodzaj wykreślenia pod tabelą i kliknij „Weź ze starego”.", null) { NeedsEndKind = true, CanUseOld = true }];
    private LegacyAssetView AssetMoved(string key)
    {
        assets = [.. assets.Select(x => x.Key == key ? x with { State = LegacyLedgerStates.Moved, Remark = null, AssetId = 1 } : x)];
        return new(assets, "assets");
    }
    Task<LegacyAssetView> IVatowiecApiClient.LegacyAssets(Guid companyId, int batchId) => Task.FromResult(new LegacyAssetView(assets, "assets"));
    Task<LegacyAssetMoved> IVatowiecApiClient.MoveLegacyAssets(Guid companyId, int batchId, LegacyAssetMove value) => Task.FromResult(new LegacyAssetMoved(1, 0, AssetMoved("001")));
    Task<LegacyAssetView> IVatowiecApiClient.ResolveLegacyAsset(Guid companyId, int batchId, LegacyAssetResolve value)
    {
        ResolvedAsset = value;
        return Task.FromResult(AssetMoved(value.Key));
    }

    public LegacyLedgerResolve? Resolved;
    private int ledgerStep;
    private LegacyTaxForm[] forms = [new(202301, IncomeTaxForms.Scale, IncomeTaxForms.Label(IncomeTaxForms.Scale), null)];
    private LegacyLedgerRow[] ledger = [
        new("L1", LegacyLedgerStates.Waiting, null, 202303, 1, new(2023, 3, 11), "FS", "2/2023", "Odbiorca", 1000m, 0m, "Nie ustalono formy opodatkowania na 2023-03.", 1),
        new("L2", LegacyLedgerStates.Waiting, null, 202303, 2, new(2023, 3, 12), "FZ", "A/4", "Dostawca", 0m, 200m, "Nie ustalono formy opodatkowania na 2023-03.", 2),
        new("L3", LegacyLedgerStates.Changed, LegacyLedgerTargets.Kpir, 202304, null, new(2023, 4, 2), "FZ", "A/5", "Dostawca", 0m, 60m, "Wpis zmieniono w starym programie i w Vatowcu. Wybierz, która wersja zostaje.", 3) { CanUseOld = true }];
    private LegacyLedgerView LedgerView => new(ledger, forms, $"ledger-{ledgerStep}");
    private void Ledger(string key, string state) => ledger = [.. ledger.Select(x => x.Key == key ? x with { State = state, Target = LegacyLedgerTargets.Kpir, Remark = null } : x)];
    Task<LegacyLedgerView> IVatowiecApiClient.LegacyLedger(Guid companyId, int batchId) => Task.FromResult(LedgerView);
    Task<LegacyLedgerView> IVatowiecApiClient.AcceptLegacyTaxForms(Guid companyId, int batchId, LegacyLedgerMove value)
    {
        forms = [forms[0] with { Current = forms[0].Form }];
        Ledger("L1", LegacyLedgerStates.Ready); Ledger("L2", LegacyLedgerStates.Ready);
        return Task.FromResult(LedgerView);
    }
    Task<LegacyLedgerMoved> IVatowiecApiClient.MoveLegacyLedger(Guid companyId, int batchId, LegacyLedgerMove value)
    {
        ledgerStep++;
        Ledger(ledger.First(x => x.State == LegacyLedgerStates.Ready).Key, LegacyLedgerStates.Moved);
        return Task.FromResult(new LegacyLedgerMoved(1, 0, ledger.Count(x => x.State == LegacyLedgerStates.Ready), LedgerView));
    }
    Task<LegacyLedgerView> IVatowiecApiClient.ResolveLegacyLedger(Guid companyId, int batchId, LegacyLedgerResolve value)
    {
        Resolved = value;
        Ledger(value.Key, LegacyLedgerStates.Moved);
        return Task.FromResult(LedgerView);
    }
    Task<LegacyTaxCheck> IVatowiecApiClient.LegacyTaxCheck(Guid companyId, int batchId) => Task.FromResult(new LegacyTaxCheck([
        new(202303, IncomeTaxForms.Scale, 1000m, 1000m, 200m, 200m, 1000m, 200m, new(202303, "", 1000m, 200m, 800m, 0m, 0m, 800m, 96m, 96m, 96m, new(2023, 4, 20)), null),
        new(202304, null, 0m, 0m, 60m, 0m, 1000m, 200m, null, "Nieprzeniesione dokumenty: 1.")]));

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
            rows.SelectedIndex = 2;
            await Until(() => Find<Button>(window, "LegacyMappingUses").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-slowniki-dokumenty");
            Click(window, "LegacyMappingUses");
            await Until(() => rows.ItemCount == 1 && Find<ScrollViewer>(window, "LegacyDocumentSourcePanel").IsEffectivelyVisible);
            Snapshot(window, "import-starego-zapis-dokumentu");
            Click(window, "LegacyScopeBack");
            await Until(() => rows.ItemCount == 4 && rows.SelectedIndex == 2);
            rows.SelectedIndex = 1;
            await Until(() => Find<ComboBox>(window, "LegacyMappingVatCategory").IsEffectivelyVisible);
            Find<ComboBox>(window, "LegacyMappingVatCategory").SelectedIndex = 0;
            Find<ComboBox>(window, "LegacyMappingVatRate").SelectedIndex = 1;
            Find<ComboBox>(window, "LegacyMappingVatRegister").SelectedIndex = 1;
            await Until(() => Find<Button>(window, "LegacyMappingApprove").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-slowniki");
            Click(window, "LegacyMappingApprove");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "zatwierdzone");
            model.LegacyImport!.Tab = LegacyImportViewModel.ContractorsTab;
            await Until(() => rows.ItemCount == 3 && Find<Button>(window, "LegacyContractorMove").IsEffectivelyEnabled);
            rows.SelectedIndex = 2;
            await Until(() => Find<Button>(window, "LegacyContractorSkip").IsEffectivelyEnabled);
            Click(window, "LegacyContractorSkip");
            await Until(() => (string?)model.LegacyImport!.Rows[2].Cell("State") == "pominięty" && Find<Button>(window, "LegacyContractorUndo").IsEffectivelyEnabled);
            await Until(() => rows.SelectedIndex == 2); // zaznaczenie zostaje na tym samym kontrahencie
            Snapshot(window, "import-starego-nie-przenos");
            Click(window, "LegacyContractorUndo");
            await Until(() => (string?)model.LegacyImport!.Rows[2].Cell("State") == "do decyzji" && Find<Button>(window, "LegacyContractorSkip").IsEffectivelyEnabled);
            // Shift+strzałka rozszerza zaznaczenie: jedna decyzja dla zaznaczonych, a panel jednego kontrahenta znika.
            rows.SelectedIndex = 1;
            await Until(() => rows.ContainerFromIndex(1) is not null && rows.SelectedIndex == 1);
            rows.ContainerFromIndex(1)!.Focus();
            rows.ContainerFromIndex(1)!.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Down, KeyModifiers = Avalonia.Input.KeyModifiers.Shift });
            await Until(() => model.LegacyImport!.Marked.Count == 2 && !Find<TextBox>(window, "LegacyContractorCode").IsEffectivelyVisible);
            Click(window, "LegacyContractorSkip");
            await Until(() => model.LegacyImport!.Rows.Count(x => (string?)x.Cell("State") == "pominięty") == 2 && Find<Button>(window, "LegacyContractorTake").IsEffectivelyEnabled);
            Assert.Equal(2, rows.Selection.SelectedItems.Count); // po zapisie zaznaczenie zostaje
            Snapshot(window, "import-starego-wiele");
            Click(window, "LegacyContractorTake");
            await Until(() => model.LegacyImport!.Rows.Count(x => (string?)x.Cell("State") == "do decyzji") == 2 && Find<Button>(window, "LegacyContractorUndo").IsEffectivelyVisible);
            rows.SelectedIndex = 1;
            await Until(() => Find<TextBox>(window, "LegacyContractorCode").IsEffectivelyVisible && Find<Button>(window, "LegacyContractorDecide").IsEffectivelyEnabled);
            Assert.Equal("ODBIORCA", Find<TextBox>(window, "LegacyContractorCode").Text);
            // Przestawienie wierszy (np. sortowanie) nie kasuje niezapisanego wyboru ani zaznaczenia.
            Find<TextBox>(window, "LegacyContractorCode").Text = "WPISANY";
            await model.LegacyImport!.Arrange();
            await Until(() => rows.SelectedIndex == 1);
            Assert.Equal("WPISANY", Find<TextBox>(window, "LegacyContractorCode").Text);
            Find<TextBox>(window, "LegacyContractorCode").Text = "ODBIORCA";
            Snapshot(window, "import-starego-kontrahenci");
            Click(window, "LegacyContractorDecide");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "gotowy" && Find<Button>(window, "LegacyContractorMove").IsEffectivelyEnabled);
            Click(window, "LegacyContractorMove");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "przeniesiony");

            // Krok 3: rok początkowy, decyzja o dokumencie, przeniesienie i uzgodnienie VAT.
            model.LegacyImport!.Tab = LegacyImportViewModel.DocumentsTab;
            await Until(() => rows.ItemCount == 4 && Find<Button>(window, "LegacyDocumentMove").IsEffectivelyEnabled);
            var years = Find<ComboBox>(window, "LegacyStartYear");
            Assert.Equal((true, 2, 0), (years.IsEffectivelyVisible, years.ItemCount, years.SelectedIndex));
            years.SelectedIndex = 1;
            await Until(() => (string?)model.LegacyImport!.Rows[0].Cell("State") == "poza zakresem lat");
            years.SelectedIndex = 0;
            await Until(() => (string?)model.LegacyImport!.Rows[0].Cell("State") == "gotowy");
            rows.SelectedIndex = 2;
            await Until(() => Find<ComboBox>(window, "LegacyDocumentChoice").IsEffectivelyVisible && Find<Button>(window, "LegacyDocumentDecide").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-dokumenty");
            Click(window, "LegacyDocumentDecide");
            await Until(() => (string?)model.LegacyImport!.Rows[2].Cell("State") == "gotowy" && Find<Button>(window, "LegacyDocumentMove").IsEffectivelyEnabled);
            Click(window, "LegacyDocumentMove");
            await Until(() => model.LegacyImport!.Rows.Count(x => (string?)x.Cell("State") == "przeniesiony") == 3);
            model.LegacyImport!.Tab = LegacyImportViewModel.VatCheckTab;
            await Until(() => rows.ItemCount == 2);
            Assert.True(years.IsEffectivelyVisible);
            Snapshot(window, "import-starego-uzgodnienie");

            // Krok 4: formy opodatkowania, przeniesienie księgi, decyzja i uzgodnienie podatku.
            model.LegacyImport!.Tab = LegacyImportViewModel.LedgerTab;
            await Until(() => rows.ItemCount == 3 && Find<Button>(window, "LegacyFormsAccept").IsEffectivelyEnabled);
            Click(window, "LegacyFormsAccept");
            await Until(() => Find<Button>(window, "LegacyLedgerMove").IsEffectivelyEnabled);
            Click(window, "LegacyLedgerMove");
            await Until(() => model.LegacyImport!.Rows.Count(x => (string?)x.Cell("State") == "przeniesiony") == 2);
            rows.SelectedIndex = 2;
            await Until(() => Find<Button>(window, "LegacyLedgerKeep").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-ksiega");
            Click(window, "LegacyLedgerTakeOld");
            await Until(() => model.LegacyImport!.Rows.All(x => (string?)x.Cell("State") == "przeniesiony"));
            model.LegacyImport!.Tab = LegacyImportViewModel.TaxCheckTab;
            await Until(() => rows.ItemCount == 2);
            Snapshot(window, "import-starego-uzgodnienie-podatku");

            // Krok 5: środki trwałe i rodzaj wykreślenia wybrany pod tabelą.
            model.LegacyImport!.Tab = LegacyImportViewModel.AssetsTab;
            await Until(() => rows.ItemCount == 2 && Find<Button>(window, "LegacyAssetMove").IsEffectivelyEnabled);
            Click(window, "LegacyAssetMove");
            await Until(() => (string?)model.LegacyImport!.Rows[0].Cell("State") == "przeniesiony");
            rows.SelectedIndex = 1;
            await Until(() => Find<ComboBox>(window, "LegacyAssetEndKind").IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "LegacyAssetTakeOld").IsEffectivelyEnabled);
            Find<ComboBox>(window, "LegacyAssetEndKind").SelectedIndex = 0;
            await Until(() => Find<Button>(window, "LegacyAssetTakeOld").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-srodki");
            Click(window, "LegacyAssetTakeOld");
            await Until(() => model.LegacyImport!.Rows.All(x => (string?)x.Cell("State") == "przeniesiony"));

            // Zakończenie: wyjaśnienie różnicy pod tabelą odblokowuje zamknięcie miesiąca.
            model.LegacyImport!.Tab = LegacyImportViewModel.ClosingTab;
            await Until(() => rows.ItemCount == 2 && Find<Button>(window, "LegacyComplete").IsEffectivelyEnabled);
            rows.SelectedIndex = 1;
            await Until(() => Find<TextBox>(window, "LegacyClosingNotes").IsEffectivelyVisible);
            Assert.False(Find<Button>(window, "LegacyCloseMonth").IsEffectivelyEnabled);
            Find<TextBox>(window, "LegacyClosingNotes").Text = "poprawka z korekty";
            await Until(() => Find<Button>(window, "LegacyCloseMonth").IsEffectivelyEnabled);
            Snapshot(window, "import-starego-zakonczenie");
            Click(window, "LegacyCloseMonth");
            await Until(() => (string?)model.LegacyImport!.Rows[1].Cell("State") == "zamknięty");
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
        public Task<LegacyContractorView> LegacyContractors(Guid companyId, int batchId, bool allYears = false) => legacy.LegacyContractors(companyId, batchId, allYears);
        public Task<LegacyProductView> LegacyProducts(Guid companyId, int batchId) => legacy.LegacyProducts(companyId, batchId);
        public Task<LegacyProductMoved> MoveLegacyProducts(Guid companyId, int batchId, LegacyProductMove value) => legacy.MoveLegacyProducts(companyId, batchId, value);
        public Task<LegacyContractorView> DecideLegacyContractors(Guid companyId, int batchId, LegacyContractorDecisions value) => legacy.DecideLegacyContractors(companyId, batchId, value);
        public Task<LegacyContractorMoved> MoveLegacyContractors(Guid companyId, int batchId, LegacyContractorMove value) => legacy.MoveLegacyContractors(companyId, batchId, value);
        public Task<LegacyDocumentView> LegacyDocuments(Guid companyId, int batchId) => legacy.LegacyDocuments(companyId, batchId);
        public Task<LegacySourceRecord> LegacyDocumentSource(Guid companyId, int batchId, string key) => legacy.LegacyDocumentSource(companyId, batchId, key);
        public Task<LegacyDocumentView> SetLegacyStartYear(Guid companyId, int batchId, LegacyStartYear value) => legacy.SetLegacyStartYear(companyId, batchId, value);
        public Task<LegacyDocumentView> DecideLegacyDocuments(Guid companyId, int batchId, LegacyDocumentDecisions value) => legacy.DecideLegacyDocuments(companyId, batchId, value);
        public Task<LegacyDocumentMoved> MoveLegacyDocuments(Guid companyId, int batchId, LegacyDocumentMove value) => legacy.MoveLegacyDocuments(companyId, batchId, value);
        public Task<LegacyVatCheck> LegacyVatCheck(Guid companyId, int batchId) => legacy.LegacyVatCheck(companyId, batchId);
        public Task<LegacyLedgerView> LegacyLedger(Guid companyId, int batchId) => legacy.LegacyLedger(companyId, batchId);
        public Task<LegacyLedgerMoved> MoveLegacyLedger(Guid companyId, int batchId, LegacyLedgerMove value) => legacy.MoveLegacyLedger(companyId, batchId, value);
        public Task<LegacyLedgerView> ResolveLegacyLedger(Guid companyId, int batchId, LegacyLedgerResolve value) => legacy.ResolveLegacyLedger(companyId, batchId, value);
        public Task<LegacyLedgerView> AcceptLegacyTaxForms(Guid companyId, int batchId, LegacyLedgerMove value) => legacy.AcceptLegacyTaxForms(companyId, batchId, value);
        public Task<LegacyTaxCheck> LegacyTaxCheck(Guid companyId, int batchId) => legacy.LegacyTaxCheck(companyId, batchId);
        public Task<LegacyAssetView> LegacyAssets(Guid companyId, int batchId) => legacy.LegacyAssets(companyId, batchId);
        public Task<LegacyClosingView> LegacyClosing(Guid companyId, int batchId) => legacy.LegacyClosing(companyId, batchId);
        public Task<LegacyClosingView> CloseLegacyMonths(Guid companyId, int batchId, LegacyClosingRequest value) => legacy.CloseLegacyMonths(companyId, batchId, value);
        public Task<LegacyClosingView> CompleteLegacyImport(Guid companyId, int batchId, LegacyCompletion value) => legacy.CompleteLegacyImport(companyId, batchId, value);
        public Task<LegacyAssetMoved> MoveLegacyAssets(Guid companyId, int batchId, LegacyAssetMove value) => legacy.MoveLegacyAssets(companyId, batchId, value);
        public Task<LegacyAssetView> ResolveLegacyAsset(Guid companyId, int batchId, LegacyAssetResolve value) => legacy.ResolveLegacyAsset(companyId, batchId, value);
    }
}
