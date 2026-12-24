using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-080: nawigacja i operacje ekranu IMPORTY → „Import ze starego VATowca” (logika w LegacyImportViewModel).
public sealed partial class MainViewModel
{
    private LegacyImportViewModel? legacyImport;
    private LegacyImportViewModel? lastLegacyImport; // powrót z karty kontrahenta albo dokumentu — ta sama paczka i zakładka
    public LegacyImportViewModel? LegacyImport => legacyImport;
    public bool IsLegacyImportScreen => IsWorkspace && legacyImport != null;
    public bool CanImportLegacy => CanViewDocuments && CanEditDocuments && CanEditContractors;
    public string LegacyImportTableId => legacyImport?.TableId ?? LegacyImportViewModel.FindingsTable;
    public TableViewResponse LegacyImportTableView => View(LegacyImportTableId);
    public TableColumn[] LegacyImportColumns => Visible(LegacyImportTableView);
    public TableSort[] LegacyImportSort => SortOf(LegacyImportTableId);
    public TableFilter[] LegacyImportFilters => FiltersOf(LegacyImportTableId);
    private static bool IsLegacyImportTable(string tableId) => LegacyImportViewModel.Tables.Contains(tableId);

    // Wybór katalogu z dysku — podaje okno. null — użytkownik zrezygnował.
    public Func<string, Task<string?>>? FolderPicker { get; set; }

    public Task OpenLegacyImport() => OpenLegacyImport(null, null);
    // ADR-080 §10.12: IMPORTY → kontrahenci albo towary i usługi ze starego VATowca — sama kartoteka, bez reszty importu.
    public Task OpenLegacyContractors() => OpenLegacyImport(null, LegacyImportViewModel.ContractorsTab);
    public Task OpenLegacyProducts() => OpenLegacyImport(null, LegacyImportViewModel.ProductsTab);
    private Task ReopenLegacyImport() => OpenLegacyImport(lastLegacyImport, lastLegacyImport?.Catalog);
    public string LegacyImportScreenKey => legacyImport?.ScreenKey ?? parkedLegacyImport?.ScreenKey ?? lastLegacyImport?.ScreenKey ?? "LegacyImport";

    private async Task OpenLegacyImport(LegacyImportViewModel? last, string? catalog)
    {
        if (!CanImportLegacy || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenLegacyImport(last, catalog); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = legacyImport = last?.BelongsTo(api, selectedCompany.CompanyId) == true && last.Catalog == catalog ? last : NewLegacyImport(api, selectedCompany.CompanyId, catalog);
        ChangedAll();
        foreach (var id in LegacyImportViewModel.Tables) await ReadTableView(id);
        ChangedAll();
        if (legacyImport == opened) await opened.Load();
    }

    private LegacyImportViewModel NewLegacyImport(IVatowiecApiClient client, Guid companyId, string? catalog)
    {
        var created = new LegacyImportViewModel(client, companyId, CanImportLegacy, Run, Report, SortOf, FiltersOf, catalog)
        { Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false) };
        var table = created.TableId;
        created.PropertyChanged += (_, _) =>
        {
            if (legacyImport != created || created.TableId == table) return;
            table = created.TableId;
            ForgetRecord(); // pasek stanu pokazywałby ID wiersza z poprzedniej zakładki
            foreach (var name in new[] { nameof(LegacyImportTableId), nameof(LegacyImportTableView), nameof(LegacyImportColumns), nameof(LegacyImportSort), nameof(LegacyImportFilters) }) Changed(name);
        };
        WatchScreen(created, () => legacyImport == created, nameof(LegacyImportOperations));
        return created;
    }

    private void CloseLegacyImport()
    {
        parkedLegacyImport = null;
        if (legacyImport is { } open) lastLegacyImport = open;
        legacyImport = null;
    }

