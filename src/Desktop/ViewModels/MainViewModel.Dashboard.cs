namespace Vatowiec.Desktop.ViewModels;

// ADR-056: tytuł okna, pulpit po otwarciu firmy i dane okna POMOC → O programie.
public sealed partial class MainViewModel
{
    public string WindowTitle => IsWorkspace && selectedCompany != null ? $"VATowiec — {selectedCompany.Name}" : "VATowiec";
    public string DashboardCompany => selectedCompany?.Name ?? "";
    // Kartoteka kontrahentów otwiera się wyłącznie z menu; po otwarciu firmy widać pulpit.
    public bool IsDashboard => IsWorkspace && screen == ActiveScreen.Dashboard && !IsEditing && !IsOwnPasswordChange;

    public Task<AboutLine[]> ReadAbout() => HelpInfo.About(api, IsWorkspace ? profile?.CompanyId : null, selectedCompany?.Name);
}
