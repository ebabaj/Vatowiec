using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.20: pierwsze kroki firmy na pulpicie (dane fikcyjne, bez serwera).
public sealed class CompanyStartTests
{
    private static readonly CompanyTaxSettingsResponse NoTaxes = new(WorkspaceTestApi.A, null, null, null, null, null, "AAAAAAAAAAE=", true);
    private static readonly CompanyTaxSettingsResponse Ready = NoTaxes with
    { VatTaxOfficeCode = "1210", IncomeTaxOfficeCode = "1210", JpkVatForm = JpkVatForms.Monthly, TaxYears = [new(2026, 1, IncomeTaxForms.Scale, null, VatStatuses.Active, null, "")] };
    private sealed class SettingsApi : WorkspaceTestApi, IVatowiecApiClient
    {
        public Task<DataPortConfigurationResponse> DataPortConfiguration(Guid companyId) => Task.FromResult(new DataPortConfigurationResponse(companyId, false, null));
    }
    private static WorkspaceTestApi Api(CompanyTaxSettingsResponse? taxes, int? documents, bool own = true) => new SettingsApi
    {
        AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
        TaxSettingsData = taxes,
        DocumentCount = documents is { } count ? new(count, count) : null,
        OwnCompanyView = own ? null : new(0, "Firma fikcyjna", null, null)
    };
    private static async Task<CompanyStartViewModel> Read(WorkspaceTestApi api, CompanyStartNavigation? open = null, DateOnly? today = null)
    {
        Func<Task> none = () => Task.CompletedTask;
        var start = new CompanyStartViewModel(api, WorkspaceTestApi.A, true, open ?? new()
        { OwnCompany = none, TaxOffices = none, TaxForm = none, Integrations = none, AddDocument = none, Ksef = none, JpkImport = none, FakturaXl = none, LegacyImport = none }, () => today ?? new(2026, 12, 25));
        await start.Load();
        return start;
    }
    private static CompanyStartStep Step(CompanyStartViewModel start, string id) => start.Steps.Single(x => x.Id == id);
    private static string[] Buttons(CompanyStartStep step) => [.. step.Actions.Select(x => x.Id)];

    [Fact]
    public async Task EmptyCompany_ShowsWholeWay()
    {
        var start = await Read(Api(NoTaxes, 0, own: false));
        Assert.True(start.IsVisible);
        Assert.Equal("Od czego zacząć", start.Title);
        Assert.Equal(["Firm", "IncomeTax", "Vat", "Documents"], start.Steps.Select(x => x.Id));
        Assert.All(start.Steps, x => Assert.True(x.IsPending));
        Assert.Contains("NIP, adresu rejestrowego", Step(start, "Firm").Text);
        Assert.Equal(["StartTaxForm", "StartIncomeTaxOffice"], Buttons(Step(start, "IncomeTax")));
        Assert.Equal(["StartAddDocument", "StartKsef", "StartJpkImport", "StartFakturaXl", "StartLegacyImport"], Buttons(Step(start, "Documents")));
        Assert.Equal("StartOwnCompany", Assert.Single(start.Steps.SelectMany(x => x.Actions), x => x.IsPrimary).Id);
    }

    [Fact]
    public async Task DoneSteps_StayTickedUntilFirstDocument_ThenListDisappears()
    {
        var start = await Read(Api(Ready, 0));
        Assert.Equal([true, true, true, false], start.Steps.Select(x => x.Done));
        Assert.Empty(Step(start, "Vat").Actions);
        Assert.False((await Read(Api(Ready, 3))).IsVisible);
    }

    [Fact]
    public async Task WorkingCompany_SeesOnlyWhatIsMissing()
    {
        var start = await Read(Api(Ready with { JpkVatForm = null }, 3));
        Assert.Equal(["Vat"], start.Steps.Select(x => x.Id));
        Assert.Equal("Do uzupełnienia w tej firmie", start.Title);
    }

    [Fact]
    public async Task ExemptCompany_NeedsNoVatSettings()
    {
        var start = await Read(Api(NoTaxes with { IncomeTaxOfficeCode = "1210", TaxYears = [new(2026, 1, IncomeTaxForms.LumpSum, null, VatStatuses.Exempt, null, "")] }, 0));
        Assert.True(Step(start, "Vat").Done); Assert.True(Step(start, "IncomeTax").Done);
        // Forma od przyszłego miesiąca jeszcze nie obowiązuje.
        start = await Read(Api(Ready with { TaxYears = [new(2027, 1, IncomeTaxForms.Scale, null, null, null, "")] }, 0));
        Assert.False(Step(start, "IncomeTax").Done);
    }

    [Fact]
    public async Task UnreadData_IsNotReportedAsMissing()
    {
        var start = await Read(Api(null, null));
        Assert.Equal(["Firm"], start.Steps.Select(x => x.Id)); // dane firmy są, reszty nie odczytano
        Assert.False(start.IsVisible);
    }

    [Fact]
    public async Task WithoutRights_ButtonsAreHidden_AndTextSaysWho()
    {
        var start = await Read(Api(NoTaxes with { CanEdit = false }, 0, own: false), new() { TaxOffices = () => Task.CompletedTask });
        Assert.Empty(Step(start, "Firm").Actions); Assert.Empty(Step(start, "Documents").Actions);
        Assert.Contains("administrator instalacji", Step(start, "Vat").Text);
    }

    [Fact]
    public async Task Dashboard_LeadsToScreens_AndRefreshesOnReturn()
    {
        var api = Api(NoTaxes, 0, own: false); api.DocumentList = []; api.KeepNewDocuments = true;
        var model = new MainViewModel(_ => api) { UserName = "fixture" };
        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0];
        Assert.Null(model.CompanyStart);
        await model.OpenCompany();
        Assert.True(model.CompanyStart!.IsVisible);
        await Step(model.CompanyStart, "Vat").Actions[0].Run();
        Assert.True(model.IsDataPortSettings); Assert.Equal(CompanySections.TaxOffices, model.CompanySection);
        api.TaxSettingsData = Ready;
        model.CloseDataPortSettings();
        Assert.True(model.IsDashboard);
        Assert.True(Step(model.CompanyStart!, "Vat").Done);
        await Step(model.CompanyStart!, "Documents").Actions[0].Run();
        Assert.Single(api.SavedDocuments);
        Assert.False(model.IsDashboard);
    }
}
