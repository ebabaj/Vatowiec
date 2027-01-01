using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-049: nawigacja do ekranów DOKUMENTY i słowników dokumentów; logika ekranów
// w DocumentsViewModel i DocumentDictionariesViewModel (ADR-046).
public sealed partial class MainViewModel
{
    private DocumentsViewModel? documents;
    private DocumentDictionariesViewModel? documentDictionaries;

    public bool CanViewDocuments => IsWorkspace && selectedCompany?.Permissions.Contains("ViewDocuments", StringComparer.Ordinal) == true;
    public bool CanEditDocuments => IsWorkspace && selectedCompany?.Permissions.Contains("EditDocuments", StringComparer.Ordinal) == true;
    public DocumentsViewModel? Documents => documents;
    public DocumentDictionariesViewModel? DocumentDictionaries => documentDictionaries;
    public bool IsDocumentsScreen => IsWorkspace && documents != null && !IsEditing;
    public bool IsDocumentDictionariesScreen => IsWorkspace && documentDictionaries != null;

    // ADR-051: DOKUMENTY → Import rejestru VAT (JPK).
    private VatImportViewModel? vatImport;
    public VatImportViewModel? VatImport => vatImport;
    public bool IsVatImportScreen => IsWorkspace && vatImport != null;

    public Task OpenVatImport()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenVatImport(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        var canImport = CanEditDocuments && CanEditContractors;
        var canGus = selectedCompany.Permissions.Contains("VerifyRegistries", StringComparer.Ordinal);
        Show(ActiveScreen.DocumentArea);
        vatImport = new VatImportViewModel(api, selectedCompany.CompanyId, canImport, canGus, Run, Report, () => VatImportSort, () => VatImportFilters, RefuseBusyChange, BackgroundSessionLost)
        { Ask = (text, answers) => AdministrationPrompts?.Choose(text, answers) ?? Task.FromResult<int?>(null) };
        var opened = vatImport;
        WatchScreen(opened, () => vatImport == opened, nameof(VatImportOperations));
        ChangedAll();
        return vatImport.Load();
    }

