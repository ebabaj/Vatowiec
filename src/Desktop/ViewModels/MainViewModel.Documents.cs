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
        vatImport = new VatImportViewModel(api, selectedCompany.CompanyId, canImport, canGus, Run, Report, () => VatImportSort, () => VatImportFilters, RefuseBusyChange, BackgroundSessionLost);
        ChangedAll();
        return vatImport.Load();
    }

    public Task OpenDocuments()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocuments(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        documents = new DocumentsViewModel(api, selectedCompany.CompanyId, CanEditDocuments, CanViewContractors, Run, Report,
            DateKindPreference("Documents"), kind => SaveDateKind("Documents", kind), () => DocumentSort, () => DocumentFilters, CanEditContractors, OpenContractorFromDocument);
        WatchDocuments(documents);
        ChangedAll();
        return documents.Load();
    }

    public Task OpenDocumentDictionaries(string? name = null)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentDictionaries(name); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        documentDictionaries = new DocumentDictionariesViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report,
            ReadTableView, SortOf, FiltersOf, RefuseBusyChange);
        ChangedAll();
        return documentDictionaries.Load(name);
    }

    public void CloseDocumentEditor()
    {
        if (busy || documents is null) return;
        if (documents.IsDirty) RequestDiscard(documents.Close); else documents.Close();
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

    private bool HasDocumentChanges => documents?.IsDirty == true || documents?.HasPendingCells == true || documentDictionaries?.IsDirty == true ||
        vatRegisters?.CellStates.Count > 0 || declarations?.CellStates.Count > 0;
    private void ResetDocumentArea() { Leave(ActiveScreen.DocumentArea); documents?.StopCellWrites(); documents = null; documentDictionaries = null; vatImport?.Close(); vatImport = null; fakturaXl?.Close(); fakturaXl = null; ksef?.Close(); ksef = null; vatRegisters = null; declarations = null; jpkVat = null; }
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
        DocumentOperation("Odśwież z bazy", "ReloadDocument", () => Fire(d.Reload), () => d.Editor is { IsNew: false }),
        DocumentOperation("Wizualizacja PDF", "DocumentEditorPdfShow", () => Fire(() => ShowDocumentPdf(d)), () => d.CanShowPdf && FileOpener != null, hint: d.PdfHint),
        DocumentOperation("Usuń dokument", "DeleteDocument", () => Fire(d.Delete), () => d.CanDelete, gap: true,
            hint: d.CanEdit ? "Usunięcie wymaga zaznaczenia „Potwierdzam usunięcie” w formularzu." : null),
        CloseOperation("CloseDocument", CloseDocumentEditor, "Zamknij dokument (Esc)")
    ] : [
        DocumentOperation("Nowy dokument", "NewDocument", d.New, () => d.CanEdit && d.Choices != null),
        DocumentOperation("Pokaż / edytuj (Enter)", "OpenDocument", () => Fire(d.Open), () => d.CanOpen),
        DocumentOperation("Wizualizacja PDF", "DocumentPdfShow", () => Fire(() => ShowDocumentPdf(d)), () => d.CanShowPdf && FileOpener != null, hint: d.PdfHint),
        DocumentOperation("Odśwież", "SearchDocuments", () => Fire(d.Search), () => true, gap: true),
        ColumnsOperation("Documents", "DocumentColumnsOperation", () => true),
        CloseOperation("CloseDocuments", CloseDocumentArea)
    ];

    private WorkspaceOperation DocumentOperation(string label, string id, Action action, Func<bool> enabled, bool gap = false, string? hint = null) =>
        new(label, new WorkspaceCommand(action, () => CanInteract && enabled()), id, gap, hint);

    // Błąd działania z kolumny operacji — komunikat w oknie (UiActions), nie zgubiony wyjątek zadania.
    private void Fire(Func<Task> action) => UiActions.Run(action, ReportUnexpectedError);

    private Task ShowDocumentPdf(DocumentsViewModel screen) => FileOpener is { } open ? screen.ShowPdf(open) : Task.CompletedTask;

    // Zmiany stanu ekranu dokumentów (zaznaczenie, formularz, PDF, liczba wierszy) odświeżają kolumnę operacji i pasek stanu.
    private void WatchDocuments(DocumentsViewModel screen) =>
        screen.PropertyChanged += (_, _) =>
        {
            if (documents != screen) return;
            Changed(nameof(DocumentOperations)); Changed(nameof(StatusCountText)); Changed(nameof(StatusCountHint));
        };

    // ADR-079 §9 (uwaga właściciela 2026-12-12): liczba wierszy tabeli ekranu — na pasku stanu okna.
    public string StatusCountText => IsDocumentsScreen && documents is { IsBrowsing: true } d ? d.CountText : "";
    public string StatusCountHint => IsDocumentsScreen && documents is { IsBrowsing: true } d ? d.CountHint : "";
}
