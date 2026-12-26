using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-075: nawigacja do ekranu RAPORTY → „Plik JPK_VAT” (logika w JpkVatFileViewModel). Podgląd ViewDocuments,
// wytworzenie pliku EditDocuments.
public sealed partial class MainViewModel
{
    private JpkVatFileViewModel? jpkVat;
    public JpkVatFileViewModel? JpkVat => jpkVat;
    public bool IsJpkVatScreen => IsWorkspace && jpkVat != null;

    public Task OpenJpkVat() => OpenJpkVat(null);

    // period — miesiąc wybrany na innym ekranie (terminy podatkowe).
    private Task OpenJpkVat(int? period)
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenJpkVat(period); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        jpkVat = new JpkVatFileViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report);
        if (period is { } p) jpkVat.Month = $"{p / 100:0000}-{p % 100:00}";
        jpkVat.Suppliers.UseTable(() => VatSupplierSort, () => VatSupplierFilters);
        ChangedAll();
        return jpkVat.Load();
    }
}

// Uwaga właściciela 2026-12-13: tabela „Status VAT dostawców” na ekranie Plik JPK_VAT — kolumny, sortowanie i autofiltr
// jak w pozostałych tabelach (ADR-079), wiersze w pamięci klienta.
public sealed partial class MainViewModel
{
    public const string VatSuppliersTableId = "VatSuppliers";
    public TableViewResponse VatSupplierTable => View(VatSuppliersTableId);
    public TableColumn[] VatSupplierColumns => Visible(VatSupplierTable);
    public TableSort[] VatSupplierSort => SortOf(VatSuppliersTableId);
    public TableFilter[] VatSupplierFilters => FiltersOf(VatSuppliersTableId);

    private Task ArrangeVatSuppliers()
    {
        jpkVat?.Suppliers.Arrange();
        return Task.CompletedTask;
    }
}
