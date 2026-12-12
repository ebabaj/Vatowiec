namespace Vatowiec.Desktop.ViewModels;

// ADR-075: nawigacja do ekranu RAPORTY → „Plik JPK_VAT” (logika w JpkVatFileViewModel). Podgląd ViewDocuments,
// wytworzenie pliku EditDocuments.
public sealed partial class MainViewModel
{
    private JpkVatFileViewModel? jpkVat;
    public JpkVatFileViewModel? JpkVat => jpkVat;
    public bool IsJpkVatScreen => IsWorkspace && jpkVat != null;

    public Task OpenJpkVat()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenJpkVat(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        jpkVat = new JpkVatFileViewModel(api, selectedCompany.CompanyId, CurrentCompany, CanEditDocuments, Run, Report);
        ChangedAll();
        return jpkVat.Load();
    }
}
