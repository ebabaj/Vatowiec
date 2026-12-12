using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    private static VerificationResponse VerificationFixture(string source, string operation) => new(Guid.NewGuid(), A, 1, null,
        source, operation, "Mock", "3245174504", null, null, null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
        "Information", "Completed", null, "MOCK — dane fikcyjne", null, new(Name: "Fikcyjna nazwa z GUS"), "test-adapter", "test-rule", false);
    [Fact]
    public async Task NewVerification_SelectionCannotBeRevertedByItemsSourceBindingDuringRefresh()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "VerifyRegistries"], VerificationResult = VerificationFixture("VIES", "Vies") };
        using var model = await Open(api); model.SelectedContractor = new(1, A, "TEST", "Fikcyjny", "PL"); await model.EditContractor();
        await model.Card!.VerifyRegistry("Vies"); var previous = model.Card!.SelectedVerification;
        Assert.NotNull(previous);
        var card = model.Card!; card.PropertyChanged += (_, args) => { if (args.PropertyName == nameof(card.VerificationRows)) card.SelectedVerification = previous; };
        api.VerificationResult = VerificationFixture("MF", "MfTaxpayer");
        await model.Card!.VerifyRegistry("MfTaxpayer");
        Assert.Equal(api.VerificationResult.Id, model.Card!.SelectedVerification!.Id);
        Assert.Contains("MF/MfTaxpayer", model.Card!.VerificationSummary);
        await model.Card!.LoadVerifications();
        Assert.Equal(api.VerificationResult.Id, model.Card!.SelectedVerification!.Id);
    }
    [Fact]
    public async Task Gus_InEditFillsDraftAutomatically_InPreviewOnlyShowsResult()
    {
        // ADR-059: sprawdzić można zawsze; w edycji dane z rejestru od razu w szkicu (bez zapisu), w podglądzie tylko wynik.
        var api = new FakeApi
        {
            Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "VerifyRegistries"],
            VerificationResult = VerificationFixture("GUS", "Gus") with { Data = new(Name: "Fikcyjna nazwa z GUS", Regon: "123456785") }
        };
        using var model = await Open(api); model.SelectedContractor = new(1, A, "TEST", "Fikcyjny", "PL", RowVersion: "AAAAAAAAAAE=");
        await model.ShowContractor();
        Assert.True(model.IsContractorReadOnly); Assert.True(model.Card!.CanVerify);
        var original = model.Card!.Editor!.Name;
        await model.Card!.VerifyRegistry("Gus");
        Assert.Equal(original, model.Card!.Editor!.Name); Assert.True(model.Card!.IsVerificationsTab); Assert.False(model.HasUnsavedChanges);
        Assert.Null(api.VerifyRequests[^1].TaxId); // podgląd — numery zapisane
        Assert.Contains(model.Card!.VerificationFields, x => x.Label == "REGON" && x.Value == "123456785");
        model.CancelEditor();

        await model.EditContractor();
        model.Card!.Editor!.TaxId = "123-456-32-18"; // niezapisany numer — sprawdzany bez zapisu
        api.VerificationResult = api.VerificationResult! with { Id = Guid.NewGuid() };
        await model.Card!.VerifyRegistry("Gus");
        Assert.Equal("123-456-32-18", api.VerifyRequests[^1].TaxId); Assert.Equal("PL", api.VerifyRequests[^1].CountryCode);
        Assert.Equal("Fikcyjna nazwa z GUS", model.Card!.Editor.Name); Assert.Equal("123456785", model.Card!.Editor.Regon);
        Assert.True(model.Card!.IsMainTab); Assert.Empty(api.Writes); Assert.True(model.HasUnsavedChanges);
        Assert.Contains("Uzupełniono z GUS", model.Message);
    }
    [Fact]
    public async Task GusSeveralEntities_SuggestedCandidatePreselectedAndUserCanPickAnother()
    {
        // ADR-051: serwer zwraca kandydatów z oceną zgodności nazw i wskazaniem.
        var several = VerificationFixture("GUS", "Gus") with
        {
            Outcome = "Unknown",
            ServiceStatus = "Ambiguous",
            ErrorCode = "gus_multiple",
            Data = new(Candidates: [new("FIKCYJNY", "1", "P", "ul. Główna", "1", null, "00-001", "Siedziba", 100, true),
                new("FIKCYJNY", "2", "LP", "ul. Boczna", "2", null, "00-002", "Oddział", 100, false)])
        };
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors", "VerifyRegistries"], VerificationResult = several };
        using var model = await Open(api); model.SelectedContractor = new(1, A, "TEST", "Fikcyjny", "PL"); await model.EditContractor();
        await model.Card!.VerifyRegistry("Gus");
        Assert.True(model.Card!.HasGusCandidates); Assert.Equal("1", model.Card!.SelectedGusCandidate?.Regon); Assert.True(model.Card!.CanImportGus);
        model.Card!.SelectedGusCandidate = model.Card!.GusCandidates[1];
        Assert.Contains("ul. Boczna", model.Card!.GusComparison);
        model.Card!.UseGusCity = true; model.Card!.ApplyGusSelection();
        Assert.Equal("Oddział", model.Card!.DetailEditor!.City); Assert.Empty(api.Writes);
        model.Card!.SelectedGusCandidate = null;
        Assert.False(model.Card!.CanImportGus);
    }
}