    public Task OpenDocuments()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocuments(); }); return Task.CompletedTask; }
        return ShowDocuments(api, selectedCompany);
    }

    private Task ShowDocuments(IVatowiecApiClient api, CompanyResponse selectedCompany, Choice? contractor = null, Choice? product = null)
    {
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        documents = new DocumentsViewModel(api, selectedCompany.CompanyId, CanEditDocuments, CanViewContractors, Run, Report,
            DateKindPreference("Documents"), kind => SaveDateKind("Documents", kind), () => DocumentSort, () => DocumentFilters, CanEditContractors, OpenContractorFromDocument)
        {
            Contractor = contractor,
            Product = product,
            SessionLost = BackgroundSessionLost,
            Abandoned = ListAbandoned(),
            LineSort = () => DocumentLineSort,
            LineFilters = () => DocumentLineFilters,
            OwnTable = () => OwnColumnsOf(TableCatalog.Documents.Id),
            OwnLines = () => OwnColumnsOf(DocumentLinesTableId),
            ReadViews = async () => { await ReadTableView(TableCatalog.Documents.Id); await ReadTableView(DocumentLinesTableId); },
            SimpleForm = () => simpleDocument ??= signedInLoginTarget is not { } target || loginPreferences.Find(target)?.SimpleDocument != false,
            SimpleFormChosen = KeepDocumentForm,
            CreateContractor = NewContractorFromDocument,
            SummarySort = () => DocumentSummarySort,
            SummaryFilters = () => DocumentSummaryFilters,
            AdvanceTable = new(() => DocumentAdvanceSort, () => DocumentAdvanceFilters),
            Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false),
            Choose = (text, answers) => AdministrationPrompts?.Choose(text, answers) ?? Task.FromResult<int?>(null),
            Discard = RequestDiscard
        };
        // Ekran zamknięty albo inna firma: odpytywanie o wysyłkę do KSeF się kończy (wysyłka na serwerze trwa dalej).
        var opened = documents;
        opened.IsClosed = () => disposed || documents != opened && keptDocuments != opened;
        SharePeriod(documents.Period);
        WatchDocuments(documents);
        ChangedAll();
        return documents.Load();
    }

    private bool? simpleDocument;
    private void KeepDocumentForm(bool simple)
    {
        simpleDocument = simple;
        if (signedInLoginTarget is not { } target || session == null) return;
        try { SaveLoginProfile(ProfileFor(target) with { SimpleDocument = simple }); }
        catch (LocalLoginStorageException) { /* Wybór działa do końca sesji okna. */ }
    }

    public Task OpenDocumentDictionaries(string? name = null)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentDictionaries(name); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        documentDictionaries = new DocumentDictionariesViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report,
            ReadTableView, SortOf, FiltersOf, RefuseBusyChange, text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false))
        { Own = OwnColumnsOf };
        var opened = documentDictionaries;
        WatchScreen(opened, () => documentDictionaries == opened, nameof(DictionaryOperations));
        ChangedAll();
        return documentDictionaries.Load(name);
    }

    public void CloseDocumentEditor()
    {
        if (busy || documents is null) return;
        var screen = documents;
        void Close() { screen.Close(); if (!ReturnToVatRegisters() && !ReturnToKsef() && !ReturnToKpir() && !ReturnToRevenue() && !ReturnToEuSummary() && !ReturnToLedgerVat() && !ReturnToLegacyImport()) ReturnToAssets(); }
        if (screen.IsDirty) RequestDiscard(Close); else Close();
    }

    public void CancelDictionaryEntry()
    {
        if (busy || documentDictionaries is null) return;
        if (documentDictionaries.IsDirty) RequestDiscard(documentDictionaries.Cancel); else documentDictionaries.Cancel();
    }

    public void CloseDocumentArea()
    {
        if (busy) return;
        // ADR-079: powrót tam, skąd przyszedł użytkownik (wcześniej zawsze kartoteka kontrahentów).
        var closing = ClosingKey();
        void Close() { ResetDocumentArea(); ChangedAll(); _ = GoBack(closing); }
        if (HasDocumentChanges) RequestDiscard(Close); else Close();
    }

    // ADR-092 krok 6: szczegóły dokumentu pod listą ekranu, którego wiersz tylko wskazuje dokument.
    private LinkedDocumentViewModel? LinkedDocument => ksef?.Linked ?? vatRegisters?.Linked ?? kpir?.Linked ?? revenue?.Linked ?? ledgerVat?.Linked;
    public DocumentDetailsViewModel? ActiveDetails => documents is { IsEditing: false } d ? d.Details : LinkedDocument?.Details;
    public bool CanUndoLinked => LinkedDocument?.CanUndo == true;
    public Task UndoLinked() => LinkedDocument?.Undo() ?? Task.CompletedTask;

    private LinkedDocumentViewModel NewLinkedDocument(string operations)
    {
        var linked = new LinkedDocumentViewModel(new(api!, selectedCompany!.CompanyId, CanEditDocuments, CanViewContractors, Run, Report,
            text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false), RequestDiscard,
            new(() => DocumentLineSort, () => DocumentLineFilters, () => OwnColumnsOf(DocumentLinesTableId)), new(() => DocumentSummarySort, () => DocumentSummaryFilters))
        {
            Choose = (text, answers) => AdministrationPrompts?.Choose(text, answers) ?? Task.FromResult<int?>(null),
            Advances = new(() => DocumentAdvanceSort, () => DocumentAdvanceFilters)
        });
        linked.PropertyChanged += (_, e) =>
        {
            if (LinkedDocument != linked) return;
            Changed(operations);
            if (e.PropertyName == nameof(LinkedDocumentViewModel.Choices)) Changed(nameof(DocumentLineColumns));
        };
        return linked;
    }

    private WorkspaceOperation[] UndoOperation(LinkedDocumentViewModel? linked, string id) => linked is null || !CanEditDocuments ? [] :
        [DocumentOperation("Cofnij (Ctrl+Z)", id, () => Fire(linked.Undo), () => linked.CanUndo, hint: linked.UndoHint)];

    private bool HasDocumentChanges => LinkedDocument?.HasPending == true || lumpSum?.HasStartedPayments == true || incomeTax?.HasStartedPayments == true || incomeTax?.CellStates.Count > 0 || documents?.IsDirty == true || documents?.HasPendingCells == true || documents?.HasDetailsDraft == true || documentDictionaries?.IsDirty == true || documentDictionaries?.HasPendingCells == true ||
        vatRegisters?.CellStates.Count > 0 || declarations?.CellStates.Count > 0 || socialContributions?.CellStates.Count > 0 || kpir?.CellStates.Count > 0 || kpir?.InventoryChanged == true ||
        revenue?.CellStates.Count > 0 || revenue?.HasDraft == true || lumpSum?.CellStates.Count > 0 || euSummary?.CellStates.Count > 0 || taxReturn?.CellStates.Count > 0 || assets?.IsDirty == true;
    private void ResetDocumentArea() { Leave(ActiveScreen.DocumentArea); LinkedDocument?.Stop(); if (documents != keptDocuments) documents?.StopCellWrites(); documents = null; if (documentDictionaries != keptDictionaries) documentDictionaries?.StopCellWrites(); documentDictionaries = null; vatImport?.Close(); vatImport = null; fakturaXl?.Close(); fakturaXl = null; ksef?.Close(); ksef = null; parkedKsef = null; vatRegisters = null; parkedVatRegisters = null; declarations = null; socialContributions = null; RememberIncomeTaxChoice(); incomeTax = null; kpir = null; parkedKpir = null; CloseLumpSumScreens(); assets = null; parkedAssets = null; euSummary = null; parkedEuSummary = null; ledgerVat = null; parkedLedgerVat = null; CloseVatYear(); CloseTaxCalendar(); CloseTaxReturns(); jpkVat?.StopSuppliers(); jpkVat = null; CloseJpkLedger(); CloseLegacyImport(); }
    private void Report(string text) { message = text; Changed(nameof(Message)); }

    // Stabilizacja 2 (przegląd §2.1 A7/A8): zwykła informacja dla użytkownika z widoku — nie „nieoczekiwany błąd programu”.
    public void ReportNotice(string text) => Report(text);

    public void ReportCloseDeferred() => Report("Trwa operacja — programu nie zamknięto, żeby nie przerwać zapisu. Poczekaj na jej wynik i zamknij program ponownie.");

    // Stabilizacja 2 (pkt 4.3): odświeżanie w tle dostało 401 — sesja kończy się tak jak przy zwykłej operacji (Run), bez
    // automatycznego logowania. W trakcie innej operacji nic nie robimy: ta operacja sama obsłuży odpowiedź 401.
    private void BackgroundSessionLost()
    {
        if (busy || disposed || session is null) return;
        var text = message;
        ResetSession();
        message = text;
        ChangedAll();
    }

    private bool RefuseBusyChange()
    {
        if (!busy) return false;
        Report("Trwa inna operacja. Zmiana nie została wykonana.");
        return true;
    }
}

