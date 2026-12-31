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
            await (installationSettings = NewInstallationSettings()).Load();
        });
    }

    private InstallationSettingsViewModel NewInstallationSettings()
    {
        var model = new InstallationSettingsViewModel(api!, Host, () => session != null && IsInstallationArea && !IsOwnPasswordChange, () => IsInstallationAdministrator, BackgroundSessionLost);
        model.PropertyChanged += (_, e) => { if (installationSettings == model && e.PropertyName == nameof(model.IsDirty)) InstallationChanged(); };
        model.Sms.PropertyChanged += (_, e) => { if (installationSettings == model && e.PropertyName == nameof(model.Sms.SenderName)) InstallationChanged(); };
        return model;
    }

    // „Zamknij” w każdym dziale zamyka całe ustawienia (ADR-110); z odtwarzania otwartego z „Kopii zapasowych” wraca się do kopii firmy.
    public void CloseGusSettings()
    {
        if (busy) return;
        void Close()
        {
            var (toBackups, newCompanies) = (restoringFromBackups && profile != null, companiesVisited && profile == null);
            ResetGusSettings(); ResetPasswordPolicy(); ChangedAll();
            if (toBackups) { _ = OpenCompanyBackups(); return; }
            _ = LoadContractors();
            // Nowa firma pojawia się na liście firm dopiero po etapie Ready.
            if (newCompanies) _ = Run(async () => companies = await api!.Companies());
        }
        if (HasInstallationChanges) RequestDiscard(Close); else Close();
    }

    private void ResetGusSettings()
    {
        Secrets?.Clear();
        ResetCompanyOperations(); serverCertificate = null; Leave(ActiveScreen.ServerCertificate);
        exchangeRateAdministration = null; Leave(ActiveScreen.ExchangeRates);
        printTemplates = null; Leave(ActiveScreen.PrintTemplates); taxRules = null; Leave(ActiveScreen.TaxRules); jpkDefinitions = null; Leave(ActiveScreen.JpkDefinitions); ownFields = null; Leave(ActiveScreen.OwnFields); Leave(ActiveScreen.InstallationSettings);
        installationSettings = null;
    }
}
