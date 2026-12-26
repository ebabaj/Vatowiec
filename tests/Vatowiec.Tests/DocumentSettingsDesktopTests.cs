using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-079 §13 (uwagi właściciela 2026-12-13): precyzja ilości i ceny z ustawień firmy — tylko wyświetlanie, co najmniej
// tyle cyfr, dłuższa wartość w całości (bez zaokrąglania); ukrywane pola nagłówka; ID zaznaczonego rekordu na pasku stanu.
public sealed class DocumentSettingsDesktopTests
{
    [Fact]
    public void DisplaySettings_PadToChosenDecimalsButNeverRound()
    {
        var settings = new DocumentDisplaySettings(3, 4, new HashSet<string> { "DueDate" });
        Assert.Equal("1,500", settings.Quantity(1.5m));
        Assert.Equal("1,234567", settings.Quantity(1.234567m));
        Assert.Equal("10,1234", settings.Price(10.1234m));
        Assert.Equal("10,12345678", settings.Price(10.12345678m));
        Assert.Equal("", settings.Price(null));
        Assert.Equal("1234,000", settings.Quantity(1234m));
        Assert.False(settings.Shows("DueDate"));
        Assert.True(settings.Shows("Number"));
        Assert.Equal("#,##0.000###", settings.QuantityFormat);
        Assert.Equal("2,00", DocumentDisplaySettings.Default.Quantity(2m));
        var zero = new DocumentDisplaySettings(0, 0, new HashSet<string>());
        Assert.Equal("3", zero.Quantity(3m));
        Assert.Equal("3,25", zero.Quantity(3.25m));
    }

    // ADR-092 §11.24: domyślna stawka przy zakupie — na liście tylko czynne stawki, zapis niesie wybór.
    [Fact]
    public async Task DefaultPurchaseRate_IsShownAndSaved()
    {
        var api = new SettingsApi();
        var settings = new CompanyDocumentSettingsViewModel(action => action(), _ => { }, () => true, () => false);
        await settings.Read(api, Guid.NewGuid());
        Assert.Equal(["23%", "8"], settings.VatRates.Select(x => x.Label));
        Assert.Equal(1, settings.DefaultPurchaseRate?.Id);
        settings.DefaultPurchaseRate = settings.VatRates[1];
        await settings.Save();
        Assert.Equal(2, api.Saved?.DefaultPurchaseVatRateId);
    }

    private sealed class SettingsApi : Vatowiec.Desktop.Services.IVatowiecApiClient
    {
        public CompanyDocumentSettingsRequest? Saved;
        public Task<CompanyDocumentSettingsResponse> DocumentSettings(Guid companyId) => Task.FromResult(new CompanyDocumentSettingsResponse(2, 2, [], "AAAAAAAAAAE=", true)
        { DefaultPurchaseVatRateId = Saved?.DefaultPurchaseVatRateId ?? 1, VatRates = [new(1, "23", 23, "23%", true), new(2, "8", 8, null, true), new(3, "22", 22, null, false)] });
        public Task<CompanyDocumentSettingsResponse> SaveDocumentSettings(Guid companyId, CompanyDocumentSettingsRequest value) { Saved = value; return DocumentSettings(companyId); }
        public Task<SessionResponse> Login(string userName, string password) => throw new NotSupportedException();
        public Task<CompanyResponse[]> Companies() => throw new NotSupportedException();
        public Task<CompanyProfileResponse> Profile(Guid companyId) => throw new NotSupportedException();
        public Task<ContractorResponse[]> Contractors(Guid companyId, string? search = null, string? country = null, bool? active = null, int offset = 0, int limit = 50) => throw new NotSupportedException();
        public Task<ContractorResponse> Contractor(Guid companyId, int id) => throw new NotSupportedException();
        public Task<ContractorResponse> SaveContractor(Guid companyId, ContractorWriteRequest value, bool isNew) => throw new NotSupportedException();
        public Task Logout() => Task.CompletedTask;
        public void Dispose() { }
    }

    [Fact]
    public void HeaderFields_AreKnownAndValidated()
    {
        Assert.All(DocumentHeaderFields.All, x => Assert.True(DocumentHeaderFields.IsKnown(x.Id)));
        Assert.False(DocumentHeaderFields.IsKnown("KsefNumber"));
        Assert.Equal(6, DocumentHeaderFields.MaxQuantityDecimals);
        Assert.Equal(8, DocumentHeaderFields.MaxPriceDecimals);
    }

    [Fact]
    public void RecordIdText_ShowsOwnIdAndDocumentId()
    {
        var item = new VatEntryTableItem(15, 7, "Sale", 1, "Sprzedaż", 202610, 1, null, "FS", "FS 1", null, null, null, null, null,
            "Regular", true, null, false, null, "AAAAAAAAAAE=", [], [], 0m);
        Assert.Equal("ID: 15 · ID dokumentu: 7", MainViewModel.RecordIdText(new VatEntryTableRowView(item)));
        Assert.Equal("ID: 5", MainViewModel.RecordIdText(new DocumentListItem(5, 1, "FS", "Sale", "FS 1", null, null, null, null, null, null, null, null, null, "AAAAAAAAAAE=")));
        Assert.Null(MainViewModel.RecordIdText(null));
        Assert.Null(MainViewModel.RecordIdText("tekst"));
    }
}