// ADR-079: operacje ekranu DOKUMENTY w kolumnie po prawej (lista i formularz dokumentu) — wzór: makieta właściciela.
public sealed partial class MainViewModel
{
    // Otwarcie pliku w domyślnym programie (np. PDF) — podaje okno (dostęp do systemu); bez niego wizualizacja niedostępna.
    public Func<string, Task>? FileOpener { get; set; }

    public WorkspaceOperation[] DocumentOperations => documents is not { } d ? [] : d.IsEditing ? [
        DocumentOperation("Zapisz (Ctrl+S)", "SaveDocument", () => Fire(d.Save), () => d.CanSave),
        .. d.CanSaveAndNew ? new[] { DocumentOperation("Zapisz i następny", "SaveDocumentAndNew", () => Fire(d.SaveAndNew), () => d.CanSaveAndNew,
            hint: "Zapisuje dokument i otwiera pusty formularz następnego — z tym samym rodzajem i rejestrem VAT.") } : [],
        DocumentOperation(d.IsSimpleForm ? "Wszystkie pola" : "Prosty formularz", "SwitchDocumentForm", d.SwitchForm, () => d.Editor != null,
            hint: d.IsSimpleForm ? "Pełny formularz z zakładkami: ceny i ilości, strony, płatności, waluty, korekty. Wpisane dane zostają."
                : "Najważniejsze pola na jednej stronie, bez zakładek. Wpisane dane zostają."),
        DocumentOperation("Wizualizacja PDF", "DocumentEditorPdfShow", () => Fire(() => ShowDocumentPdf(d)), () => d.CanShowPdf && FileOpener != null, hint: d.PdfHint),
        DocumentOperation("Karta kontrahenta", "DocumentCounterpartyCard", () => Fire(() => d.OpenContractorCard(d.Editor?.CounterpartyId, false)),
            () => d.CanOpenContractorCard && d.Editor != null, hint: "Kontrahent dokumentu — przy zakupie sprzedawca, przy sprzedaży nabywca"),
        DocumentOperation("Dodaj pozycję", "AddDocumentLineOperation", () => d.Editor?.AddLine(), () => d.CanEdit && d.Editor != null),
        DocumentOperation("Przelicz podsumowanie", "RecalculateDocument", () => d.Editor?.Recalculate(), () => d.CanEdit && d.Editor is { CanRecalculate: true },
            hint: "Liczy podsumowanie VAT i wartość brutto dokumentu z pozycji — zastępuje to, co w nich wpisano."),
        .. d.Editor is { HasAttention: true } marked ? new[] { DocumentOperation("Usuń oznaczenie uwagi", "ClearDocumentAttention", marked.ClearAttention, () => d.CanEdit,
            hint: "Gdy dokument jest już sprawdzony i poprawiony. Oznaczenie zniknie po zapisaniu dokumentu.") } : [],
        DocumentOperation("Kopiuj dokument", "CopyOpenDocument", () => Fire(d.Copy), () => d.CanCopy, gap: true, hint: d.CopyHint),
        DocumentOperation("Odśwież z bazy", "ReloadDocument", () => Fire(d.Reload), () => d.Editor is { IsNew: false }, gap: true),
        DocumentOperation("Usuń dokument", "DeleteDocument", () => Fire(d.Delete), () => d.CanDelete, gap: true,
            hint: d.CanEdit ? "Usunięcie wymaga zaznaczenia „Potwierdzam usunięcie” w formularzu. " + DocumentsViewModel.RemovalRules : null),
        // §11.28: po liście, z której otwarto dokument (dokumenty, rejestr VAT, księga, ewidencja przychodów, faktury z KSeF…).
        .. d.HasNavigation ? new[] {
            DocumentOperation("Poprzedni dokument", "PreviousDocument", () => Fire(d.Previous), () => d.CanGoPrevious, gap: true,
                hint: "Dokument wyżej na liście, z której otwarto ten — z jej filtrami, kolejnością i okresem."),
            DocumentOperation("Następny dokument", "NextDocument", () => Fire(d.Next), () => d.CanGoNext,
                hint: "Dokument niżej na liście, z której otwarto ten — z jej filtrami, kolejnością i okresem.") } : [],
        CloseOperation("CloseDocument", CloseDocumentEditor, IsDocumentFromVatRegisters ? "Wróć do rejestru VAT (Esc)" : IsDocumentFromKsef ? "Wróć do faktur z KSeF (Esc)" : IsDocumentFromKpir ? "Wróć do księgi (Esc)" : IsDocumentFromRevenue ? "Wróć do ewidencji przychodów (Esc)" : IsDocumentFromLegacyImport ? "Wróć do importu (Esc)" : IsDocumentFromAssets ? "Wróć do środków trwałych (Esc)" : IsDocumentFromEuSummary ? "Wróć do VAT-UE (Esc)" : IsDocumentFromLedgerVat ? "Wróć do kontroli (Esc)" : "Zamknij dokument (Esc)")
    ] : [
        DocumentOperation("Nowy (Ctrl+N)", "NewDocument", () => Fire(d.AddRow), () => d.CanAddRow,
            hint: "Dodaje wiersz na górze tabeli z fakturą sprzedaży (FS); zakup — zmień rodzaj na FZ. Przy sprzedaży wpisujesz kontrahenta, nazwę i kwotę, resztę uzupełnia program. Przy zakupie podajesz też numer i datę z faktury oraz wybierasz rejestr VAT i kategorię."),
        DocumentOperation("Cofnij (Ctrl+Z)", "UndoDocumentChange", () => Fire(d.Undo), () => d.CanUndo, hint: d.UndoHint),
        DocumentOperation("Odśwież", "SearchDocuments", () => Fire(d.Search), () => true),
        // ADR-092 §3.3: druga grupa — zaznaczony dokument.
        DocumentOperation("Otwórz (Ctrl+O)", "OpenDocument", () => Fire(d.Open), () => d.CanOpen, gap: true),
        DocumentOperation("Kopiuj dokument", "CopyDocument", () => Fire(d.Copy), () => d.CanCopy, hint: d.CopyHint),
        DocumentOperation("Usuń dokument", "RemoveDocument", () => Fire(d.Remove), () => d.CanRemove, hint: d.RemoveHint),
        DocumentOperation("Wizualizacja PDF", "DocumentPdfShow", () => Fire(() => ShowDocumentPdf(d)), () => d.CanShowPdf && FileOpener != null, hint: d.PdfHint),
        DocumentOperation("Rozlicz VAT ręcznie…", "SettleDocumentVat", () => Fire(d.Details.SettleVat), () => d.CanEdit && d.CanOpen,
            hint: "Otwiera pod listą zakładkę „Rejestr VAT” z propozycją: kilka rejestrów, części w różnych miesiącach, marża, korekty, złe długi."),
        .. DocumentLinkOperations(d),
        // ADR-092 §4.7: kilka zaznaczonych dokumentów.
        DocumentOperation("Przypisz kategorie…", "AssignDocumentCategories", d.Assign, () => d.CanAssign, gap: true, hint: d.AssignHint),
        DocumentOperation("Uzupełnij z kartoteki", "FillDocumentsFromCatalog", () => Fire(d.FillFromCatalog), () => d.CanFillFromCatalog,
            hint: "Puste pola pozycji zaznaczonych dokumentów z kartoteki towarów i usług; wypełnionych nie zastępuje. Najpierw pokazuje, co się zmieni."),
        // ADR-095 §3.9: dokumenty zapisane bez kursu.
        DocumentOperation("Uzupełnij kurs", "FillDocumentRates", () => Fire(d.FillRates), () => d.CanFillFromCatalog,
            hint: "Brakujące kursy zaznaczonych dokumentów w walucie obcej, z tabel NBP. Kursu z faktury i wpisanego ręcznie nie zastępuje. Najpierw pokazuje, co się zmieni."),
        // ADR-099 §4: tylko w firmie, w której włączono wysyłkę.
        .. d.HasKsefSending ? new[] { DocumentOperation("Wyślij do KSeF…", "SendDocumentsToKsef", () => Fire(d.SendToKsef), () => d.CanSendToKsef, hint: d.KsefSendHint) } : [],
        // §11.19: wystawienie faktury w formularzu to dodatek, nie główna droga wprowadzania.
        DocumentOperation("Nowy w formularzu…", "NewDocumentForm", d.New, () => d.CanEdit && d.Choices != null, gap: true,
            hint: "Dodatkowo: cały dokument na jednym formularzu, z ilościami i cenami — na przykład gdy sam wystawiasz fakturę."),
        SheetOperation("DocumentsSheet", "Documents", () => DocumentColumns, () => d.Rows, gap: true),
        CloseOperation("CloseDocuments", CloseDocumentArea)
    ];

