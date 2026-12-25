using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.21: z kartoteki i z karty kontrahenta do wszystkich jego dokumentów i z powrotem (dane fikcyjne).
public sealed class ContractorDocumentsDesktopTests
{
    static ContractorDocumentsDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static async Task<(MainViewModel Model, WorkspaceTestApi Api)> Open(params string[] permissions)
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = permissions.Length > 0 ? permissions : ["ViewDocuments", "EditDocuments"], KeepNewDocuments = true };
        var model = await TableViewTests.Open(api);
        await model.NavigateContractors();
        model.SelectedContractor = model.Contractors[0];
        return (model, api);
    }
    private static WorkspaceOperation? Operation(MainViewModel model) => model.WorkspaceOperations.SingleOrDefault(x => x.AutomationId == "ContractorDocuments");
    private static async Task Until(Func<bool> done) { for (var i = 0; i < 100 && !done(); i++) await Task.Delay(20); Assert.True(done()); }

    [Fact]
    public async Task List_ShowsAllDocumentsOfContractor_IgnoresOldFilters_AndReturnsToSameRow()
    {
        var (model, api) = await Open();
        using var _m = model;
        // Autofiltr i miesiąc z wcześniejszej pracy nie mogą ukryć dokumentów kontrahenta.
        await model.OpenDocuments();
        await model.ApplyFilter("Documents", "KindSymbol", new TableFilter("KindSymbol", ["FZ"]));
        Assert.NotNull(api.DocumentSearches[^1].Filters);
        await model.NavigateContractors();
        var row = model.Contractors[0];
        model.SelectedContractor = row;
        Assert.True(Operation(model)!.Command.CanExecute(null));
        await model.OpenContractorDocuments();

        var list = model.Documents!;
        var request = api.DocumentSearches[^1];
        Assert.Equal((row.Id, (TablePeriod?)null, (TableFilter[]?)null, (string?)null), (request.ContractorId, request.Period, request.Filters, request.Text));
        Assert.True(list.HasContractor); Assert.False(list.HasPeriod);
        Assert.Contains(row.Name, list.ContractorText);
        Assert.Contains(row.Name, list.CountHint);

        model.CloseDocumentArea();
        await Until(() => model.IsBrowsingWorkspace && model.SelectedContractor?.Id == row.Id);
    }

    [Fact]
    public async Task Card_ReturnsToCard()
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.ShowContractor();
        var id = model.Card!.Editor!.Id;
        Assert.NotNull(Operation(model));
        await model.OpenContractorDocuments();
        Assert.True(model.IsDocumentsScreen); Assert.Null(model.Card);
        Assert.Equal(id, api.DocumentSearches[^1].ContractorId);
        model.CloseDocumentArea();
        await Until(() => model.Card?.Editor?.Id == id);
        Assert.True(model.IsContractorReadOnly);
        model.CancelEditor();
        await Until(() => model.IsBrowsingWorkspace);
        model.CloseContractors();
        Assert.False(model.IsDocumentsScreen); // jeden powrót, bez pętli
    }

    [Fact]
    public async Task RemovingLimit_ShowsMonthAgain()
    {
        var (model, api) = await Open();
        using var _m = model;
        await model.OpenContractorDocuments();
        var list = model.Documents!;
        await list.ShowAllContractors();
        Assert.Null(api.DocumentSearches[^1].ContractorId);
        Assert.Equal(list.Period.Value, api.DocumentSearches[^1].Period);
        Assert.True(list.HasPeriod);
    }

    [Fact]
    public async Task NewRow_HasContractorFilledIn()
    {
        var (model, api) = await Open();
        using var _m = model;
        var id = model.SelectedContractor!.Id;
        await model.OpenContractorDocuments();
        await model.Documents!.AddRow();
        Assert.Contains(api.SavedDocuments.Single().Data.Parties!, x => x.ContractorId == id);
    }

    [Fact]
    public async Task WithoutDocumentPermission_NoOperation()
    {
        var (model, api) = await Open("EditDocuments");
        using var _m = model;
        Assert.Null(Operation(model));
        await model.OpenContractorDocuments();
        Assert.False(model.IsDocumentsScreen); Assert.Empty(api.DocumentSearches);
    }
}
