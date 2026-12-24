using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// „Dodaj firmę” na ekranie wyboru firmy — treść w NewCompanyViewModel.
public sealed partial class MainViewModel
{
    private NewCompanyViewModel? newCompany;
    public NewCompanyViewModel? NewCompany => newCompany;
    public bool IsNewCompanyVisible => IsCompanySelection && newCompany != null;
    public TimeSpan? NewCompanyPollInterval { get; init; } // dla testów

    public Task AddCompany()
    {
        if (busy || !IsCompanySelection || api is not { } client) return Task.CompletedTask;
        if (!IsInstallationAdministrator)
        {
            Report("Nową firmę zakłada administrator instalacji. Poproś go o założenie firmy i nadanie Ci do niej dostępu.");
            return Task.CompletedTask;
        }
        if (newCompany is { IsWaiting: true }) return Task.CompletedTask;
        return Run(async () =>
        {
            NewCompanyViewModel? model = null;
            model = new NewCompanyViewModel(client, Host, () => disposed || newCompany != model, CompanyReady, () => CloseNewCompany(model), BackgroundSessionLost) { PollInterval = NewCompanyPollInterval ?? TimeSpan.FromSeconds(3) };
            await model.Load();
            newCompany = model;
        });
    }

    public void CancelNewCompany()
    {
        if (newCompany is { IsWaiting: true }) Report("Program zakłada firmę dalej. Gotową zobaczysz na liście po „Odśwież listę”.");
        CloseNewCompany(newCompany);
    }

    private void CloseNewCompany(NewCompanyViewModel? model)
    {
        if (model == null || newCompany != model) return;
        newCompany = null; ChangedAll();
    }

    // Gotowa firma: na liście i od razu zaznaczona. Gdy użytkownik otworzył już inną firmę, lista w menu i tak czyta się na nowo.
    // false — trwa inne działanie, program spróbuje za chwilę.
    private async Task<bool> CompanyReady(Guid companyId)
    {
        if (api is not { } client || !IsCompanySelection) return true;
        var fresh = await client.Companies();
        if (busy) return false;
        if (!ReferenceEquals(client, api) || !IsCompanySelection) return true;
        companies = fresh;
        selectedCompany = fresh.FirstOrDefault(x => x.CompanyId == companyId) ?? selectedCompany;
        return true;
    }
}
