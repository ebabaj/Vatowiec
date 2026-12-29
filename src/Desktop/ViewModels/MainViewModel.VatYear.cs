using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-108: nawigacja i operacje ekranu RAPORTY → „Zestawienie roczne VAT” (logika w VatYearViewModel). Odczyt ViewDocuments.
public sealed partial class MainViewModel
{
    private VatYearViewModel? vatYear;
    private (Guid Company, (int Year, (int From, int To) Range) Value)? vatYearChoice; // powrót z rejestru wraca do tego samego roku i okresu
    public VatYearViewModel? VatYear => vatYear;
    public bool IsVatYearScreen => IsWorkspace && vatYear != null;
    public TableViewResponse VatYearTable => View(VatYearViewModel.TableId);
    public TableColumn[] VatYearColumns => Visible(VatYearTable);
    public TableSort[] VatYearSort => SortOf(VatYearViewModel.TableId);
    public TableFilter[] VatYearFilters => FiltersOf(VatYearViewModel.TableId);

    public async Task OpenVatYear()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenVatYear(); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        var opened = vatYear = new VatYearViewModel(api, selectedCompany.CompanyId, Run, () => VatYearSort, () => VatYearFilters, PolishTime.Today(clock),
            vatYearChoice is { } last && last.Company == selectedCompany.CompanyId ? last.Value : null)
        { Abandoned = ListAbandoned() };
        WatchScreen(opened, () => vatYear == opened, nameof(VatYearOperations));
        ChangedAll();
        await ReadTableView(VatYearViewModel.TableId);
        ChangedAll();
        if (vatYear == opened) await opened.Load();
    }

    private const string VatYearRegisterHint = "Wiersze ewidencji zaznaczonego miesiąca, kwartału albo roku, które trafiają do JPK_V7 — ich sumy są w tym zestawieniu. „Zamknij” wraca tutaj.";

    public WorkspaceOperation[] VatYearOperations => vatYear is not { } t ? [] : [
        DocumentOperation("Rejestr sprzedaży (Ctrl+O)", "VatYearSales", () => OpenVatYearRegister(VatRegisterSides.Sale), () => t.Current is not null, hint: VatYearRegisterHint),
        DocumentOperation("Rejestr zakupów", "VatYearPurchases", () => OpenVatYearRegister(VatRegisterSides.Purchase), () => t.Current is not null, hint: VatYearRegisterHint),
        DocumentOperation("Deklaracje", "VatYearDeclarations", () => Fire(OpenDeclarations), () => true, gap: true, hint: "Wytworzone i wysłane pliki JPK_VAT, z których są kwoty i stan deklaracji. „Zamknij” wraca tutaj."),
        SheetOperation("VatYearSheet", VatYearViewModel.TableId, () => VatYearColumns, () => t.Rows),
        DocumentOperation("Odśwież", "VatYearRefresh", () => Fire(t.Load), () => true, gap: true),
        CloseOperation("VatYearClose", CloseDocumentArea)
    ];

    public void OpenVatYearRegister(string side)
    {
        if (busy || vatYear?.Current is not { } row) return;
        workingPeriod = row.Range;
        Fire(() => OpenVatRegisters(side, onlyJpk: true));
    }

    private void CloseVatYear()
    {
        if (vatYear is { } t && selectedCompany is { } company) vatYearChoice = (company.CompanyId, t.Choice);
        vatYear = null;
    }
}
