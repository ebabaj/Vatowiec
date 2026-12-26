using System.Net;
using System.Net.Http.Json;
using Vatowiec.Core.Domain;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    [Fact]
    public async Task FailedSave_PreservesDraftAndStableIdForSafeRetry()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"], SaveError = new HttpRequestException() };
        using var model = await Open(api);
        model.NewContractorManually();
        model.Card!.Editor!.Code = "RETRY";
        model.Card!.Editor.Name = "Fikcyjna pozycja";
        var id = model.Card!.Editor.OperationId;
        await model.Card!.SaveContractor();
        Assert.True(model.IsEditing);
        Assert.Equal(id, model.Card!.Editor.OperationId);
        Assert.Equal("RETRY", model.Card!.Editor.Code);
        api.SaveError = null;
        await model.Card!.SaveContractor();
        Assert.Equal(new[] { id, id }, api.Writes.Select(x => x.OperationId!.Value));
        // ADR-059: po zapisie karta zostaje otwarta z zapisanymi danymi; Esc zamyka.
        Assert.True(model.IsEditing); Assert.False(model.HasUnsavedChanges);
        model.CancelEditor(); Assert.False(model.IsEditing);
    }

    [Fact]
    public async Task Editor_ValidatesBeforeSendingAndClearsAfterSaved()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await Open(api);
        model.NewContractorManually();
        Assert.True(model.IsEditing);
        await model.Card!.SaveContractor();
        Assert.Empty(api.Writes);
        Assert.Contains("Nazwa", model.Message); Assert.DoesNotContain("Kod", model.Message);
        model.Card!.Editor!.Code = "FICTIONAL";
        model.Card!.Editor.Name = "Fikcyjny kontrahent";
        Assert.Empty(model.Card!.Editor.TaxId);
        model.Card!.Editor.IsActive = false;
        await model.Card!.SaveContractor();
        Assert.True(model.IsEditing); Assert.False(model.HasUnsavedChanges);
        Assert.False(Assert.Single(api.Writes).IsActive);
        Assert.Contains("Zapisano", model.Message);
    }

    [Fact]
    public async Task ReadOnlyUser_CannotOpenEditorOrSendWrite()
    {
        using var model = await Open(new FakeApi());
        Assert.False(model.CanEditContractors);
        model.NewContractorManually();
        Assert.False(model.IsEditing);
        Assert.Null(model.Card); // bez otwartej karty nie ma czego zapisać
    }

    [Fact]
    public async Task Conflict_PreservesLocalFieldsAndRequiresExplicitDecisionBeforeRetry()
    {
        var current = new ContractorResponse(1, A, "DEMO", "Zmiana na serwerze", "DE", "TEST", false, "AAAAAAAAAAI=");
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await Open(api);
        model.SelectedContractor = current;
        await model.EditContractor();
        model.Card!.Editor!.Name = "Moja zmiana";
        var originalVersion = model.Card!.Editor.RowVersion;
        api.SaveError = new ApiException(409, "Konflikt") { Code = "contractor_conflict", Current = current };
        await model.Card!.SaveContractor();
        Assert.True(model.Card!.HasConflict);
        Assert.False(model.Card!.CanSaveContractor);
        Assert.Equal("Moja zmiana", model.Card!.Editor.Name);
        Assert.Equal(originalVersion, model.Card!.Editor.RowVersion);
        await model.Card!.SaveContractor();
        Assert.Single(api.Writes);
        model.Card!.ResolveConflict(true);
        Assert.Equal(current.RowVersion, model.Card!.Editor.RowVersion);
        Assert.Equal("Moja zmiana", model.Card!.Editor.Name);
        Assert.Single(api.Writes); // Rozstrzygnięcie nie wykonuje automatycznego zapisu.
        api.SaveError = null;
        await model.Card!.SaveContractor();
        Assert.Equal(2, api.Writes.Count);
        Assert.True(model.IsEditing); Assert.False(model.Card!.HasConflict); Assert.False(model.HasUnsavedChanges);
    }

    [Fact]
    public async Task Conflict_ReloadServerVersionDiscardsLocalFields()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await Open(api);
        var row = new ContractorResponse(1, A, "NEW", "Aktualne dane", "DE", IsActive: false, RowVersion: "AAAAAAAAAAI=");
        model.SelectedContractor = row;
        await model.EditContractor();
        api.SaveError = new ApiException(409, "Konflikt") { Code = "contractor_conflict", Current = row };
        await model.Card!.SaveContractor();
        model.Card!.ResolveConflict(false);
        Assert.Equal(row.Name, model.Card!.Editor!.Name);
        Assert.False(model.Card!.Editor.IsActive);
        Assert.Equal(row.RowVersion, model.Card!.Editor.RowVersion);
        Assert.False(model.Card!.HasConflict);
    }

    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task WritePermissionOrSessionRevoked_RemovesEditorAndSensitiveData(int status)
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await Open(api);
        model.NewContractorManually();
        model.Card!.Editor!.Code = "TEST";
        model.Card!.Editor.Name = "Fikcyjna nazwa";
        api.SaveError = new ApiException(status, "Odmowa");
        await model.Card!.SaveContractor();
        Assert.False(model.IsEditing);
        Assert.Empty(model.Contractors);
        Assert.Equal(status == 401, model.IsLogin);
    }

    [Fact]
    public async Task Search_LoadsChunksOnScroll_KeepsSelection_AndFilterChangeRestartsFromTop()
    {
        var api = new FakeApi
        {
            Pending = Task.FromResult(Rows(1))
        };
        static ContractorResponse[] Rows(int first) => [.. Enumerable.Range(first, 101).Select(i => new ContractorResponse(i, A, $"T{i}", "Fikcyjny", "PL"))];
        using var model = await Open(api);
        model.SearchText = "demo & test";
        model.FilterCountry = "PL";
        model.ShowInactiveContractors = true;
        await model.LoadContractors();
        Assert.Equal(100, model.Contractors.Count);
        Assert.True(model.HasMoreContractors);
        Assert.Equal(("demo & test", null, null, 0, 101), api.LastQuery);
        var selected = model.Contractors[3]; model.SelectedContractor = selected;
        api.Pending = Task.FromResult(Rows(100));
        await model.LoadMoreContractors();
        Assert.Equal(99, api.LastQuery.Offset); // od ostatniego wczytanego wiersza (TableChunks)
        Assert.Equal(Enumerable.Range(1, 199), model.Contractors.Select(x => x.Id)); Assert.Same(selected, model.SelectedContractor);
        model.SearchText = "nowe";
        Assert.Equal(0, api.LastQuery.Offset); // Zmiana filtra wczytuje listę od początku.
        Assert.Equal(100, model.Contractors.Count); Assert.Null(model.SelectedContractor);
    }

    [Fact]
    public async Task SaveTransport_PostAndPutUseFreshCsrfAndPreserveVersion()
    {
        var calls = 0;
        using var client = new VatowiecApiClient(new HttpClient(new Handler(async request =>
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/csrf", StringComparison.Ordinal))
                return Json(new CsrfResponse($"token-{++calls}", "X-CSRF-TOKEN"));
            Assert.Equal($"token-{calls}", request.Headers.GetValues("X-CSRF-TOKEN").Single());
            var value = (await request.Content!.ReadFromJsonAsync<ContractorWriteRequest>())!;
            Assert.Equal(calls == 1 ? HttpMethod.Post : HttpMethod.Put, request.Method);
            Assert.Equal(calls == 1 ? null : "AAAAAAAAAAE=", value.RowVersion);
            return Json(new ContractorResponse(value.Id, A, value.Code, value.Name, value.CountryCode, RowVersion: "AAAAAAAAAAE="));
        }))
        { BaseAddress = new Uri("https://localhost") });
        var request = new ContractorWriteRequest(0, "TEST", "Fikcyjny", "PL", true, OperationId: Guid.NewGuid());
        await client.SaveContractor(A, request, true);
        await client.SaveContractor(A, request with { Id = 1, RowVersion = "AAAAAAAAAAE=", OperationId = null }, false);
        Assert.Equal(2, calls);
    }

    [Fact]
    public void DomainUpdate_ValidatesAllFieldsBeforeChangingState()
    {
        var row = new Contractor("OLD", "Fikcyjny", "PL", "TEST");
        Assert.Throws<ArgumentException>(() => row.Update("NEW", "Zmieniony", "P1", false));
        Assert.Equal("OLD", row.Code);
        Assert.True(row.IsActive);
        row.Update(" new ", " Zmieniony ", "de", false);
        Assert.Equal("NEW", row.Code);
        Assert.Equal("TEST", row.TaxId);
        Assert.Equal("DE", row.CountryCode);
        Assert.False(row.IsActive);
    }
}
