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
    private bool IsDocumentArea => documents != null || documentDictionaries != null || vatImport != null || fakturaXl != null || ksef != null || vatRegisters != null || declarations != null || jpkVat != null;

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
        vatImport = new VatImportViewModel(api, selectedCompany.CompanyId, canImport, canGus, Run, Report, () => VatImportSort, () => VatImportFilters, RefuseBusyChange, BackgroundSessionLost);
        ChangedAll();
        return vatImport.Load();
    }

    public Task OpenDocuments()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocuments(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        documents = new DocumentsViewModel(api, selectedCompany.CompanyId, CanEditDocuments, CanViewContractors, Run, Report,
            DateKindPreference("Documents"), kind => SaveDateKind("Documents", kind), () => DocumentSort, () => DocumentFilters, CanEditContractors, OpenContractorFromDocument);
        ChangedAll();
        return documents.Load();
    }

    public Task OpenDocumentDictionaries(string? name = null)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentDictionaries(name); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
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
        void Close() { ResetDocumentArea(); ChangedAll(); _ = NavigateContractors(); }
        if (HasDocumentChanges) RequestDiscard(Close); else Close();
    }

    private bool HasDocumentChanges => documents?.IsDirty == true || documentDictionaries?.IsDirty == true ||
        vatRegisters?.CellStates.Count > 0 || declarations?.CellStates.Count > 0;
    private void ResetDocumentArea() { documents = null; documentDictionaries = null; vatImport?.Close(); vatImport = null; fakturaXl?.Close(); fakturaXl = null; ksef?.Close(); ksef = null; vatRegisters = null; declarations = null; jpkVat = null; }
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
