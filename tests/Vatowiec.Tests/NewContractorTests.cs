using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-058: „Nowy” od NIP — baza firmy (także spoza kartoteki), potem GUS/VIES; kod tylko od użytkownika.
public sealed partial class DesktopTests
{
    private const string FictionalNip = "1234563218"; // Fikcyjny NIP z poprawną sumą kontrolną.

    private static VerificationResponse GusFixture(int contractorId) => new(Guid.NewGuid(), A, contractorId, null,
        "GUS", "Gus", "Mock", FictionalNip, null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
        "Information", "Completed", null, "MOCK — dane fikcyjne", null,
        new(Name: "Fikcyjna Alfa sp. z o.o.", Regon: "123456785", Street: "Fikcyjna", BuildingNo: "1", PostalCode: "00-001", City: "Testowo", CountryCode: "PL"),
        "test-adapter", "test-rule", false);

    [Theory]
    [InlineData("123-456-32-18", "PL", FictionalNip, null)]
    [InlineData("PL 1234563218", "PL", FictionalNip, null)]
    [InlineData("de123456789", "DE", null, "DE123456789")]
    [InlineData("EL123456789", "GR", null, "EL123456789")]
    public void NewContractorNumber_RecognizesNipAndEuVat(string text, string country, string? taxId, string? vatEuId) =>
        Assert.Equal((country, taxId, vatEuId), MainViewModel.ParseNewContractorNumber(text));

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("PL12345")]
    public void NewContractorNumber_RejectsIncompleteNumbers(string text) => Assert.Null(MainViewModel.ParseNewContractorNumber(text));

    [Fact]
    public async Task NewContractor_UnknownNip_CreatesRecordOutsideRegisterAndFillsDraftFromGus()
    {
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "VerifyRegistries"],
            VerificationResult = GusFixture(501),
            ContractorRow = (company, _) => new(501, company, null, $"Kontrahent {FictionalNip}", "PL", FictionalNip, RowVersion: "AAAAAAAAAAI="),
            SearchOverride = _ => []
        };
        using var model = await Open(api);
        model.NewContractor();
        Assert.True(model.IsNewContractorStart); Assert.False(model.IsEditing);
        model.NewContractorNumber = "123-456-32-18";
        await model.StartNewContractor();

        // Najpierw baza firmy — wszyscy kontrahenci, także spoza kartoteki (NIP, potem VAT UE z PL).
        Assert.Equal(2, api.Searches.Count);
        Assert.All(api.Searches, x => Assert.True(x.IncludeOutside));
        Assert.Equal(new[] { "TaxId", "VatEuId" }, api.Searches.Select(x => x.Filters!.Single().Column));
        Assert.Equal(new[] { FictionalNip, "PL" + FictionalNip }, api.Searches.Select(x => x.Filters!.Single().Values!.Single()));
        // Nieznany — rekord bez kodu (poza kartoteką), dane z GUS w szkicu.
        var write = Assert.Single(api.Writes);
        Assert.Null(write.Code); Assert.Equal(FictionalNip, write.TaxId); Assert.Equal("PL", write.CountryCode);
        Assert.True(model.IsEditing); Assert.False(model.IsNewContractorStart);
        Assert.Equal("Fikcyjna Alfa sp. z o.o.", model.Editor!.Name);
        Assert.Equal("123456785", model.Editor.Regon);
        Assert.Equal("Testowo", model.DetailEditor?.City);
        Assert.Contains("spoza kartoteki", model.Message);
        Assert.Contains("Nadaj kod", model.Message);
    }

    [Fact]
    public async Task NewContractor_KnownNip_OpensExistingAndOnlyProposesRegistryChanges()
    {
        var known = new ContractorResponse(7, A, null, "Nazwa z importu", "PL", FictionalNip, RowVersion: "AAAAAAAAAAE=");
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "VerifyRegistries"],
            VerificationResult = GusFixture(7),
            ContractorRow = (_, _) => known,
            SearchOverride = x => x.Filters![0].Column == "TaxId" ? [known] : []
        };
        using var model = await Open(api);
        model.NewContractor(); model.NewContractorNumber = FictionalNip;
        await model.StartNewContractor();

        Assert.Empty(api.Writes);
        Assert.True(model.IsEditing); Assert.Equal(7, model.Editor!.Id);
        // Znany kontrahent: dane z GUS tylko do porównania, przenosi użytkownik.
        Assert.Equal("Nazwa z importu", model.Editor.Name);
        Assert.Null(model.DetailEditor);
        Assert.True(model.CanImportGus);
        Assert.Contains("poza kartoteką", model.Message);
        Assert.Contains("wybierz zmiany", model.Message);
    }

    [Fact]
    public async Task NewContractor_WithoutNipOpensManualFormAndCodeIsOptional()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await Open(api);
        model.NewContractor(); model.CancelNewContractor(); Assert.False(model.IsNewContractorStart);
        model.NewContractor(); model.NewContractorNumber = "abc";
        await model.StartNewContractor();
        Assert.Contains("Wpisz NIP", model.Message); Assert.Empty(api.Searches);
        model.NewContractorManually();
        Assert.True(model.IsEditing);
        model.Editor!.Name = "Osoba prywatna (fikcyjna)";
        await model.SaveContractor();
        Assert.True(string.IsNullOrEmpty(Assert.Single(api.Writes).Code));
        Assert.Contains("nie w kartotece", model.Message);
    }

    private sealed partial class FakeApi
    {
        public Func<Guid, int, ContractorResponse>? ContractorRow { get; set; }
        public Func<ContractorSearchRequest, ContractorResponse[]>? SearchOverride { get; set; }
        public List<ContractorSearchRequest> Searches { get; } = [];
        public Task<ContractorResponse[]> SearchContractors(Guid companyId, ContractorSearchRequest value, CancellationToken ct)
        {
            if (SearchOverride is null || !value.IncludeOutside) return Contractors(companyId, value.Query, value.Country, value.Active, value.Offset, value.Limit).WaitAsync(ct);
            Searches.Add(value);
            return Task.FromResult(SearchOverride(value));
        }
    }
}