    private WorkspaceOperation DocumentOperation(string label, string id, Action action, Func<bool> enabled, bool gap = false, string? hint = null) =>
        new(label, new WorkspaceCommand(action, () => CanInteract && enabled()), id, gap, hint);

    // Błąd działania z kolumny operacji — komunikat w oknie (UiActions), nie zgubiony wyjątek zadania.
    private void Fire(Func<Task> action) => UiActions.Run(action, ReportUnexpectedError);

    private Task ShowDocumentPdf(DocumentsViewModel screen) => FileOpener is { } open ? screen.ShowPdf(open) : Task.CompletedTask;

    // Zmiany stanu ekranu dokumentów (zaznaczenie, formularz, PDF, liczba wierszy) odświeżają kolumnę operacji i pasek stanu.
    private void WatchDocuments(DocumentsViewModel screen) => WatchScreen(screen, () => documents == screen, nameof(DocumentOperations));
}

// ADR-079 §10: operacje ekranu Import z JPK w kolumnie po prawej (wzór — ekran Dokumenty).
public sealed partial class MainViewModel
{
    // Plik idzie do API jako Base64 w JSON (+33%), a API przyjmuje najwyżej 30 MB treści żądania (Stabilizacja 2, przegląd §6.1 A7).
    public const long VatImportMaxFileBytes = 20 * 1024 * 1024;