    public WorkspaceOperation[] LegacyImportOperations => legacyImport is not { } t ? [] : [
        DocumentOperation("Wskaż katalog…", "LegacyImportChoose", () => Fire(() => ChooseLegacyFolder(t)), () => t.CanImport && FolderPicker != null,
            hint: "Katalog jednej firmy starego VATowca. Program czyta tylko dane księgowe — plików kadrowo-płacowych nie wysyła."),
        DocumentOperation("Przyjmij dane", "LegacyImportAccept", () => Fire(t.AcceptPackage), () => t.CanAccept,
            hint: t.AcceptHint ?? "Zapisuje kopię danych w bazie plików firmy. Dokumentów ani kontrahentów jeszcze nie przenosi."),
        .. LegacyStepOperations(t),
        CloseOperation("LegacyImportClose", CloseDocumentArea)
    ];

    // Operacje kroków zależą od zakładki.
    private WorkspaceOperation[] LegacyStepOperations(LegacyImportViewModel t) => t.Tab switch
    {
        LegacyImportViewModel.MappingsTab => [
            DocumentOperation("Zatwierdź", "LegacyMappingApprove", () => Fire(t.ApproveMapping), () => t.CanApproveMapping, gap: true, hint: "Zatwierdza odpowiednik wybrany pod tabelą dla zaznaczonej pozycji."),
            DocumentOperation("Zatwierdź propozycje", "LegacyMappingApproveAll", () => Fire(t.ApproveMappings), () => t.CanApproveMappings, hint: "Zatwierdza wszystkie propozycje widoczne w tabeli. Pozycje „do decyzji” zostają."),
            DocumentOperation(t.UsesText, "LegacyMappingUses", () => Fire(() => ShowLegacyUses(t)), () => t.CanShowUses, gap: true, hint: "Lista rekordów starego programu, które używają zaznaczonej pozycji."),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true)],
        LegacyImportViewModel.ContractorsTab when t.IsCatalog => [
            DocumentOperation("Przenieś zaznaczonych", "LegacyContractorMoveMarked", () => Fire(t.MoveMarked), () => t.CanMoveMarked, gap: true,
                hint: "Zakłada albo łączy zaznaczonych kontrahentów „gotowych”. Wszystkich zaznaczysz Ctrl+A, wielu — z Shift albo Ctrl. Istniejących kart nie zmienia."),
            DocumentOperation("Zatwierdź kraj", "LegacyContractorCountry", () => Fire(t.ApproveCountry), () => t.CanApproveCountry, gap: true, hint: "Zapisuje kraj podany pod tabelą dla zaznaczonego kontrahenta i wszystkich z tym samym krajem w starym programie."),
            DocumentOperation("Zapisz decyzję", "LegacyContractorDecide", () => Fire(t.Decide), () => t.CanDecide, hint: "Zapisuje wybór spod tabeli dla zaznaczonego kontrahenta."),
            DocumentOperation("Zatwierdź propozycje", "LegacyContractorDecideAll", () => Fire(t.DecideAll), () => t.CanDecideAll, hint: "Zatwierdza propozycje kontrahentów „do decyzji”: zaznaczonych, a bez zaznaczenia wielu — wszystkich widocznych w tabeli."),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true, gap: true)],
        LegacyImportViewModel.ContractorsTab => [
            .. LegacyScopeOperations(t),
            DocumentOperation("Zatwierdź kraj", "LegacyContractorCountry", () => Fire(t.ApproveCountry), () => t.CanApproveCountry, gap: true, hint: "Zapisuje kraj podany pod tabelą dla zaznaczonego kontrahenta i wszystkich z tym samym krajem w starym programie."),
            DocumentOperation("Zapisz decyzję", "LegacyContractorDecide", () => Fire(t.Decide), () => t.CanDecide, gap: true, hint: "Zapisuje wybór spod tabeli dla zaznaczonego kontrahenta."),
            DocumentOperation("Zatwierdź propozycje", "LegacyContractorDecideAll", () => Fire(t.DecideAll), () => t.CanDecideAll, hint: "Zatwierdza propozycje kontrahentów „do decyzji”: zaznaczonych, a bez zaznaczenia wielu — wszystkich widocznych w tabeli."),
            DocumentOperation("Nie przenoś", "LegacyContractorSkip", () => Fire(t.SkipContractor), () => t.CanSkipContractor, hint: "Zaznaczeni kontrahenci zostają tylko w starym programie. Wiele wierszy zaznaczysz z Shift albo Ctrl, wszystkie — Ctrl+A."),
            DocumentOperation("Przenoś", "LegacyContractorTake", () => Fire(t.TakeContractor), () => t.CanTakeContractor, hint: "Zaznaczeni kontrahenci mają być przeniesieni: pominięci wracają, a „do decyzji” dostają propozycję programu. Samo przeniesienie — „Przenieś kontrahentów”."),
            DocumentOperation("Pomiń bez dokumentów", "LegacyContractorSkipUnused", () => Fire(t.SkipUnused), () => t.CanSkipUnused, hint: "„Nie przenoś” dla widocznych w tabeli kontrahentów bez żadnego dokumentu w starym programie. Zatwierdzonych wcześniej nie rusza — zaznacz ich i kliknij „Nie przenoś”. Program najpierw zapyta."),
            DocumentOperation("Cofnij decyzję", "LegacyContractorUndo", () => Fire(t.UndoDecision), () => t.CanUndoDecision, hint: "Usuwa decyzje zaznaczonych kontrahentów. Program zaproponuje je od nowa."),
            DocumentOperation("Zmiana uwzględniona", "LegacyContractorConfirm", () => Fire(t.ConfirmChange), () => t.CanConfirmChange, hint: "Gdy poprawisz kartę kontrahenta zmienionego w starym programie."),
            DocumentOperation("Przenieś kontrahentów", "LegacyContractorMove", () => Fire(t.Move), () => t.CanMove, gap: true, hint: "Zakłada albo łączy kontrahentów „gotowych”. Istniejących kart nie zmienia, najwyżej nadaje brakujący kod."),
            DocumentOperation("Przenieś zaznaczonych", "LegacyContractorMoveMarked", () => Fire(t.MoveMarked), () => t.CanMoveMarked, hint: "Tylko zaznaczeni kontrahenci „gotowi”."),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true)],
        LegacyImportViewModel.ProductsTab => [
            DocumentOperation("Przenieś zaznaczone", "LegacyProductMove", () => Fire(t.MoveProducts), () => t.CanMoveProducts, gap: true,
                hint: "Zakłada w kartotece towarów i usług zaznaczone pozycje „gotowe” i „zatwierdzone”. Wszystkie zaznaczysz Ctrl+A, wiele — z Shift albo Ctrl. Istniejących pozycji nie zmienia."),
            DocumentOperation("Zatwierdź", "LegacyProductApprove", () => Fire(t.ApproveProduct), () => t.CanApproveProduct, gap: true,
                hint: "Zapamiętuje treść spod tabeli dla zaznaczonej pozycji — odpowiedź na pytania programu albo własną poprawkę. Zapis nastąpi przy „Przenieś zaznaczone”."),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true, gap: true)],
        LegacyImportViewModel.DocumentsTab => [
            .. LegacyScopeOperations(t),
            DocumentOperation("Zapis w starym programie", "LegacyDocumentSource", () => Fire(t.ShowSource), () => t.CanShowSource, gap: true, hint: "Pokazuje pod tabelą wszystko, co stary program zapisał o zaznaczonym dokumencie."),
            DocumentOperation("Zapisz decyzję", "LegacyDocumentDecide", () => Fire(t.DecideDocument), () => t.CanDecideDocument, gap: true, hint: "Zapisuje wybór spod tabeli dla zaznaczonego dokumentu."),
            DocumentOperation("Zatwierdź propozycje", "LegacyDocumentDecideAll", () => Fire(t.DecideDocuments), () => t.CanDecideDocuments, hint: "Zatwierdza propozycje dokumentów: zaznaczonych, a bez zaznaczenia wielu — wszystkich widocznych w tabeli."),
            DocumentOperation("Nie przenoś", "LegacyDocumentSkip", () => Fire(t.SkipDocument), () => t.CanSkipDocument, hint: "Zaznaczone dokumenty zostają tylko w starym programie. Uzgodnienie VAT i podatku pokaże różnicę z tym powodem. Wiele wierszy zaznaczysz z Shift albo Ctrl, wszystkie — Ctrl+A."),
            DocumentOperation("Przenoś", "LegacyDocumentTake", () => Fire(t.TakeDocument), () => t.CanTakeDocument, hint: "Zaznaczone dokumenty mają być przeniesione: pominięte wracają, a „do decyzji” dostają propozycję programu. Samo przeniesienie — „Przenieś dokumenty”."),
            DocumentOperation("Cofnij decyzję", "LegacyDocumentUndo", () => Fire(t.UndoDocument), () => t.CanUndoDocument, hint: "Usuwa decyzje zaznaczonych dokumentów. Program zaproponuje je od nowa."),
            DocumentOperation("Przenieś dokumenty", "LegacyDocumentMove", () => Fire(t.MoveDocuments), () => t.CanMoveDocuments, gap: true, hint: "Zapisuje dokumenty „gotowe” razem z ewidencją VAT. Dokument obecny już w Vatowcu zostaje bez zmian."),
            DocumentOperation("Pokaż dokument", "LegacyDocumentOpen", () => { if (t.DocumentToOpen is { } id) Fire(() => OpenDocumentFromLegacyImport(id)); }, () => t.DocumentToOpen is not null),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true)],
        LegacyImportViewModel.LedgerTab => [
            DocumentOperation("Przyjmij formy podatku", "LegacyFormsAccept", () => Fire(t.AcceptForms), () => t.CanAcceptForms, gap: true,
                hint: "Zapisuje formy opodatkowania ze starego programu dla miesięcy, dla których w Vatowcu ich nie ustalono. Wymaga prawa do parametrów podatkowych firmy."),
            DocumentOperation("Przenieś księgę", "LegacyLedgerMove", () => Fire(t.MoveLedger), () => t.CanMoveLedger, hint: "Zapisuje wpisy „gotowe” w księdze, w ewidencji przychodów i w spisach z natury. Lp. zostają."),
            DocumentOperation("Weź ze starego", "LegacyLedgerTakeOld", () => Fire(t.TakeOldEntry), () => t.CanTakeOldEntry, gap: true, hint: "Zaznaczony wpis, zmieniony albo wycofany w Vatowcu, dostaje treść ze starego programu."),
            DocumentOperation("Zostaw z Vatowca", "LegacyLedgerKeep", () => Fire(t.KeepNewEntry), () => t.CanKeepNewEntry, hint: "Zaznaczony wpis zostaje taki jak w Vatowcu."),
            DocumentOperation("Pokaż dokument", "LegacyLedgerOpen", () => { if (t.LedgerDocumentToOpen is { } id) Fire(() => OpenDocumentFromLegacyImport(id)); }, () => t.LedgerDocumentToOpen is not null, gap: true),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true)],
        LegacyImportViewModel.AssetsTab => [
            DocumentOperation("Przenieś środki", "LegacyAssetMove", () => Fire(t.MoveAssets), () => t.CanMoveAssets, gap: true, hint: "Zakłada karty środków „gotowych” z wykonanymi odpisami. Nowych dokumentów ani wpisów w księdze nie tworzy."),
            DocumentOperation("Weź ze starego", "LegacyAssetTakeOld", () => Fire(t.TakeOldAsset), () => t.CanTakeOldAsset, gap: true, hint: "Zaznaczony środek dostaje treść ze starego programu. Dla wykreślonego najpierw wybierz rodzaj wykreślenia pod tabelą."),
            DocumentOperation("Zostaw z Vatowca", "LegacyAssetKeep", () => Fire(t.KeepNewAsset), () => t.CanKeepNewAsset, hint: "Zaznaczona karta zostaje taka jak w Vatowcu."),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true)],
        LegacyImportViewModel.ClosingTab => [
            DocumentOperation("Zamknij zgodne", "LegacyCloseMonths", () => Fire(t.CloseMonths), () => t.CanCloseMonths, gap: true, hint: "Zamyka miesiące „do zamknięcia” widoczne w tabeli. Wymaga prawa do parametrów podatkowych firmy."),
            DocumentOperation("Zamknij miesiąc", "LegacyCloseMonth", () => Fire(t.CloseMonth), () => t.CanCloseMonth, hint: "Zamyka zaznaczony miesiąc. Przy różnicy najpierw wpisz wyjaśnienie pod tabelą."),
            DocumentOperation("Zakończ import", "LegacyComplete", () => Fire(t.Complete), () => t.CanComplete, gap: true, hint: "Wstrzymuje kroki importu. Przeniesione dane i kopia plików starego programu zostają."),
            DocumentOperation("Wznów import", "LegacyResume", () => Fire(t.Resume), () => t.CanResume, hint: "Pozwala dalej przenosić dane."),
            DocumentOperation("Wycofaj import", "LegacyRollback", () => Fire(t.Rollback), () => t.CanRollback, gap: true,
                hint: "Usuwa z Vatowca dokumenty, ewidencję VAT, księgę i środki trwałe założone przez import, jeśli nikt ich potem nie zmienił. Przed wycofaniem pokazuje, co zniknie, a co zostanie."),
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true)],
        LegacyImportViewModel.VatCheckTab or LegacyImportViewModel.TaxCheckTab => [
            DocumentOperation("Odśwież", "LegacyStepRefresh", () => Fire(t.Refresh), () => true, gap: true)],
        _ => []
    };

    private WorkspaceOperation[] LegacyScopeOperations(LegacyImportViewModel t) => !t.HasScope ? [] : [
        DocumentOperation("Wróć do słowników", "LegacyScopeBack", () => Fire(t.BackToMappings), () => true, gap: true, hint: "Wraca do tej samej pozycji w zakładce „Słowniki”."),
        DocumentOperation("Pokaż wszystkie", "LegacyScopeAll", () => Fire(t.ShowAllRows), () => true, hint: "Znosi zawężenie do jednej pozycji słownika.")];

    // Autofiltr z wcześniejszej pracy mógłby ukryć szukany dokument.
    private async Task ShowLegacyUses(LegacyImportViewModel t)
    {
        if (t.UsesTableId is { } table) await ClearFilters(table);
        await t.ShowUses();
    }

    // „Pokaż dokument” — ekran importu zostaje w pamięci (paczka, zakładka, zaznaczony wiersz) i zamknięcie dokumentu do niego wraca.
    private LegacyImportViewModel? parkedLegacyImport;
    public bool IsDocumentFromLegacyImport => parkedLegacyImport != null;

    public async Task OpenDocumentFromLegacyImport(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromLegacyImport(documentId); }); return; }
        var screen = legacyImport;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedLegacyImport = screen;
        await documents.OpenId(documentId);
        if (documents?.IsEditing != true) ReturnToLegacyImport();
        else ChangedAll();
    }

    private bool ReturnToLegacyImport()
    {
        if (parkedLegacyImport is not { } screen) return false;
        parkedLegacyImport = null;
        documents?.StopCellWrites(); documents = null;
        legacyImport = screen;
        while (returns.Count > 0 && returns[^1].Key is "LegacyImport" or "LegacyContractors" or "LegacyProducts") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh); // dokument mógł się zmienić
        return true;
    }

    private async Task ChooseLegacyFolder(LegacyImportViewModel screen)
    {
        if (FolderPicker is { } pick && await pick("Katalog firmy starego VATowca") is { } directory) await screen.Choose(directory);
    }
}
