namespace Vatowiec.Desktop.ViewModels;

// ADR-044 krok 1: Ustawienia instalacji → Firmy. Treść ekranu — CompanyOperationsViewModel (Stabilizacja 3, §12 krok 4);
// tu tylko nawigacja.
public sealed partial class MainViewModel
{
    private CompanyOperationsViewModel? companyOperationsScreen;
    // Ekran otwarty z „Kopii zapasowych” firmy — „Wróć” prowadzi z powrotem do nich.
    private bool restoringFromBackups;

    public CompanyOperationsViewModel? CompanyOperationsScreen => companyOperationsScreen;
    public bool IsCompanyOperationsScreen => session != null && screen == ActiveScreen.CompanyOperations;

    // Z ekranu kopii firmy prosto do sekcji „Odtwarzanie z kopii” (ADR-091 §10).
    public async Task OpenRestore()
    {
        if (!IsCompanyBackupsScreen || !IsInstallationAdministrator || busy) return;
        ResetCompanyBackups();
        await OpenCompanyOperations();
        restoringFromBackups = IsCompanyOperationsScreen;
        if (restoringFromBackups) SettingsPlaceRequested?.Invoke("RestoreSection");
    }

    public Task OpenCompanyOperations()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange) return Task.CompletedTask;
        return Run(async () =>
        {
            Show(ActiveScreen.CompanyOperations);
            var model = companyOperationsScreen = new CompanyOperationsViewModel(api!, Host,
                () => IsCompanyOperationsScreen, () => IsInstallationAdministrator, LocalBackups);
            await model.Load();
        });
    }

    public Task CloseCompanyOperations()
    {
        if (busy) return Task.CompletedTask;
        if (restoringFromBackups && profile != null) { ResetCompanyOperations(); return OpenCompanyBackups(); }
        return Run(async () =>
        {
            ResetCompanyOperations(); Show(ActiveScreen.InstallationSettings);
            // Nowa firma pojawia się na liście firm dopiero po etapie Ready.
            if (api != null && profile == null) companies = await api.Companies();
        });
    }

    private void ResetCompanyOperations() { Leave(ActiveScreen.CompanyOperations); companyOperationsScreen = null; restoringFromBackups = false; }
}