    public WorkspaceOperation[] VatImportOperations => vatImport is not { } v ? [] : [
        DocumentOperation("Wybierz plik JPK…", "VatImportChoose", () => Fire(() => ChooseVatImportFile(v)), () => v.CanImportRights && FilePicker != null,
            hint: v.CanImportRights ? "JPK_V7M / JPK_V7K (rejestr VAT) albo JPK_FA (faktury sprzedaży) — najpierw podgląd" : "Import wymaga praw do edycji dokumentów i kontrahentów."),
        DocumentOperation("Importuj", "VatImportRun", () => Fire(v.Import), () => v.CanImport,
            hint: "Zapisuje plik z podglądu. Ponowny import JPK_V7 tego samego miesiąca zastępuje wiersze rejestru; JPK_FA uzupełnia faktury bez pozycji, a treść pozostałych zastępuje tylko po zgodzie."),
        DocumentOperation("Zostaw wszystkie z Vatowca", "VatImportKeepAll", () => v.DecideAll(false), () => v.HasOpenConflicts, gap: true,
            hint: "Konflikty z wierszami ewidencji z Vatowca — zostaw wiersze z Vatowca"),
        DocumentOperation("Zastąp wszystkie z pliku", "VatImportReplaceAll", () => v.DecideAll(true), () => v.HasOpenConflicts,
            hint: "Konflikty z wierszami ewidencji z Vatowca — zastąp wierszami z pliku"),
        DocumentOperation("Wznów uzupełnianie z GUS", "VatImportResumeGus", () => Fire(v.ResumeGus), () => v.CanResumeGus, gap: true),
        DocumentOperation("Odśwież", "VatImportRefresh", () => Fire(v.Refresh), () => true),
        CloseOperation("VatImportClose", CloseDocumentArea)
    ];

