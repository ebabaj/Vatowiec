namespace Vatowiec.Desktop.ViewModels;

// ADR-056: tytuł okna, pulpit po otwarciu firmy i dane okna POMOC → O programie.
public sealed partial class MainViewModel
{
    // Kartoteka kontrahentów otwiera się wyłącznie z menu; po otwarciu firmy widać pulpit.
    private bool contractorsScreen;

    public string WindowTitle => IsWorkspace && selectedCompany != null ? $"VATowiec — {selectedCompany.Name}" : "VATowiec";
    public string DashboardCompany => selectedCompany?.Name ?? "";
    public bool IsDashboard => IsWorkspace && !contractorsScreen && !IsEditing && !IsDataPortSettings && !IsCurrencyScreen && !IsGusSettings && !IsUsersSettings && !IsOwnPasswordChange && !IsPasswordPolicyScreen && !IsCompanyOperationsScreen && !IsCompanyBackupsScreen && !IsServerCertificateScreen && !IsExchangeRateAdministrationScreen && !IsDocumentArea;

    public Task<AboutLine[]> ReadAbout() => HelpInfo.About(api, IsWorkspace ? profile?.CompanyId : null, selectedCompany?.Name);
}
