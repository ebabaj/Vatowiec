namespace Vatowiec.Desktop.ViewModels;

// ADR-044 krok 1: Ustawienia instalacji → FIRMY. Treść ekranu — CompanyOperationsViewModel (Stabilizacja 3, §12 krok 4);
// tu tylko nawigacja.
public sealed partial class MainViewModel
{
    private CompanyOperationsViewModel? companyOperationsScreen;
    // Ustawienia otwarte z „Kopii zapasowych” firmy — „Zamknij” prowadzi z powrotem do nich.
    private bool restoringFromBackups;
    private bool companiesVisited;

    public CompanyOperationsViewModel? CompanyOperationsScreen => companyOperationsScreen;
    public bool IsCompanyOperationsScreen => session != null && screen == ActiveScreen.CompanyOperations;

    // Z ekranu kopii firmy prosto do działu „Kopie i odtwarzanie” (ADR-091 §10).
    public async Task OpenRestore()
    {
        if (!IsCompanyBackupsScreen || !IsInstallationAdministrator || busy) return;
        ResetCompanyBackups();
        await OpenCompanyOperations(InstallationSections.Restore);
        restoringFromBackups = IsCompanyOperationsScreen;
    }

    public Task OpenCompanyOperations(string part = InstallationSections.NewCompany)
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange) return Task.CompletedTask;
        return Run(async () =>
        {
            Show(ActiveScreen.CompanyOperations); companiesVisited = true;
            var model = companyOperationsScreen = new CompanyOperationsViewModel(api!, Host,
                () => IsCompanyOperationsScreen, () => IsInstallationAdministrator, LocalBackups)
            { Part = part };
            await model.Load();
        });
    }

    private void ResetCompanyOperations() { Leave(ActiveScreen.CompanyOperations); companyOperationsScreen = null; restoringFromBackups = false; companiesVisited = false; }
}