    private async Task ChooseVatImportFile(VatImportViewModel screen)
    {
        if (FilePicker is not { } pick) return;
        var result = await pick(new("Wybierz plik JPK_V7M, JPK_V7K albo JPK_FA", "Plik JPK (XML)", ["*.xml"], VatImportMaxFileBytes,
            "Plik jest większy niż 20 MB — tyle przyjmuje import (miesięczny JPK jest zwykle znacznie mniejszy)."));
        if (result.Rejected is { } message) screen.Reject(message);
        else if (result.File is { } file) await screen.SetFile(file.Name, file.Content);
    }
}

// ADR-079 §10: operacje ekranów Towary i usługi oraz Słowniki dokumentów w kolumnie po prawej. Przy otwartym wpisie (formularz obok
// tabeli) na górze jego zapis i anulowanie.
public sealed partial class MainViewModel
{
    public WorkspaceOperation[] DictionaryOperations => documentDictionaries is not { } s ? [] : [
        .. s.IsEditing ? new[] {
            DocumentOperation("Zapisz wpis", "SaveDictionaryEntry", () => Fire(s.Save), () => s.CanEdit),
            DocumentOperation("Anuluj wpis", "CancelDictionaryEntry", CancelDictionaryEntry, () => true) } : [],
        DocumentOperation("Nowy wpis", "NewDictionaryEntry", s.New, () => s.CanEdit && s.Definition != null, gap: s.IsEditing,
            hint: s.CanEdit ? null : "Zmiany słowników wymagają prawa do edycji dokumentów."),
        DocumentOperation("Otwórz (Ctrl+O)", "OpenDictionaryEntry", s.Open, () => s.CanOpen, hint: s.CellHint),
        DocumentOperation("Powiel wpis", "DuplicateDictionaryEntry", s.Duplicate, () => s.CanDuplicate,
            hint: "Otwiera nowy wpis z tymi samymi wartościami. Podajesz inny symbol i zapisujesz — do tej chwili nic się nie zmienia."),
        DocumentOperation("Usuń wpis…", "DeleteDictionaryEntry", () => Fire(s.Delete), () => s.CanDelete,
            hint: "Usuwa wpis, którego nic nie używa. Używany można tylko wyłączyć."),
        .. ProductDocumentsOperation(s),
        .. s.SeriesTarget is { } target ? new[] { DocumentOperation(target == "NumberingSeries" ? "Serie numeracji…" : "Rodzaje dokumentów…", "DictionarySeries", () => Fire(() => s.Show(target)), () => !s.IsEditing,
            gap: true, hint: DocumentDictionariesViewModel.SeriesHint) } : [],
        DocumentOperation("Odśwież", "SearchDictionary", () => Fire(s.Search), () => s.Definition != null, gap: true),
        CloseOperation("CloseDictionaries", CloseDocumentArea)
    ];
}

