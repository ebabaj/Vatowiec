using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-103: nawigacja i operacje ekranu RAPORTY → „Zeznania roczne” (logika w TaxReturnViewModel). Podgląd ViewDocuments, wpisy i plik EditDocuments.
public sealed partial class MainViewModel
{
    private TaxReturnViewModel? taxReturn;
    private (Guid Company, int Year, int? Contact, string? Form)? taxReturnChoice; // wybór z ostatniego otwarcia — powrót z innego ekranu wraca do niego
    public TaxReturnViewModel? TaxReturn => taxReturn;
    public bool IsTaxReturnScreen => IsWorkspace && taxReturn != null;
    public int TaxReturnDetailsShare { get => ShareOf("TaxReturn"); set => KeepShare("TaxReturn", value); }
    public TableViewResponse TaxReturnTable => View(TaxReturnViewModel.TableId);
    public TableColumn[] TaxReturnColumns => Visible(TaxReturnTable);
    public TableSort[] TaxReturnSort => SortOf(TaxReturnViewModel.TableId);
    public TableFilter[] TaxReturnFilters => FiltersOf(TaxReturnViewModel.TableId);

    public async Task OpenTaxReturns()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenTaxReturns(); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var last = taxReturnChoice is { } choice && choice.Company == selectedCompany.CompanyId ? taxReturnChoice : null;
        var opened = taxReturn = new TaxReturnViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report, () => TaxReturnSort, () => TaxReturnFilters,
            last?.Year, last?.Contact, last?.Form)
        { Confirm = text => AdministrationPrompts?.Confirm(text) ?? Task.FromResult(false), Abandoned = ListAbandoned() };
        WatchScreen(opened, () => taxReturn == opened, nameof(TaxReturnOperations));
        ChangedAll();
        await ReadTableView(TaxReturnViewModel.TableId);
        ChangedAll();
        if (taxReturn == opened) await opened.Load();
    }

    private void CloseTaxReturns()
    {
        if (taxReturn is { } t && selectedCompany is { } company) taxReturnChoice = (company.CompanyId, t.Year, t.ContactId, t.FormCode);
        taxReturn = null;
    }

    public WorkspaceOperation[] TaxReturnOperations => taxReturn is not { } t ? [] : [
        DocumentOperation("Wytwórz plik", "TaxReturnGenerate", () => Fire(t.Generate), () => t.CanGenerate,
            hint: t.GenerateHint ?? "Zapisuje plik XML w tabeli deklaracji i w katalogu Dokumenty\\[Firma]\\Raporty\\PIT."),
        DocumentOperation("Przelicz", "TaxReturnCalculate", () => Fire(t.Calculate), () => true, hint: "Czyta księgę, zaliczki i składki jeszcze raz, np. po poprawieniu dokumentu."),
        DocumentOperation("Usuń wpis", "TaxReturnRestore", () => Fire(t.Restore), () => t.CanRestore, gap: true, hint: "Usuwa Twój wpis w zaznaczonej pozycji. Wraca wartość z programu, jeżeli program ją zna."),
        DocumentOperation("Przelew do urzędu", "TaxReturnTransfer", OpenTaxReturnPayment, () => t.ContactId is not null && ReturnKind(t.FormCode) is not null,
            hint: "Numer rachunku podatkowego, tytuł przelewu i kod QR. „Zamknij” wraca do zeznania."),
        DocumentOperation("Strona wysyłki MF", "TaxReturnUpload", TaxReturnViewModel.OpenUploadPage, () => true, gap: true,
            hint: "Otwiera w przeglądarce stronę Ministerstwa Finansów, na której wysyła się wytworzony plik."),
        DocumentOperation("Deklaracje", "TaxReturnDeclarations", () => Fire(OpenDeclarations), () => true, hint: "Tabela wytworzonych plików: numer referencyjny, status i UPO."),
        DocumentOperation("Otwórz folder", "TaxReturnFolder", t.OpenFolder, () => true, hint: t.Folder),
        SheetOperation("TaxReturnSheet", TaxReturnViewModel.TableId, () => TaxReturnColumns, () => t.Rows),
        CloseOperation("TaxReturnClose", CloseDocumentArea)
    ];

    private static string? ReturnKind(string? form) => form switch
    {
        TaxReturnForms.Scale => TaxDeadlineKinds.ReturnScale,
        TaxReturnForms.Linear => TaxDeadlineKinds.ReturnLinear,
        TaxReturnForms.LumpSum => TaxDeadlineKinds.ReturnLumpSum,
        _ => null
    };

    private void OpenTaxReturnPayment()
    {
        if (taxReturn is { } t && ReturnKind(t.FormCode) is { } kind) Fire(() => OpenTaxPayment(kind, TaxReturnForms.Period(t.Year), t.ContactId));
    }

    // Termin zeznania z kalendarza: rok bez wzoru zeznania w programie otwiera rozliczenie roku (null — zeznania nie da się otworzyć).
    private Task? OpenTaxReturn(TaxDeadline item)
    {
        var form = TaxReturnForms.All.FirstOrDefault(x => ReturnKind(x) == item.Kind);
        if (form is null || !TaxReturnForms.Covers(item.Period / 100) || selectedCompany is not { } company) return null;
        taxReturnChoice = (company.CompanyId, item.Period / 100, item.ContactId, form);
        return OpenTaxReturns();
    }
}
