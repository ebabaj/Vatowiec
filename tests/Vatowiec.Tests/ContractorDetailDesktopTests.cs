using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed partial class DesktopTests
{
    private static async Task<Vatowiec.Desktop.ViewModels.MainViewModel> OpenDetailForm(FakeApi api)
    {
        var model = await Open(api);
        model.SelectedContractor = new ContractorResponse(1, A, "TEST", "Fikcyjny kontrahent", "PL");
        if (model.CanEditContractors) await model.EditContractor(); else await model.ShowContractor();
        model.Card!.SelectedTab = 2;
        return model;
    }
    [Fact]
    public async Task DirtyDetail_RequiresConfirmationAndCancelKeepsDraft()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await OpenDetailForm(api);
        model.Card!.NewDetail();
        model.Card!.DetailEditor!.Name = "Fikcyjny szkic";
        model.Card!.CancelDetail();
        Assert.True(model.DiscardPrompt);
        Assert.False(model.CanUseForm);
        Assert.Equal("Fikcyjny szkic", model.Card!.DetailEditor.Name);
        model.KeepEditing();
        Assert.False(model.DiscardPrompt);
        Assert.True(model.Card!.IsDetailEditing);
        model.Card!.SelectedTab = 3;
        Assert.True(model.DiscardPrompt);
        Assert.Equal(2, model.Card!.SelectedTab);
        model.ConfirmDiscard();
        Assert.Equal(3, model.Card!.SelectedTab);
        Assert.Null(model.Card!.DetailEditor);
        Assert.Empty(api.DetailWrites);
    }
    [Fact]
    public async Task SavingDetail_DoesNotDiscardUnsubmittedAddressTypeDraft()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await OpenDetailForm(api);
        model.Card!.NewAddressTypeName = "Fikcyjny nowy rodzaj";
        model.Card!.NewDetail();
        model.Card!.DetailEditor!.Name = "Fikcyjny kontakt";
        await model.Card!.SaveDetail();
        Assert.Equal("Fikcyjny nowy rodzaj", model.Card!.NewAddressTypeName);
        model.CancelEditor();
        Assert.True(model.DiscardPrompt);
        model.ConfirmDiscard();
        Assert.Null(model.Card); // szkic nowego rodzaju adresu znika razem z kartą
    }

    [Fact]
    public async Task DetailValidationAndUncertainResponse_PreserveStableOperationAndDraft()
    {
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] };
        using var model = await OpenDetailForm(api);
        model.Card!.NewDetail();
        await model.Card!.SaveDetail();
        Assert.NotEmpty(model.Card!.DetailEditor!.Errors["Name"]);
        Assert.Empty(api.DetailWrites);
        model.Card!.DetailEditor.Name = "Fikcyjny szkic";
        api.SaveError = new HttpRequestException();
        await model.Card!.SaveDetail();
        var operation = model.Card!.DetailEditor.OperationId;
        Assert.True(model.Card!.IsDetailEditing);
        api.SaveError = null;
        await model.Card!.SaveDetail();
        Assert.Equal(new[] { operation, operation }, api.DetailWrites.Select(x => x.OperationId!.Value));
        Assert.False(model.Card!.IsDetailEditing);
    }
    [Fact]
    public async Task DetailConflict_RequiresExplicitComparisonBeforeRetry()
    {
        var current = new DetailResponse(1, A, 1, "contacts", new() { Name = "Fikcyjny serwer" }, "AAAAAAAAAAI=");
        var api = new FakeApi { Permissions = ["ViewProfile", "ViewContractors", "EditContractors"], DetailData = [current] };
        using var model = await OpenDetailForm(api);
        model.Card!.SelectedDetail = current;
        await model.Card!.EditDetail();
        model.Card!.DetailEditor!.Name = "Fikcyjna moja zmiana";
        api.SaveError = new ApiException(409, "Konflikt") { Code = "detail_conflict", DetailCurrent = current };
        await model.Card!.SaveDetail();
        Assert.True(model.Card!.HasDetailConflict);
        Assert.Contains("Fikcyjny serwer", model.Card!.DetailServerSummary);
        Assert.Contains("Fikcyjna moja zmiana", model.Card!.DetailLocalSummary);
        await model.Card!.SaveDetail();
        Assert.Single(api.DetailWrites);
        model.Card!.ResolveDetailConflict(true);
        Assert.Equal(current.RowVersion, model.Card!.DetailEditor.RowVersion);
        Assert.Single(api.DetailWrites);
        api.SaveError = null;
        await model.Card!.SaveDetail();
        Assert.Equal(2, api.DetailWrites.Count);
    }
}
