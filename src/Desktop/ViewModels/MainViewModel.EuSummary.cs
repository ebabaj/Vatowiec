using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-096: nawigacja i operacje ekranu RAPORTY → „VAT-UE” (logika w EuSummaryViewModel). Podgląd ViewDocuments, decyzje i plik EditDocuments.
public sealed partial class MainViewModel
{
    private EuSummaryViewModel? euSummary;
    private EuSummaryViewModel? parkedEuSummary; // ekran, do którego wraca dokument otwarty z VAT-UE
    public EuSummaryViewModel? EuSummary => euSummary;
    public bool IsEuSummaryScreen => IsWorkspace && euSummary != null;
    public bool IsDocumentFromEuSummary => parkedEuSummary != null;
    public int EuSummaryDetailsShare { get => ShareOf("EuSummary"); set => KeepShare("EuSummary", value); }
    public TableViewResponse EuSummaryTable => View(EuSummaryViewModel.TableId);
    public TableColumn[] EuSummaryColumns => Visible(EuSummaryTable);
    public TableSort[] EuSummarySort => SortOf(EuSummaryViewModel.TableId);
    public TableFilter[] EuSummaryFilters => FiltersOf(EuSummaryViewModel.TableId);
    public TableViewResponse EuSummaryDocumentTable => View(EuSummaryViewModel.DocumentsTableId);
    public TableColumn[] EuSummaryDocumentColumns => Visible(EuSummaryDocumentTable);
    public TableSort[] EuSummaryDocumentSort => SortOf(EuSummaryViewModel.DocumentsTableId);
    public TableFilter[] EuSummaryDocumentFilters => FiltersOf(EuSummaryViewModel.DocumentsTableId);

    public async Task OpenEuSummary()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenEuSummary(); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = euSummary = new EuSummaryViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report, SortOf, FiltersOf, period: workingPeriod)
        { Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false), Abandoned = ListAbandoned() };
        opened.Period.Moved += (from, to) => workingPeriod = (from, to);
        WatchScreen(opened, () => euSummary == opened, nameof(EuSummaryOperations));
        ChangedAll();
        await ReadTableView(EuSummaryViewModel.TableId);
        await ReadTableView(EuSummaryViewModel.DocumentsTableId);
        ChangedAll();
        if (euSummary == opened) await opened.Load();
    }

    public WorkspaceOperation[] EuSummaryOperations => euSummary is not { } t ? [] : [
        DocumentOperation("Wytwórz plik", "EuSummaryGenerate", () => Fire(t.Generate), () => t.CanGenerate,
            hint: t.GenerateHint ?? "Zapisuje plik XML w tabeli deklaracji i w katalogu Dokumenty\\[Firma]\\Raporty\\VAT-UE."),
        DocumentOperation("Przelicz", "EuSummaryCalculate", () => Fire(t.Calculate), () => true, hint: "Czyta ewidencję VAT miesiąca jeszcze raz, np. po poprawieniu dokumentu albo karty kontrahenta."),
        DocumentOperation("Nie wykazuj", "EuSummaryExclude", () => Fire(t.Exclude), () => t.CanExclude, gap: true,
            hint: "Zaznaczone dokumenty nie wejdą do informacji, np. usługa zwolniona z podatku w kraju nabywcy. Wymaga powodu."),
        DocumentOperation("Wykaż", "EuSummaryInclude", () => Fire(t.Include), () => t.CanInclude, hint: "Zaznaczone dokumenty wejdą do informacji."),
        DocumentOperation("Cofnij decyzję", "EuSummaryForget", () => Fire(t.Forget), () => t.CanForget, hint: "Usuwa Twoją decyzję przy zaznaczonych dokumentach — znów rozstrzyga program."),
        DocumentOperation("Pokaż dokument (Ctrl+O)", "EuSummaryOpenDocument", OpenEuSummaryDocument, () => t.DocumentToOpen is not null),
        DocumentOperation("Strona wysyłki MF", "EuSummaryUpload", EuSummaryViewModel.OpenUploadPage, () => true, gap: true,
            hint: "Otwiera w przeglądarce stronę Ministerstwa Finansów, na której wysyła się wytworzony plik."),
        DocumentOperation("Deklaracje", "EuSummaryDeclarations", () => Fire(OpenDeclarations), () => true, hint: "Tabela wytworzonych plików: numer referencyjny, status i UPO."),
        DocumentOperation("Otwórz folder", "EuSummaryFolder", t.OpenFolder, () => true, hint: t.Folder),
        SheetOperation("EuSummarySheet", EuSummaryViewModel.TableId, () => EuSummaryColumns, () => t.Rows),
        CloseOperation("EuSummaryClose", CloseDocumentArea)
    ];

    public void OpenEuSummaryDocument() { if (euSummary?.DocumentToOpen is { } id) Fire(() => OpenDocumentFromEuSummary(id)); }

    // Jak z księgi: formularz dokumentu, a po jego zamknięciu powrót do VAT-UE w tym samym stanie.
    public async Task OpenDocumentFromEuSummary(int documentId)
    {
        if (busy) { Report("Trwa inna operacja — otwórz dokument po jej zakończeniu."); return; }
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDocumentFromEuSummary(documentId); }); return; }
        var screen = euSummary;
        await OpenDocuments();
        if (documents == null) { Report("Nie otwarto dokumentu — ekran dokumentów wymaga prawa do odczytu dokumentów w tej firmie."); return; }
        parkedEuSummary = screen;
        await documents.OpenId(documentId, screen?.DocumentList);
        if (documents?.IsEditing != true) ReturnToEuSummary();
        else ChangedAll();
    }

    private bool ReturnToEuSummary()
    {
        if (parkedEuSummary is not { } screen) return false;
        parkedEuSummary = null;
        documents?.StopCellWrites(); documents = null;
        euSummary = screen;
        while (returns.Count > 0 && returns[^1].Key == "EuSummary") returns.RemoveAt(returns.Count - 1);
        Show(ActiveScreen.DocumentArea);
        ChangedAll();
        Fire(screen.Refresh);
        return true;
    }
}
