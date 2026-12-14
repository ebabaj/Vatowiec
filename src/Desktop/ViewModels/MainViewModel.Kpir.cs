using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-082 §5: nawigacja do ekranu DOKUMENTY → Księga przychodów i rozchodów (logika w KpirViewModel). Prawa jak dokumenty:
// odczyt ViewDocuments, wpis do księgi, zmiany i wycofanie EditDocuments.
public sealed partial class MainViewModel
{
    private KpirViewModel? kpir;
    public KpirViewModel? Kpir => kpir;
    public bool IsKpirScreen => IsWorkspace && kpir != null;
    public TableViewResponse KpirTable => View(KpirViewModel.TableId);
    public TableColumn[] KpirColumns => Visible(KpirTable);
    public TableSort[] KpirSort => SortOf(KpirViewModel.TableId);
    public TableFilter[] KpirFilters => FiltersOf(KpirViewModel.TableId);
    public TableViewResponse KpirPendingTable => View(KpirViewModel.PendingTableId);
    public TableColumn[] KpirPendingColumns => Visible(KpirPendingTable);
    public TableSort[] KpirPendingSort => SortOf(KpirViewModel.PendingTableId);
    public TableFilter[] KpirPendingFilters => FiltersOf(KpirViewModel.PendingTableId);

    public Task OpenKpir()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenKpir(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        kpir = new KpirViewModel(api, selectedCompany.CompanyId, CanEditDocuments, Run, Report, SortOf, FiltersOf);
        SharePeriod(kpir.Period);
        var opened = kpir;
        WatchScreen(opened, () => kpir == opened, nameof(KpirOperations));
        ChangedAll();
        return LoadKpir();
    }

    private async Task LoadKpir()
    {
        await ReadTableView(KpirViewModel.TableId);
        await ReadTableView(KpirViewModel.PendingTableId);
        ChangedAll();
        if (kpir != null) await kpir.Load();
    }

    // ADR-079 §10: operacje w kolumnie po prawej — zależnie od widoku; „Odśwież”, „Kolumny…” i „Zamknij” zawsze na końcu.
    public WorkspaceOperation[] KpirOperations => kpir is not { } k ? [] : [
        .. k.ShowPending ? new[] {
            DocumentOperation("Do księgi (zaznaczone)", "KpirBook", () => Fire(k.BookSelected), () => k.CanBook,
                hint: "Zapisuje propozycję programu (kolumny z kategorii księgowych pozycji, podpowiedziany miesiąc). Pomija dokumenty, przy których program potrzebuje Twojej decyzji (np. pozycja bez kategorii, waluta, brak ewidencji VAT zakupu) — powód widać w kolumnie „Stan”."),
            DocumentOperation("Zaznacz wszystkie", "KpirSelectAll", () => k.SelectAllPending(true), () => k.CanEdit, gap: true),
            DocumentOperation("Odznacz", "KpirSelectNone", () => k.SelectAllPending(false), () => k.CanEdit),
            DocumentOperation("Pokaż dokument", "KpirPendingOpenDocument", () => OpenKpirDocument(k), () => k.CanOpenDocument, gap: true) }
        : new[] {
            DocumentOperation("Pokaż dokument (Enter)", "KpirOpenDocument", () => OpenKpirDocument(k), () => k.CanOpenDocument),
            DocumentOperation("Wycofaj z księgi", "KpirWithdraw", () => Fire(k.Withdraw), () => k.CanWithdraw,
                hint: k.CanEdit ? "Usuwa wskazany wpis z księgi (dokument zostaje). Miesiąc, datę, opis, kwoty i uwagi poprawia się w komórce (F2)." : null) },
        DocumentOperation("Odśwież", "KpirRefresh", () => Fire(k.Refresh), () => true, gap: true),
        ColumnsOperation(k.CurrentTableId, "KpirColumnsOperation", () => true),
        CloseOperation("KpirClose", CloseDocumentArea)
    ];

    private void OpenKpirDocument(KpirViewModel screen)
    {
        if (screen.DocumentToOpen is { } id) Fire(() => OpenDocumentFromKpir(id));
    }

    // „Pokaż dokument” — formularz dokumentu; ekran księgi zostaje w pamięci (okres, widok, wskazany wiersz) i zamknięcie
    // dokumentu wraca do niego (jak z Rejestrów VAT, uwaga właściciela 2026-12-13).
    private KpirViewModel? parkedKpir;
    public bool IsDocumentFromKpir => parkedKpir != null;

    public async Task OpenDocumentFromKpir(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromKpir(documentId); }); return; }
        var screen = kpir;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedKpir = screen;
        await documents.OpenId(documentId);
        if (documents?.IsEditing != true) ReturnToKpir();
        else ChangedAll();
    }

    private bool ReturnToKpir()
    {
        if (parkedKpir is not { } screen) return false;
        parkedKpir = null;
        documents?.StopCellWrites(); documents = null;
        kpir = screen;
        while (returns.Count > 0 && returns[^1].Key == "Kpir") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh);
        return true;
    }
}
