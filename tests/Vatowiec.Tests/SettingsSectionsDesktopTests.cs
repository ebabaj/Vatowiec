using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts.ServerTls;

namespace Vatowiec.Tests;

// ADR-110: lista działów po lewej stronie ustawień.
public sealed partial class DesktopTests
{
    private static SettingsSection Section(MainViewModel model, string key) => model.InstallationSectionGroups.SelectMany(x => x.Sections).Single(x => x.Key == key);
    private static WorkspaceOperation Operation(MainViewModel model, string id) => model.InstallationOperations.Single(x => x.AutomationId == id);

    [Fact]
    public async Task InstallationSections_ShowEveryPartAndItsState()
    {
        var api = new FakeApi { InstallationAdmin = true };
        using var model = await Open(api);
        Assert.Empty(model.InstallationSectionGroups);
        await model.OpenGusSettings();
        Assert.Equal(["FIRMY", "UŻYTKOWNICY", "POŁĄCZENIA", "PODATKI I WYDRUKI"], model.InstallationSectionGroups.Select(x => x.Title));
        Assert.Equal(InstallationSections.All.Select(x => x.Key), model.InstallationSectionGroups.SelectMany(x => x.Sections).Select(x => x.Key));
        Assert.True(Section(model, InstallationSections.Gus).IsSelected);
        Assert.Equal(("TEST", SettingsTone.Attention), (Section(model, InstallationSections.Mf).State, Section(model, InstallationSections.Mf).Tone));

        await model.OpenInstallationSection(InstallationSections.Mf);
        Assert.Equal(InstallationSections.Mf, Assert.Single(model.InstallationSectionGroups.SelectMany(x => x.Sections), x => x.IsSelected).Key);
        Assert.False(Operation(model, "SaveRegistrySettings").Command.CanExecute(null));
        var editor = model.InstallationSettings!.RegistrySettingsEditor!; editor.SelectedEnvironment = 1; editor.ConfirmProduction = true;
        Assert.True(Operation(model, "SaveRegistrySettings").Command.CanExecute(null));
        await model.InstallationSettings!.SaveRegistryConfiguration();
        Assert.Equal(("PRODUKCJA", SettingsTone.Good), (Section(model, InstallationSections.Mf).State, Section(model, InstallationSections.Mf).Tone));
        Assert.False(model.HasUnsavedChanges);

        // Produkcyjny GUS bez klucza nie zadziała — widać to bez otwierania działu.
        await model.OpenInstallationSection(InstallationSections.Gus);
        editor = model.InstallationSettings!.RegistrySettingsEditor!; editor.SelectedEnvironment = 1; editor.ConfirmProduction = true;
        await model.InstallationSettings!.SaveRegistryConfiguration();
        Assert.Equal("brak klucza", Section(model, InstallationSections.Gus).State);
        await model.InstallationSettings!.SaveGusKey("fake-key");
        Assert.Equal("PRODUKCJA", Section(model, InstallationSections.Gus).State);
    }

    [Fact]
    public async Task InstallationSections_AskBeforeLosingChanges_AndCloseIsAlwaysLast()
    {
        var api = new FakeApi { InstallationAdmin = true };
        using var model = await Open(api);
        await model.OpenGusSettings();
        foreach (var item in InstallationSections.All.Where(x => !x.OpensScreen))
        {
            await model.OpenInstallationSection(item.Key); await WaitIdle(model);
            Assert.Equal(item.Key, model.InstallationSection);
            Assert.Equal("CloseGusSettings", model.InstallationOperations[^1].AutomationId);
            Assert.False(model.HasUnsavedChanges, item.Key);
        }
        await model.OpenInstallationSection(InstallationSections.NewCompany);
        model.CompanyOperationsScreen!.NewCompanyName = "Nowa firma fikcyjna";
        await model.OpenInstallationSection(InstallationSections.Vies);
        Assert.True(model.DiscardPrompt); Assert.Equal(InstallationSections.NewCompany, model.InstallationSection);
        model.KeepEditing(); Assert.Equal("Nowa firma fikcyjna", model.CompanyOperationsScreen!.NewCompanyName);
        await model.OpenInstallationSection(InstallationSections.Vies); model.ConfirmDiscard(); await WaitIdle(model);
        Assert.Equal(InstallationSections.Vies, model.InstallationSection); Assert.Empty(api.ProvisionRequests);

        // Porzucona zmiana środowiska nie wraca po powrocie na dział.
        model.InstallationSettings!.RegistrySettingsEditor!.SelectedEnvironment = 1;
        await model.OpenInstallationSection(InstallationSections.Mf); model.ConfirmDiscard(); await WaitIdle(model);
        await model.OpenInstallationSection(InstallationSections.Vies);
        Assert.Equal(0, model.InstallationSettings!.RegistrySettingsEditor!.SelectedEnvironment); Assert.Empty(api.RegistrySaves);
    }

