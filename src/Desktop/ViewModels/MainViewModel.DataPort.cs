namespace Vatowiec.Desktop.ViewModels;

// FIRMA → Ustawienia firmy: nawigacja; działy i ich operacje — MainViewModel.CompanySections (ADR-110). Połączenia (DataPort, FakturaXL, KSeF) — CompanyIntegrationsViewModel
// (Stabilizacja 3, §12 krok 8), Podatki — CompanyTaxSettingsViewModel.
public sealed partial class MainViewModel
{
    private CompanyIntegrationsViewModel? companyIntegrations;

    public CompanyIntegrationsViewModel? CompanyIntegrations => companyIntegrations;
    public bool IsDataPortSettings => IsWorkspace && screen == ActiveScreen.CompanySettings;

    public Task OpenDataPortSettings() => OpenCompanySettings(CompanySections.TaxOffices);

    private Task OpenCompanySettings(string section) => Run(async () =>
    {
        if (api == null || profile == null) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenCompanySettings(section); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.CompanySettings); companySection = section == CompanySections.Currencies && !CanViewRates ? CompanySections.TaxOffices : section;
        var integrations = companyIntegrations = new CompanyIntegrationsViewModel(api, profile.CompanyId, Host, () => IsDataPortSettings, () => profile?.CompanyId,
            () => selectedCompany?.Permissions.Contains("ManageCompanyIntegrations") == true, request => FilePicker?.Invoke(request) ?? Task.FromResult(FilePickResult.Cancelled));
        void Follow(System.ComponentModel.INotifyPropertyChanged model) => model.PropertyChanged += (_, _) => { if (companyIntegrations == integrations) CompanySettingsChanged(); };
        Follow(integrations); Follow(integrations.Sms);
        await ReadCompanySettings();
        if (companySection == CompanySections.Currencies) await ShowCompanyCurrencies();
    });

    public Task RefreshDataPortStatus()
    {
        if (busy || !IsDataPortSettings) return Task.CompletedTask;
        if (HasCompanyChanges) { RequestDiscard(() => { DiscardCompanyChanges(); _ = Run(ReadCompanySettings); }); return Task.CompletedTask; }
        return Run(ReadCompanySettings);
    }

    private async Task ReadCompanySettings()
    {
        if (api == null || profile == null || !IsDataPortSettings || companyIntegrations is not { } integrations) return;
        await ReadTaxSettings();
        await ReadDocumentSettings();
        await integrations.Load();
    }

    public void CloseDataPortSettings()
    {
        if (busy) return;
        void Close() { ResetDataPortSettings(); ChangedAll(); _ = LoadContractors(); }
        if (HasCompanyChanges) RequestDiscard(Close); else Close();
    }

    private void ResetDataPortSettings() { Secrets?.Clear(); Leave(ActiveScreen.CompanySettings); companyIntegrations = null; ResetTaxSettings(); ResetDocumentSettings(); ResetCompanyBackups(); }
}
