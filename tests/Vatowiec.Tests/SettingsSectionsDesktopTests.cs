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

    private sealed partial class FakeApi
    {
        public Task<ServerTlsResponse> ServerCertificate() => Task.FromResult(new ServerTlsResponse(ServerTlsModeNames.InstallationCa, ["serwer.example"], [], null, "AAAAAAAAAAE=",
            new(true, false, "FIKC-YJNY-KOD1-2345", null, new(2036, 1, 1, 0, 0, 0, TimeSpan.Zero), null, new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), ["serwer.example"], null, null, null),
            new(true, ["https://0.0.0.0:7443"], ServerTlsModeNames.InstallationCa, "00", null, new(2027, 1, 1, 0, 0, 0, TimeSpan.Zero), null), [], []));
    }
}
