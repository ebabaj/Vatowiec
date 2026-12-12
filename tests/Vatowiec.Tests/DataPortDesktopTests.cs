using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public async Task DataPort_InEditFillsDraftAndAddressIsSavedWithMainData()
    {
        // ADR-059: dane z rejestru (DataPort = dane GUS) od razu w szkicu; nowy adres zapisuje się razem z danymi głównymi.
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "VerifyRegistries"],
            VerificationResult = VerificationFixture("DataPort", "DataPort") with
            { Data = new(Name: "Fikcyjna nazwa DataPort", Street: "Testowa", City: "Miasto testowe", CountryCode: "PL") }
        };
        using var model = await Open(api); model.SelectedContractor = new(1, A, "TEST", "Fikcyjny", "PL"); await model.EditContractor();
        await model.Card!.VerifyRegistry("DataPort");
        Assert.Contains("DataPort (dane GUS)", model.Card!.VerificationSummary); Assert.Empty(api.Writes); Assert.Empty(api.DetailWrites);
        Assert.Equal("Fikcyjna nazwa DataPort", model.Card!.Editor!.Name);
        Assert.Equal("Testowa", model.Card!.DetailEditor!.Street); Assert.Equal("Miasto testowe", model.Card!.DetailEditor.City);
        Assert.True(model.Card!.HasRegistryAddressNote); Assert.Contains("Testowa", model.Card!.RegistryAddressNote);
        Assert.True(model.Card!.CanSaveContractor);
        await model.Card!.SaveContractor();
        Assert.Single(api.Writes); Assert.Equal("Testowa", Assert.Single(api.DetailWrites).Data.Street);
        Assert.True(model.IsEditing); Assert.False(model.Card!.HasRegistryAddressNote);
    }
    [Fact]
    public async Task DataPortSettings_SaveRotateConfirmDeleteAndClearOnCompanyChange()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ManageCompanyIntegrations"] };
        using var model = await Open(api); await model.OpenDataPortSettings();
        Assert.True(model.IsDataPortSettings); Assert.False(model.IsBrowsingWorkspace); Assert.True(model.CompanyIntegrations!.CanManageCompanyIntegrations);
        Assert.Equal("Nie skonfigurowano", model.CompanyIntegrations!.DataPortStatus);
        await model.CompanyIntegrations!.SaveDataPortKey("fake-" + Guid.NewGuid().ToString("N")); Assert.Equal("Skonfigurowano", model.CompanyIntegrations!.DataPortStatus);
        await model.CompanyIntegrations!.SaveDataPortKey("fake-" + Guid.NewGuid().ToString("N")); Assert.Equal(2, api.KeySaves);
        await model.CompanyIntegrations!.DeleteDataPortKey(); Assert.Equal(0, api.KeyDeletes);
        model.CompanyIntegrations!.RequestDataPortDelete(); Assert.True(model.CompanyIntegrations!.ConfirmDataPortDelete);
        model.CompanyIntegrations!.CancelDataPortDelete(); Assert.False(model.CompanyIntegrations!.ConfirmDataPortDelete);
        model.CompanyIntegrations!.RequestDataPortDelete(); await model.CompanyIntegrations!.DeleteDataPortKey(); Assert.Equal(1, api.KeyDeletes); Assert.Equal("Nie skonfigurowano", model.CompanyIntegrations!.DataPortStatus);
        await model.ChangeCompany(); Assert.False(model.IsDataPortSettings); Assert.Null(model.CompanyIntegrations);
    }
    [Fact]
    public async Task DataPortSettings_ReadOnlyUserCannotSaveOrDelete_AndSessionExpiryClearsState()
    {
        var api = new FakeApi { Permissions = ["ViewProfile"] };
        using var model = await Open(api); await model.OpenDataPortSettings(); Assert.False(model.CompanyIntegrations!.CanManageCompanyIntegrations);
        await model.CompanyIntegrations!.SaveDataPortKey("fake-key"); model.CompanyIntegrations!.RequestDataPortDelete(); await model.CompanyIntegrations!.DeleteDataPortKey();
        Assert.Equal(0, api.KeySaves); Assert.Equal(0, api.KeyDeletes); Assert.False(model.CompanyIntegrations!.ConfirmDataPortDelete);
        await model.Logout(); Assert.False(model.IsDataPortSettings); Assert.Null(model.CompanyIntegrations);
    }
}