// ADR-058: „Zapisz w kartotece” przy stronie dokumentu — nadanie kodu jednym zapisem pola.
public sealed class DocumentPartyRegisterTests
{
    [Fact]
    public async Task SaveToRegister_GivesCodeOnlyToContractorOutsideRegister()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], ContractorCode = null };
        api.FieldWrite = value => new(new ContractorResponse(5, WorkspaceTestApi.A, value.Value, "Dane fikcyjne", "PL", RowVersion: "AAAAAAAAAAI="));
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = Assert.IsType<DocumentsViewModel>(model.Documents);
        Assert.True(screen.CanSaveToRegister);
        var row = new PartyRow(null!) { Contractor = new Choice(5, "Dane fikcyjne"), IsRegisterOpen = true };

        await screen.SaveToRegister(row);
        Assert.Empty(api.FieldWrites); Assert.Contains("Wpisz kod", model.Message);

        row.RegisterCode = " alfa ";
        await screen.SaveToRegister(row);
        var write = Assert.Single(api.FieldWrites);
        Assert.Equal(("Code", "alfa", (string?)null, "AAAAAAAAAAE="), (write.Field, write.Value, write.Seen, write.RowVersion));
        Assert.False(row.IsRegisterOpen); Assert.Equal("", row.RegisterCode);
        Assert.Contains("Zapisano kontrahenta w kartotece", model.Message);

        // Kontrahent już w kartotece — bez zapisu.
        api.ContractorCode = "FIXTURE"; row.IsRegisterOpen = true; row.RegisterCode = "INNY";
        await screen.SaveToRegister(row);
        Assert.Single(api.FieldWrites); Assert.Contains("już w kartotece z kodem FIXTURE", model.Message);
    }
}