    [Fact]
    public async Task InstallationSection_WithTable_ReturnsToItsPlaceOnList()
    {
        var api = new FakeApi { InstallationAdmin = true };
        using var model = await Open(api);
        await model.OpenGusSettings();
        await model.OpenInstallationSection(InstallationSections.Users);
        Assert.True(model.IsUsersSettings); Assert.False(model.IsInstallationFrame);
        model.CloseUsersSettings();
        Assert.True(model.IsScreenSection); Assert.True(Section(model, InstallationSections.Users).IsSelected);
        Assert.Equal(["OpenInstallationScreen", "CloseGusSettings"], model.InstallationOperations.Select(x => x.AutomationId));
        await model.OpenInstallationSection(InstallationSections.Users); Assert.True(model.IsUsersSettings);
    }

    private static SettingsSection CompanyItem(MainViewModel model, string key) => model.CompanySectionGroups.SelectMany(x => x.Sections).Single(x => x.Key == key);
    private static WorkspaceOperation CompanyOperation(MainViewModel model, string id) => model.CompanySectionOperations.Single(x => x.AutomationId == id);
    private static FakeApi CompanyApi(params string[] permissions) => new() { Permissions = ["ViewProfile", "ManageCompanyIntegrations", .. permissions], Tax = new CompanyTaxSettingsDesktopTests.FakeApi() };

    private sealed class TypedSecrets : ISecretFields
    {
        public Dictionary<string, string> Values { get; } = [];
        public string Take(string id) { Values.Remove(id, out var text); return text ?? ""; }
        public bool IsTyped(string? id = null) => id is null ? Values.Count > 0 : Values.ContainsKey(id);
        public void Clear() => Values.Clear();
    }

    [Fact]
    public async Task CompanySections_ShowEveryPartItsStateAndOperations()
    {
        var api = CompanyApi("ViewExchangeRates");
        using var model = await Open(api);
        Assert.Empty(model.CompanySectionGroups);
        await model.OpenDataPortSettings();
        Assert.Equal(["PODATKI", "FIRMA", "POŁĄCZENIA"], model.CompanySectionGroups.Select(x => x.Title));
        Assert.Equal(CompanySections.All.Select(x => x.Key), model.CompanySectionGroups.SelectMany(x => x.Sections).Select(x => x.Key));
        Assert.Equal(CompanySections.TaxOffices, Assert.Single(model.CompanySectionGroups.SelectMany(x => x.Sections), x => x.IsSelected).Key);
        // Dane fikcyjne mają urząd VAT, ale nie mają urzędu PIT.
        Assert.Equal(("uzupełnij", SettingsTone.Attention), (CompanyItem(model, CompanySections.TaxOffices).State, CompanyItem(model, CompanySections.TaxOffices).Tone));
        Assert.Equal("nie podłączono", CompanyItem(model, CompanySections.Ksef).State);
        Assert.DoesNotContain(CompanySections.All, x => x.OpensScreen);
        foreach (var item in CompanySections.All.Where(x => x.Key != CompanySections.Currencies))
        {
            await model.OpenCompanySection(item.Key);
            Assert.Equal(item.Key, model.CompanySection); Assert.False(model.HasUnsavedChanges, item.Key);
            Assert.Equal("CloseCompanySettings", model.CompanySectionOperations[^1].AutomationId);
            // Bez zmian nie ma czego zapisywać.
            Assert.DoesNotContain(model.CompanySectionOperations, x => x.AutomationId.StartsWith("Save", StringComparison.Ordinal) && x.Command.CanExecute(null));
        }
        await model.OpenCompanySection(CompanySections.Ksef);
        model.CompanyIntegrations!.KsefInterval = "30";
        Assert.True(CompanyOperation(model, "SaveKsefSettings").Command.CanExecute(null));
        await model.CompanyIntegrations.SaveKsefSettings("token-fikcyjny");
        Assert.Equal(("PRODUKCJA", SettingsTone.Good), (CompanyItem(model, CompanySections.Ksef).State, CompanyItem(model, CompanySections.Ksef).Tone));
        Assert.False(model.HasUnsavedChanges);
    }

