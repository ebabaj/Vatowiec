namespace Vatowiec.Desktop.ViewModels;

// FIRMA → Ustawienia firmy: nawigacja. Integracje zewnętrzne (DataPort, FakturaXL, KSeF) — CompanyIntegrationsViewModel
// (Stabilizacja 3, §12 krok 8), Podatki — CompanyTaxSettingsViewModel.
public sealed partial class MainViewModel
{
    private CompanyIntegrationsViewModel? companyIntegrations;

    public CompanyIntegrationsViewModel? CompanyIntegrations => companyIntegrations;
    public bool IsDataPortSettings => IsWorkspace && screen == ActiveScreen.CompanySettings;

    public Task OpenDataPortSettings() => Run(async () =>
    {
        if (api == null || profile == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenDataPortSettings(); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.CompanySettings);
        companyIntegrations = new CompanyIntegrationsViewModel(api, profile.CompanyId, Host, () => IsDataPortSettings, () => profile?.CompanyId,
            () => selectedCompany?.Permissions.Contains("ManageCompanyIntegrations") == true, request => FilePicker?.Invoke(request) ?? Task.FromResult(FilePickResult.Cancelled));
        await ReadCompanySettings();
    });

    public Task RefreshDataPortStatus() => Run(ReadCompanySettings);

    private async Task ReadCompanySettings()
    {
        if (api == null || profile == null || !IsDataPortSettings || companyIntegrations is not { } integrations) return;
        await integrations.Load();
        await ReadTaxSettings();
        await ReadDocumentSettings();
    }

    public void CloseDataPortSettings()
    {
        if (busy) return;
        ResetDataPortSettings(); ChangedAll(); _ = LoadContractors();
    }

    private void ResetDataPortSettings() { Leave(ActiveScreen.CompanySettings); companyIntegrations = null; ResetTaxSettings(); ResetDocumentSettings(); ResetCompanyBackups(); }
}
