namespace Vatowiec.Desktop.ViewModels;

// Ustawienia instalacji (ekran nadrzędny ekranów administracji). Treść — InstallationSettingsViewModel
// (Stabilizacja 3, §12 krok 7); tu nawigacja i rola administratora instalacji.
public sealed partial class MainViewModel
{
    private InstallationSettingsViewModel? installationSettings;

    public InstallationSettingsViewModel? InstallationSettings => installationSettings;
    public bool IsInstallationAdministrator => session?.IsInstallationAdministrator == true;
    public bool IsGusSettings => session != null && screen == ActiveScreen.InstallationSettings && !IsOwnPasswordChange;
    public bool CanOpenGusSettings => IsInstallationAdministrator && !busy && !IsOwnPasswordChange;

    public Task OpenGusSettings()
    {
        if (!CanOpenGusSettings) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenGusSettings(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        return Run(async () =>
        {
            Show(ActiveScreen.InstallationSettings);
            var model = installationSettings = new InstallationSettingsViewModel(api!, Host, () => IsGusSettings, () => IsInstallationAdministrator, BackgroundSessionLost);
            await model.Load();
        });
    }

    public void CloseGusSettings() { if (!busy) { ResetGusSettings(); ChangedAll(); _ = LoadContractors(); } }

    private void ResetGusSettings()
    {
        ResetCompanyOperations(); serverCertificate = null; Leave(ActiveScreen.ServerCertificate);
        exchangeRateAdministration = null; Leave(ActiveScreen.ExchangeRates);
        printTemplates = null; Leave(ActiveScreen.PrintTemplates); taxRules = null; Leave(ActiveScreen.TaxRules); jpkDefinitions = null; Leave(ActiveScreen.JpkDefinitions); ownFields = null; Leave(ActiveScreen.OwnFields); Leave(ActiveScreen.InstallationSettings);
        installationSettings = null;
    }
}
