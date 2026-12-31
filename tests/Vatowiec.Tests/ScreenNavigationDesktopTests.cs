using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Tests;

// Stabilizacja 3 (§4.2): jeden stan aktywnego ekranu — w każdej chwili widać najwyżej jeden ekran,
// zamknięcie ekranu wraca tam, skąd użytkownik przyszedł (ADR-079; ustawienia firmy i instalacji — jak dotąd).
public sealed partial class DesktopTests
{
    private static string[] VisibleScreens(MainViewModel model) => new (string Name, bool Visible)[]
    {
        ("Logowanie", model.IsLogin), ("Wybór firmy", model.IsCompanySelection), ("Pulpit", model.IsDashboard),
        ("Kontrahenci", model.IsBrowsingWorkspace), ("Ustawienia firmy", model.IsDataPortSettings),
        ("Kopie", model.IsCompanyBackupsScreen), ("Waluty", model.IsCurrencyScreen), ("Dokumenty", model.IsDocumentsScreen),
        ("Słowniki dokumentów", model.IsDocumentDictionariesScreen), ("Ustawienia instalacji", model.IsGusSettings),
        ("Użytkownicy", model.IsUsersSettings), ("Polityka haseł", model.IsPasswordPolicyScreen),
        ("Firmy", model.IsCompanyOperationsScreen), ("Certyfikat", model.IsServerCertificateScreen),
        ("Kursy NBP", model.IsExchangeRateAdministrationScreen), ("Własne hasło", model.IsOwnPasswordChange),
    }.Where(x => x.Visible).Select(x => x.Name).ToArray();

    private static void AssertScreen(MainViewModel model, string expected) => Assert.Equal([expected], VisibleScreens(model));

    [Fact]
    public async Task CompanyScreens_AreExclusive_AndCloseToDashboardOrContractors()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "ViewExchangeRates"], BackupData = Status(Guid.Empty, false, false) };
        using var model = new MainViewModel(_ => api) { UserName = "operator" };
        AssertScreen(model, "Logowanie");
        await model.Login("temporary");
        AssertScreen(model, "Wybór firmy");
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany();
        AssertScreen(model, "Pulpit");

        await model.NavigateContractors(); AssertScreen(model, "Kontrahenci");
        Assert.True(model.CanBrowse);
        await model.OpenDataPortSettings(); AssertScreen(model, "Ustawienia firmy");
        Assert.False(model.CanBrowse);
        model.CloseDataPortSettings(); AssertScreen(model, "Pulpit");

        await model.OpenCurrencies(true); AssertScreen(model, "Waluty");
        model.CloseCurrencies(); AssertScreen(model, "Pulpit");

        await model.OpenCompanyBackups(); AssertScreen(model, "Kopie");
        model.CloseCompanyBackups(); AssertScreen(model, "Pulpit");

        model.OpenOwnPasswordChange(); AssertScreen(model, "Własne hasło");
        model.CancelOwnPasswordChange(); await WaitIdle(model);
        AssertScreen(model, "Pulpit");

        await model.ChangeCompany();
        AssertScreen(model, "Wybór firmy");
    }

    [Fact]
    public async Task DocumentArea_IsOneScreen_AndClosesToPreviousScreen()
    {
        using var model = await TableViewTests.Open(new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] });
        await model.OpenDocuments(); AssertScreen(model, "Dokumenty");
        await model.OpenDocumentDictionaries(); AssertScreen(model, "Słowniki dokumentów");
        Assert.Null(model.Documents);
        // ADR-079: „Zamknij” wraca tam, skąd użytkownik przyszedł — słowniki otwarte z dokumentów wracają do dokumentów,
        // a dokumenty otwarte z kartoteki — do kartoteki.
        model.CloseDocumentArea(); await WaitIdle(model);
        AssertScreen(model, "Dokumenty");
        model.CloseDocumentArea(); await WaitIdle(model);
        AssertScreen(model, "Kontrahenci");
        await model.OpenDocuments(); await model.OpenCurrencies();
        AssertScreen(model, "Waluty");
        Assert.Null(model.Documents);
    }

    [Fact]
    public async Task InstallationScreens_ReturnToInstallationSettings_AndKeepCompanyClosedOnExit()
    {
        var api = new FakeApi { InstallationAdmin = true };
        using var model = new MainViewModel(_ => api) { UserName = "installation-admin" };
        await model.Login("temporary");
        model.SelectedCompany = model.Companies[0];
        await model.OpenCompany(); await model.NavigateContractors();

        await model.OpenGusSettings(); AssertScreen(model, "Ustawienia instalacji");
        await model.OpenUsersSettings(); AssertScreen(model, "Użytkownicy");
        model.CloseUsersSettings(); AssertScreen(model, "Ustawienia instalacji");
        // Działy z formularzem (ADR-110) zmieniają się na liście, bez zamykania poprzedniego.
        await model.OpenPasswordPolicy(); AssertScreen(model, "Polityka haseł");
        await model.OpenInstallationSection(InstallationSections.DeleteCompany); AssertScreen(model, "Firmy");
        await model.OpenInstallationSection(InstallationSections.ExchangeRates); AssertScreen(model, "Kursy NBP");
        await model.OpenInstallationSection(InstallationSections.Vies); AssertScreen(model, "Ustawienia instalacji");

        // Zamknięcie ustawień instalacji przy otwartej firmie — pulpit, nie dawny ekran kartoteki.
        model.CloseGusSettings(); await WaitIdle(model);
        AssertScreen(model, "Pulpit");

        await model.ChangeCompany();
        await model.OpenGusSettings(); AssertScreen(model, "Ustawienia instalacji");
        await model.OpenUsersSettings(); AssertScreen(model, "Użytkownicy");
        model.CloseUsersSettings(); model.CloseGusSettings(); await WaitIdle(model);
        AssertScreen(model, "Wybór firmy");
    }

    private static async Task WaitIdle(MainViewModel model)
    {
        for (var i = 0; i < 200 && model.IsBusy; i++) await Task.Delay(5);
        Assert.False(model.IsBusy);
    }
}
