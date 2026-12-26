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
        Assert.Equal("Fikcyjna Alfa sp. z o.o.", model.Card!.Editor!.Name);
        Assert.Equal("123456785", model.Card!.Editor.Regon);
        Assert.Equal("Testowo", model.Card!.DetailEditor?.City);
        Assert.Contains("spoza kartoteki", model.Message);
        Assert.Contains("Nadaj kod", model.Message);
    }

    [Fact]
    public async Task NewContractor_KnownNip_OpensExistingAndFillsDraftWithoutSaving()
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
        Assert.True(model.IsEditing); Assert.Equal(7, model.Card!.Editor!.Id);
        // ADR-059: karta w edycji — dane z GUS od razu w szkicu, zapis należy do użytkownika.
        Assert.Equal("Fikcyjna Alfa sp. z o.o.", model.Card!.Editor.Name); Assert.True(model.HasUnsavedChanges);
        Assert.Contains("poza kartoteką", model.Message);
        Assert.Contains("Uzupełniono z GUS", model.Message);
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
        model.Card!.Editor!.Name = "Osoba prywatna (fikcyjna)";
        await model.Card!.SaveContractor();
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

// ADR-061: „Zapisz w kartotece…” przy stronie dokumentu otwiera kartę kontrahenta w miejscu dokumentu —
// edycja z wymaganym kodem; zamknięcie karty wraca do tego samego (niezapisanego) dokumentu.
public sealed class DocumentPartyRegisterTests
{
    [Fact]
    public async Task SaveToRegister_OpensCardWithRequiredCodeAndReturnsToSameDocument()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], ContractorCode = null };
        api.ContractorSave = value => new ContractorResponse(5, WorkspaceTestApi.A, value.Code, value.Name, "PL", RowVersion: "AAAAAAAAAAI=");
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = Assert.IsType<DocumentsViewModel>(model.Documents);
        screen.Selected = screen.Rows[0]; await screen.Open();
        var document = Assert.IsType<DocumentEditor>(screen.Editor);
        document.Description = "niezapisana zmiana";
        document.Parties.Add(new PartyRow(document.Choices) { Role = document.Choices.PartyRoles[1], Contractor = new Choice(5, "Dane fikcyjne") });
        await document.RefreshPartyBoxes(false);
        Assert.Equal((5, "Dane fikcyjne", true), (document.Buyer.ContractorId, document.Buyer.Name, document.Buyer.IsOutside));
        Assert.Contains("NIP 1234563218", document.Buyer.Identifiers);
        Assert.Contains(api.PartyViewRequests, x => x.ContractorIds.SequenceEqual([5]));
        Assert.False(document.Seller.HasContractor);

        await screen.OpenContractorCard(5, true);
        Assert.True(model.IsEditing); Assert.False(model.IsContractorReadOnly); Assert.True(model.Card!.IsCodeRequired);
        Assert.False(model.IsDocumentsScreen); Assert.True(model.IsCardFromDocument);
        Assert.Contains(model.WorkspaceOperations, x => x.Label == "Wróć do dokumentu (Esc)");

        // Bez kodu zapis jest wstrzymany — kontrahent nie trafiłby do kartoteki.
        await model.Card!.SaveContractor();
        Assert.Equal(0, api.Writes); Assert.False(string.IsNullOrEmpty(model.Card!.Editor!.CodeError));

        model.Card!.Editor.Code = "ALFA";
        await model.Card!.SaveContractor();
        Assert.Equal(1, api.Writes); Assert.False(model.Card!.IsCodeRequired); Assert.True(model.IsEditing);
        Assert.Contains("z kodem ALFA", model.Message);

        // Niezapisany dokument nie blokuje powrotu; wracamy do tego samego dokumentu z odświeżonym okienkiem.
        api.ContractorCode = "ALFA";
        model.CancelEditor();
        Assert.False(model.DiscardPrompt); Assert.False(model.IsEditing); Assert.True(model.IsDocumentsScreen);
        Assert.Same(document, screen.Editor); Assert.Equal("niezapisana zmiana", document.Description);
        for (var i = 0; i < 50 && document.Buyer.IsOutside; i++) await Task.Delay(10);
        Assert.Equal("W kartotece: ALFA", document.Buyer.RegisterState);
    }

    [Fact]
    public async Task ContractorCard_FromDocumentInPreview_DoesNotRequireCode()
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments"] };
        var model = await TableViewTests.Open(api);
        await model.OpenDocuments();
        var screen = Assert.IsType<DocumentsViewModel>(model.Documents);
        await screen.OpenContractorCard(5, false);
        Assert.True(model.IsContractorReadOnly); Assert.False(model.Card!.IsCodeRequired); Assert.True(model.IsCardFromDocument);
        // Lista kartoteki czyści zaznaczenie kontrahenta, którego nie pokazuje; „Edytuj” dotyczy otwartej karty.
        model.SelectedContractor = null;
        await model.StartContractorEdit();
        Assert.False(model.IsContractorReadOnly); Assert.Equal(5, model.Card!.Editor!.Id); Assert.True(model.IsCardFromDocument);
        model.CancelEditor();
        Assert.True(model.IsDocumentsScreen); Assert.Contains("Wrócono do dokumentu", model.Message);
    }
}
