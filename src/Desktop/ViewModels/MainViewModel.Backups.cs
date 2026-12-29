using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// ADR-044 krok 2 / ADR-045: FIRMA → Kopie zapasowe. Stan kopii i przypomnienie — CompanyBackupsViewModel
// (Stabilizacja 3, §12 krok 5), tworzony przy otwarciu firmy; tu tylko nawigacja i widoczność przypomnienia.
public sealed partial class MainViewModel
{
    private CompanyBackupsViewModel? companyBackups;

    // ADR-091 §10: katalog kopii tylko w instalacji na jednym komputerze; w sieci kopie są na serwerze (null).
    public LocalBackups? LocalBackups { get; init; }

    public CompanyBackupsViewModel? CompanyBackups => companyBackups;
    public bool IsCompanyBackupsScreen => IsWorkspace && screen == ActiveScreen.CompanyBackups;
    public bool IsBackupReminderVisible => companyBackups?.IsBackupReminderVisible == true;

    public Task OpenCompanyBackups() => Run(async () =>
    {
        if (api == null || profile == null || companyBackups is not { } backups) return;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenCompanyBackups(); }); return; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.CompanyBackups);
        await backups.Open();
    });

    public void CloseCompanyBackups()
    {
        if (busy) return;
        ResetCompanyBackups(); ChangedAll(); _ = LoadContractors();
    }

    private void ResetCompanyBackups() { Leave(ActiveScreen.CompanyBackups); companyBackups?.ResetScreen(); }

    // Przy otwarciu firmy (zaraz po odczycie profilu); przypomnienie sprawdza OpenCompanyCore po wczytaniu widoków tabel.
    private void CreateCompanyBackups(Guid companyId) =>
        companyBackups = new CompanyBackupsViewModel(api!, companyId, Host, () => profile?.CompanyId,
            () => IsCompanyBackupsScreen, () => IsWorkspace, () => IsBrowsingWorkspace || IsDashboard, LocalBackups, () => IsInstallationAdministrator);

    private void ClearBackupState() { ResetCompanyBackups(); companyBackups = null; }
}
