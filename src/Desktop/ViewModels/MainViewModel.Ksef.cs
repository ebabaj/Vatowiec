using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-055: ekran DOKUMENTY → Faktury z KSeF (KsefViewModel); ustawienia KSeF firmy — CompanyIntegrationsViewModel.
public sealed partial class MainViewModel
{
    private KsefViewModel? ksef;

    public KsefViewModel? Ksef => ksef;
    public bool IsKsefScreen => IsWorkspace && ksef != null;

    public Task OpenKsef()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenKsef(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        ksef = new KsefViewModel(api, selectedCompany.CompanyId, CanEditDocuments && CanEditContractors, Run, Report,
            DateKindPreference("KsefInvoices"), kind => SaveDateKind("KsefInvoices", kind), () => KsefSort, () => KsefFilters, RefuseBusyChange, BackgroundSessionLost);
        ChangedAll();
        return ksef.Load();
    }
}
