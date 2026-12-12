using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Stabilizacja 3 (przegląd §4.1): Ustawienia firmy → Podatki wydzielone z MainViewModel. Model zachowuje się jak
// dotąd: odczyt z kontrolą firmy, edycja tylko z prawem, na otwartym ekranie i gdy okno nie jest zajęte, zapis
// z potwierdzeniem nieaktualnego urzędu, czyszczenie przy zamknięciu. Atrapa API, bez sieci.
public sealed class CompanyTaxSettingsDesktopTests
{
    private static readonly Guid Company = Guid.NewGuid();

    [Fact]
    public async Task ReadSaveAndInactiveOfficeConfirmationKeepPreviousBehaviour()
    {
        var api = new FakeApi();
        var (screenOpen, busy) = (true, false);
        var messages = new List<string>();
        var model = new CompanyTaxSettingsViewModel(action => action(), messages.Add, () => screenOpen, () => busy);
        var notified = new List<string?>();
        model.PropertyChanged += (_, e) => notified.Add(e.PropertyName);

        await model.Read(api, Company);
        Assert.True(model.HasSettings);
        Assert.True(model.CanEdit);
        Assert.Equal("1210", model.VatTaxOffice?.Code);
        Assert.Same(TaxOfficeResponse.None, model.IncomeTaxOffice);
        Assert.Equal(JpkVatForms.Monthly, model.JpkVatForm.Code);
        Assert.False(model.JpkMergeEntryParts);
        Assert.Equal("2025", Assert.Single(model.VatDeductionProportions).Year);

        // Wyszukiwanie bez polskich znaków; wybrana pozycja zawsze na liście.
        model.IncomeTaxOfficeSearch = "podgorze";
        Assert.Contains(model.IncomeTaxOfficeChoices, x => x.Code == "1210");
        Assert.Contains(nameof(CompanyTaxSettingsViewModel.IncomeTaxOfficeChoices), notified);

        busy = true; Assert.False(model.CanEdit);
        busy = false; screenOpen = false; Assert.False(model.HasSettings);
        screenOpen = true;

        model.IncomeTaxOffice = api.Offices[1];
        api.RejectInactive = true;
        await model.Save();
        Assert.True(model.ConfirmInactiveTaxOffice);
        Assert.Equal("Urząd nieaktualny.", messages[^1]);
        Assert.False(api.Saved[^1].AcceptWarning);

        api.RejectInactive = false;
        await model.Confirm();
        Assert.True(api.Saved[^1].AcceptWarning);
        Assert.Equal("1271", api.Saved[^1].IncomeTaxOfficeCode);
        Assert.False(model.ConfirmInactiveTaxOffice);
        Assert.Equal("Zapisano parametry podatkowe firmy.", messages[^1]);

        model.Reset();
        Assert.False(model.HasSettings);
        Assert.Empty(model.VatDeductionProportions);
        Assert.True(model.JpkMergeEntryParts);
    }

    [Fact]
    public async Task SettingsOfAnotherCompanyAreRejectedAndNoEditWithoutPermission()
    {
        var api = new FakeApi { OtherCompany = true };
        var model = new CompanyTaxSettingsViewModel(action => action(), _ => { }, () => true, () => false);
        var error = await Assert.ThrowsAsync<ApiException>(() => model.Read(api, Company));
        Assert.Equal(502, error.StatusCode);
        Assert.False(model.HasSettings);

        var readOnly = new CompanyTaxSettingsViewModel(action => action(), _ => { }, () => true, () => false);
        await readOnly.Read(new FakeApi { CanEdit = false }, Company);
        Assert.True(readOnly.HasSettings);
        Assert.False(readOnly.CanEdit);
        await readOnly.Save(); // bez prawa nic nie wysyła
        readOnly.AddVatDeductionProportionYear();
        Assert.Single(readOnly.VatDeductionProportions);
    }

    private sealed class FakeApi : IVatowiecApiClient
    {
        public readonly TaxOfficeResponse[] Offices = [new("1210", "URZĄD SKARBOWY KRAKÓW-PODGÓRZE", true), new("1271", "URZĄD SKARBOWY PRZYKŁADOWY", false)];
        public readonly List<CompanyTaxSettingsRequest> Saved = [];
        public bool RejectInactive, OtherCompany, CanEdit = true;

        public Task<TaxOfficeResponse[]> TaxOffices() => Task.FromResult(Offices);
        public Task<CompanyTaxSettingsResponse> TaxSettings(Guid companyId) => Task.FromResult(Response(OtherCompany ? Guid.NewGuid() : companyId, null));
        public Task<CompanyTaxSettingsResponse> SaveTaxSettings(Guid companyId, CompanyTaxSettingsRequest value)
        {
            Saved.Add(value);
            if (RejectInactive && !value.AcceptWarning) throw new ApiException(409, "Urząd nieaktualny.") { Code = "tax_office_inactive" };
            return Task.FromResult(Response(companyId, value.IncomeTaxOfficeCode));
        }

        private CompanyTaxSettingsResponse Response(Guid companyId, string? income) =>
            new(companyId, "1210", "URZĄD SKARBOWY KRAKÓW-PODGÓRZE", income, null, JpkVatForms.Monthly, "AAAAAAAAAAE=", CanEdit)
            {
                JpkMergeEntryParts = false,
                Proportions = [new VatDeductionProportionResponse(2025, 85m, 86m, null, "AAAAAAAAAAI=")]
            };

        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public void Dispose() { }
    }
}