// ADR-079 §13: tabela pozycji formularza dokumentu — kolumny z widoku użytkownika (jak inne tabele), format ilości i ceny
// z ustawień dokumentów firmy; sortowanie i autofiltr w pamięci szkicu dokumentu.
public sealed partial class MainViewModel
{
    public const string DocumentLinesTableId = "DocumentLines";
    public TableViewResponse DocumentLineTable => View(DocumentLinesTableId);
    private (TableViewResponse View, DocumentDisplaySettings Display, TableColumn[] Columns)? documentLineColumns;
    public TableColumn[] DocumentLineColumns
    {
        get
        {
            var view = DocumentLineTable; var display = (documents?.Choices ?? LinkedDocument?.Choices)?.Display ?? DocumentDisplaySettings.Default;
            if (documentLineColumns is { } cached && ReferenceEquals(cached.View, view) && cached.Display == display) return cached.Columns;
            TableColumn[] columns = [.. Visible(view).Select(c => c.Id switch
            {
                "Quantity" => c with { Format = display.QuantityFormat },
                "UnitPriceNet" or "UnitPriceGross" => c with { Format = display.PriceFormat },
                _ => c
            })];
            documentLineColumns = (view, display, columns);
            return columns;
        }
    }
    public TableSort[] DocumentLineSort => SortOf(DocumentLinesTableId);
    public TableFilter[] DocumentLineFilters => FiltersOf(DocumentLinesTableId);
    // Edycja komórek pozycji — z prawem edycji dokumentów (zapis w bazie dopiero „Zapisz” dokumentu).
    public string[] DocumentLineEditableColumns
    {
        get
        {
            string[] next = documents is { CanEdit: true, Editor: not null } ? [.. LineEditable, .. OwnColumnsOf(DocumentLinesTableId).Select(x => x.Id)] : [];
            return next.SequenceEqual(lineEditable) ? lineEditable : lineEditable = next;
        }
    }
    private string[] lineEditable = [];
    private static readonly string[] LineEditable = [.. TableCatalog.DocumentLines.Columns.Select(c => c.Id)];