    [Fact]
    public async Task CompanySections_Currencies_KeepSectionList_AndHideWithoutRight()
    {
        using (var model = await Open(CompanyApi()))
        {
            await model.OpenDataPortSettings();
            Assert.DoesNotContain(model.CompanySectionGroups.SelectMany(x => x.Sections), x => x.Key == CompanySections.Currencies);
            await model.OpenCompanySection(CompanySections.Currencies); Assert.False(model.IsCurrencyScreen);
        }
        using var full = await Open(CompanyApi("ViewExchangeRates"));
        await full.OpenDataPortSettings(); await full.OpenCompanySection(CompanySections.Currencies);
        // Uwaga użytkowniczki 2027-01-01: w Walutach zostaje lista działów, menu i droga w zgłoszeniu wskazują Ustawienia firmy.
        Assert.True(full.IsCurrencyScreen); Assert.True(full.IsCompanyCurrencies); Assert.True(full.Currencies!.IsCurrencySettings);
        Assert.Equal(CompanySections.All.Select(x => x.Key), full.CompanySectionGroups.SelectMany(x => x.Sections).Select(x => x.Key));
        Assert.Equal(CompanySections.Currencies, Assert.Single(full.CompanySectionGroups.SelectMany(x => x.Sections), x => x.IsSelected).Key);
        Assert.Equal("Ustawienia firmy — Waluty", full.CurrencyTitle); Assert.Equal("CompanySettings", full.MenuScreen);
        Assert.DoesNotContain(full.WorkspaceOperations, x => x.AutomationId == "RatesTab");
        // Następny dział otwiera się wprost z listy, a powrót na Waluty nie czyta ustawień od nowa.
        var integrations = full.CompanyIntegrations;
        await full.OpenCompanySection(CompanySections.Ksef); await WaitIdle(full);
        Assert.True(full.IsKsefPart); Assert.Null(full.Currencies); Assert.Same(integrations, full.CompanyIntegrations);
        await full.OpenCompanySection(CompanySections.Currencies); await WaitIdle(full); Assert.True(full.IsCompanyCurrencies);
        // „Zamknij” zamyka całe ustawienia — jak w każdym dziale.
        full.CloseCurrencies(); await WaitIdle(full);
        Assert.True(full.IsDashboard); Assert.Null(full.CompanyIntegrations); Assert.Empty(full.CompanySectionGroups);
        // Z menu ustawienia zaczynają się od pierwszego działu.
        await full.OpenDataPortSettings(); Assert.Equal(CompanySections.TaxOffices, full.CompanySection);
    }

    [Fact]
    public async Task CompanySections_Currencies_AskBeforeLosingCurrency_AndReturnFromAnotherScreen()
    {
        var api = CompanyApi("ViewExchangeRates", "ManageCurrencies");
        using var model = await Open(api);
        await model.OpenDataPortSettings(); await model.OpenCompanySection(CompanySections.Currencies);
        void Change() => model.Currencies!.CurrencyEditor!.IsActive = !model.Currencies.CurrencyEditor.IsActive;
        Change();
        await model.OpenCompanySection(CompanySections.Sms); Assert.True(model.DiscardPrompt); Assert.True(model.IsCompanyCurrencies);
        model.KeepEditing(); Assert.True(model.Currencies!.IsDirty);
        await model.OpenCompanySection(CompanySections.Sms); model.ConfirmDiscard(); await WaitIdle(model);
        Assert.True(model.IsCompanySmsPart); Assert.False(model.HasUnsavedChanges); Assert.Empty(api.CurrencyWrites);

        // Kursy NBP otwarte z menu zamykają się z powrotem na dziale „Waluty” z listą działów.
        await model.OpenCompanySection(CompanySections.Currencies); await WaitIdle(model);
        await model.OpenCurrencies();
        Assert.False(model.IsCompanyCurrencies); Assert.Empty(model.CompanySectionGroups); Assert.Equal("Kursy walut NBP", model.CurrencyTitle); Assert.Equal("CurrencyRates", model.MenuScreen);
        model.CloseCurrencies(); await WaitIdle(model);
        Assert.True(model.IsCompanyCurrencies); Assert.NotEmpty(model.CompanySectionGroups);

        // Z menu SŁOWNIKI → Waluty ekran zostaje na całą szerokość.
        await model.OpenCurrencies(true);
        Assert.False(model.IsCompanyCurrencies); Assert.Equal("Waluty firmy", model.CurrencyTitle); Assert.Contains(model.WorkspaceOperations, x => x.AutomationId == "RatesTab");
    }

