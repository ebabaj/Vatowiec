using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-102: nawigacja i operacje ekranu RAPORTY → „Księga a VAT” (logika w LedgerVatViewModel). Odczyt ViewDocuments.
public sealed partial class MainViewModel
{
    private LedgerVatViewModel? ledgerVat;
    private LedgerVatViewModel? parkedLedgerVat; // ekran, do którego wraca dokument otwarty z kontroli
    public LedgerVatViewModel? LedgerVat => ledgerVat;
    public bool IsLedgerVatScreen => IsWorkspace && ledgerVat != null;
    public bool IsDocumentFromLedgerVat => parkedLedgerVat != null;
    public int LedgerVatDetailsShare { get => ShareOf("LedgerVat"); set => KeepShare("LedgerVat", value); }
    public TableViewResponse LedgerVatTable => View(LedgerVatViewModel.TableId);
    public TableColumn[] LedgerVatColumns => Visible(LedgerVatTable);
    public TableSort[] LedgerVatSort => SortOf(LedgerVatViewModel.TableId);
    public TableFilter[] LedgerVatFilters => FiltersOf(LedgerVatViewModel.TableId);

    public async Task OpenLedgerVat()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenLedgerVat(); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = ledgerVat = new LedgerVatViewModel(api, selectedCompany.CompanyId, Run, Report, () => LedgerVatSort, () => LedgerVatFilters, PolishTime.Today(clock), workingPeriod)
        { Abandoned = ListAbandoned(), Linked = NewLinkedDocument(nameof(LedgerVatOperations)) };
        opened.Linked!.ListChanged = opened.DocumentChanged;
        opened.Period.Moved += (from, to) => workingPeriod = (from, to);
        WatchScreen(opened, () => ledgerVat == opened, nameof(LedgerVatOperations));
        ChangedAll();
        await ReadTableView(LedgerVatViewModel.TableId);
        ChangedAll();
        if (ledgerVat == opened) await opened.Load();
    }

    public WorkspaceOperation[] LedgerVatOperations => ledgerVat is not { } t ? [] : [
        DocumentOperation("Pokaż dokument (Ctrl+O)", "LedgerVatOpenDocument", OpenLedgerVatDocument, () => t.DocumentToOpen is not null, hint: "Pełny formularz dokumentu. Ewidencję VAT i kategorie poprawisz też od razu w szczegółach pod listą."),
        SheetOperation("LedgerVatSheet", LedgerVatViewModel.TableId, () => LedgerVatColumns, () => t.Rows),
        .. UndoOperation(t.Linked, "LedgerVatUndoDocument"),
        DocumentOperation("Odśwież", "LedgerVatRefresh", () => Fire(t.Load), () => true, gap: true),
        CloseOperation("LedgerVatClose", CloseDocumentArea)
    ];

    public void OpenLedgerVatDocument() { if (ledgerVat?.DocumentToOpen is { } id) Fire(() => OpenDocumentFromLedgerVat(id)); }

    // Jak z księgi: formularz dokumentu, a po jego zamknięciu powrót do kontroli w tym samym stanie.
    public async Task OpenDocumentFromLedgerVat(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromLedgerVat(documentId); }); return; }
        var screen = ledgerVat;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedLedgerVat = screen;
        await documents.OpenId(documentId, screen?.DocumentList);
        if (documents?.IsEditing != true) ReturnToLedgerVat();
        else ChangedAll();
    }

    private bool ReturnToLedgerVat()
    {
        if (parkedLedgerVat is not { } screen) return false;
        parkedLedgerVat = null;
        documents?.StopCellWrites(); documents = null;
        ledgerVat = screen;
        while (returns.Count > 0 && returns[^1].Key == "LedgerVat") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Load);
        return true;
    }
}
