using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-053: Ustawienia firmy → Integracje zewnętrzne → FakturaXL (token API firmy) oraz ekran
// DOKUMENTY → FakturaXL (logika w FakturaXlViewModel).
public sealed partial class MainViewModel
{
    private FakturaXlConfigurationResponse? fakturaXlConfiguration;
    private bool confirmFakturaXlDelete;
    private FakturaXlViewModel? fakturaXl;

    public bool CanManageFakturaXl => IsDataPortSettings && !busy && fakturaXlConfiguration != null && selectedCompany?.Permissions.Contains("ManageCompanyIntegrations") == true;
    public bool CanDeleteFakturaXlToken => CanManageFakturaXl && fakturaXlConfiguration?.IsConfigured == true;
    public bool ConfirmFakturaXlDelete => confirmFakturaXlDelete;
    public string FakturaXlStatus => fakturaXlConfiguration == null ? "Stan niepobrany" : fakturaXlConfiguration.IsConfigured ? "Token zapisany" : "Brak tokenu";

    private async Task ReadFakturaXlStatus()
    {
        if (api == null || profile == null || !IsDataPortSettings) return;
        fakturaXlConfiguration = null; confirmFakturaXlDelete = false;
        try { AcceptFakturaXlStatus(await api.FakturaXlConfiguration(profile.CompanyId)); }
        catch (NotSupportedException) { }
    }

    private void AcceptFakturaXlStatus(FakturaXlConfigurationResponse value)
    {
        if (profile == null || value.CompanyId != profile.CompanyId) throw new ApiException(502, "API zwróciło konfigurację innej firmy. Odmowa wyświetlenia.");
        fakturaXlConfiguration = value; confirmFakturaXlDelete = false;
    }

    public Task SaveFakturaXlToken(string token)
    {
        if (!CanManageFakturaXl) return Task.CompletedTask;
        return Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("Wpisz token API z ustawień konta FakturaXL.");
            AcceptFakturaXlStatus(await api!.SaveFakturaXlToken(profile!.CompanyId, new() { Token = token, RowVersion = fakturaXlConfiguration!.RowVersion }));
            message = "Zapisano zaszyfrowany token FakturaXL dla tej firmy. Nie wykonano zapytania do FakturaXL.";
        });
    }

    public void RequestFakturaXlDelete() { if (CanDeleteFakturaXlToken) { confirmFakturaXlDelete = true; ChangedAll(); } }
    public void CancelFakturaXlDelete() { confirmFakturaXlDelete = false; ChangedAll(); }

    public Task DeleteFakturaXlToken()
    {
        if (!CanDeleteFakturaXlToken || !confirmFakturaXlDelete) return Task.CompletedTask;
        return Run(async () =>
        {
            AcceptFakturaXlStatus(await api!.DeleteFakturaXlToken(profile!.CompanyId, new(fakturaXlConfiguration!.RowVersion, true)));
            message = "Usunięto token FakturaXL tej firmy.";
        });
    }

    // ---- DOKUMENTY → FakturaXL ----
    public FakturaXlViewModel? FakturaXl => fakturaXl;
    public bool IsFakturaXlScreen => IsWorkspace && fakturaXl != null;

    public Task OpenFakturaXl()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenFakturaXl(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        fakturaXl = new FakturaXlViewModel(api, selectedCompany.CompanyId, CanEditDocuments && CanEditContractors, Run, Report, BackgroundSessionLost);
        ChangedAll();
        return fakturaXl.Load();
    }
}