    [Fact]
    public async Task CompanySections_AskBeforeLosingChanges()
    {
        var api = CompanyApi();
        using var model = await Open(api);
        await model.OpenDataPortSettings();
        model.TaxSettings.JpkMergeEntryParts = !model.TaxSettings.JpkMergeEntryParts;
        await model.OpenCompanySection(CompanySections.Ksef);
        Assert.True(model.DiscardPrompt); Assert.Equal(CompanySections.TaxOffices, model.CompanySection);
        model.KeepEditing(); Assert.True(model.TaxSettings.IsOfficesDirty);
        await model.OpenCompanySection(CompanySections.Ksef); model.ConfirmDiscard();
        Assert.Equal(CompanySections.Ksef, model.CompanySection); Assert.False(model.TaxSettings.IsOfficesDirty);

        model.CompanyIntegrations!.KsefSending = true;
        model.CloseDataPortSettings(); Assert.True(model.DiscardPrompt); model.KeepEditing(); Assert.True(model.IsDataPortSettings);
        await model.RefreshDataPortStatus(); Assert.True(model.DiscardPrompt); model.ConfirmDiscard(); await WaitIdle(model);
        Assert.False(model.CompanyIntegrations!.KsefSending); Assert.Empty(api.KsefSaves);

        await model.OpenCompanySection(CompanySections.TaxForm);
        CompanyOperation(model, "AddTaxYear").Command.Execute(null);
        await model.OpenCompanySection(CompanySections.Sms); Assert.True(model.DiscardPrompt); model.ConfirmDiscard();
        Assert.DoesNotContain(model.TaxSettings.TaxYears, x => x.IsNew);
        model.CompanyIntegrations!.Sms.IsEnabled = true;
        await model.OpenCompanySection(CompanySections.Documents); Assert.True(model.DiscardPrompt); model.ConfirmDiscard();
        Assert.False(model.CompanyIntegrations!.Sms.IsEnabled); Assert.Equal(CompanySections.Documents, model.CompanySection);
        model.CloseDataPortSettings(); Assert.False(model.DiscardPrompt); Assert.True(model.IsDashboard);
    }

    [Fact]
    public async Task CompanySections_TypedKeyIsAChange_AndIsTakenOnce()
    {
        var api = CompanyApi();
        using var model = await Open(api);
        var secrets = new TypedSecrets(); model.Secrets = secrets;
        await model.OpenDataPortSettings(); await model.OpenCompanySection(CompanySections.DataPort);
        Assert.False(CompanyOperation(model, "SaveDataPortKey").Command.CanExecute(null));
        secrets.Values["DataPortKey"] = "klucz-fikcyjny";
        Assert.True(model.HasUnsavedChanges);
        model.SaveCompanySection(); await WaitIdle(model);
        Assert.Equal(1, api.KeySaves); Assert.Empty(secrets.Values); Assert.False(model.HasUnsavedChanges);
        Assert.Equal("klucz zapisany", CompanyItem(model, CompanySections.DataPort).State);

        secrets.Values["DataPortKey"] = "porzucony";
        await model.OpenCompanySection(CompanySections.Ksef); model.ConfirmDiscard();
        Assert.Empty(secrets.Values); Assert.Equal(1, api.KeySaves);
        // Certyfikat obok nie kasuje niezapisanych pól pobierania.
        model.CompanyIntegrations!.KsefInterval = "45";
        using var own = KsefCertificateTests.Create(true);
        var files = new Queue<byte[]>([own.RawData, [1]]);
        model.FilePicker = _ => Task.FromResult(new FilePickResult(new("plik", files.Dequeue(), null), null));
        secrets.Values["KsefCertificatePassword"] = "hasło";
        CompanyOperation(model, "LoadKsefCertificate").Command.Execute(null); await WaitIdle(model);
        Assert.Equal("hasło", api.KsefCertificates.Single().Password); Assert.Empty(secrets.Values);
        Assert.Equal("45", model.CompanyIntegrations.KsefInterval); Assert.True(model.CompanyIntegrations.IsKsefDirty);
        Assert.Equal(("kończy się ważność", SettingsTone.Attention), (CompanyItem(model, CompanySections.Ksef).State, CompanyItem(model, CompanySections.Ksef).Tone));
    }

    [Fact]
    public async Task SavingOneTaxYear_KeepsUnsavedEditsOfOthers()
    {
        var api = CompanyApi();
        using var model = await Open(api);
        await model.OpenDataPortSettings(); await model.OpenCompanySection(CompanySections.TaxForm);
        var tax = model.TaxSettings;
        tax.AddTaxYear(); var added = tax.TaxYears[0]; added.Notes = "niezapisany";
        var saved = tax.TaxYears.First(x => !x.IsNew); saved.Notes = "zapisywany";
        await tax.SaveTaxYear(saved);
        Assert.Contains(added, tax.TaxYears); Assert.DoesNotContain(saved, tax.TaxYears);
        Assert.True(tax.IsDirty); Assert.Single(tax.TaxYears, x => x.IsDirty);
        await tax.DeleteTaxYear(added);
        Assert.False(tax.IsDirty);
    }

    private sealed partial class FakeApi
    {
        public Task<ServerTlsResponse> ServerCertificate() => Task.FromResult(new ServerTlsResponse(ServerTlsModeNames.InstallationCa, ["serwer.example"], [], null, "AAAAAAAAAAE=",
            new(true, false, "FIKC-YJNY-KOD1-2345", null, new(2036, 1, 1, 0, 0, 0, TimeSpan.Zero), null, new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), ["serwer.example"], null, null, null),
            new(true, ["https://0.0.0.0:7443"], ServerTlsModeNames.InstallationCa, "00", null, new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), null), [], []));
    }
}
