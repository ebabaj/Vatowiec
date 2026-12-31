using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-053: ekran DOKUMENTY → FakturaXL (logika w FakturaXlViewModel); token FakturaXL firmy —
// CompanyIntegrationsViewModel.
public sealed partial class MainViewModel
{
    private FakturaXlViewModel? fakturaXl;

    public FakturaXlViewModel? FakturaXl => fakturaXl;
    public bool IsFakturaXlScreen => IsWorkspace && fakturaXl != null;

    public Task OpenFakturaXl()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenFakturaXl(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        fakturaXl = new FakturaXlViewModel(api, selectedCompany.CompanyId, CanEditDocuments && CanEditContractors, Run, Report, BackgroundSessionLost)
        { Choose = (text, answers) => AdministrationPrompts?.Choose(text, answers) ?? Task.FromResult<int?>(null) };
        ChangedAll();
        return fakturaXl.Load();
    }
}