    private Task ArrangeDocumentLines()
    {
        if (documents?.Editor is { } editor) editor.ArrangeLines(); else ActiveDetails?.ArrangeLines();
        return Task.CompletedTask;
    }

    // ADR-092 §3.2: podsumowanie VAT zaznaczonego dokumentu pod listą.
    public static string DocumentSummariesTableId => TableCatalog.DocumentVatSummaries.Id;
    public TableViewResponse DocumentSummaryTable => View(DocumentSummariesTableId);
    public TableColumn[] DocumentSummaryColumns => Visible(DocumentSummaryTable);
    public TableSort[] DocumentSummarySort => SortOf(DocumentSummariesTableId);
    public TableFilter[] DocumentSummaryFilters => FiltersOf(DocumentSummariesTableId);
    private Task ArrangeDocumentSummaries()
    {
        ActiveDetails?.ArrangeSummaries();
        return Task.CompletedTask;
    }

    // ADR-049 §7.4: faktury zaliczkowe zaznaczonego dokumentu.
    public static string DocumentAdvancesTableId => TableCatalog.DocumentAdvances.Id;
    public TableViewResponse DocumentAdvanceTable => View(DocumentAdvancesTableId);
    public TableColumn[] DocumentAdvanceColumns => Visible(DocumentAdvanceTable);
    public TableSort[] DocumentAdvanceSort => SortOf(DocumentAdvancesTableId);
    public TableFilter[] DocumentAdvanceFilters => FiltersOf(DocumentAdvancesTableId);
    private Task ArrangeDocumentAdvances()
    {
        ActiveDetails?.ArrangeAdvances();
        return Task.CompletedTask;
    }

    // ADR-092 §3.2: jaką część ekranu zajmują szczegóły pod listą — zapamiętane lokalnie dla API/loginu, osobno dla ekranu.
    public int DocumentDetailsShare { get => ShareOf("Documents"); set => KeepShare("Documents", value); }
    public int KsefDetailsShare { get => ShareOf("Ksef"); set => KeepShare("Ksef", value); }
    public int VatRegisterDetailsShare { get => ShareOf("VatRegisters"); set => KeepShare("VatRegisters", value); }
    public int KpirDetailsShare { get => ShareOf("Kpir"); set => KeepShare("Kpir", value); }
    public int RevenueDetailsShare { get => ShareOf("Revenue"); set => KeepShare("Revenue", value); }
    public int DictionaryDetailsShare { get => ShareOf("Dictionaries"); set => KeepShare("Dictionaries", value); }
    public int IncomeTaxDetailsShare { get => ShareOf("IncomeTax"); set => KeepShare("IncomeTax", value); }
    public int LumpSumDetailsShare { get => ShareOf("LumpSum"); set => KeepShare("LumpSum", value); }
    public int DeclarationDetailsShare { get => ShareOf("Declarations"); set => KeepShare("Declarations", value); }

    private readonly Dictionary<string, int> detailsShares = new(StringComparer.Ordinal);
    private int ShareOf(string screen) => detailsShares.TryGetValue(screen, out var share) ? share
        : detailsShares[screen] = signedInLoginTarget is { } target && loginPreferences.Find(target)?.DetailsShares?.TryGetValue(screen, out var saved) == true ? saved : DetailsShare.Default;
    private void KeepShare(string screen, int value, [System.Runtime.CompilerServices.CallerMemberName] string? name = null)
    {
        var share = DetailsShare.Normalize(value);
        if (share == ShareOf(screen)) return;
        detailsShares[screen] = share; Changed(name);
        if (signedInLoginTarget is not { } target || session == null) return;
        var profile = ProfileFor(target);
        var shares = new Dictionary<string, int>(profile.DetailsShares ?? [], StringComparer.Ordinal) { [screen] = share };
        try { SaveLoginProfile(profile with { DetailsShares = shares }); }
        catch (LocalLoginStorageException) { /* Podział działa do końca sesji okna. */ }
    }
}
