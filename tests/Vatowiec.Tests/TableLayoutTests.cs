using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed class TableLayoutTests
{
    [Fact]
    public void LegacyJsonAndVersionTwo_KeepVisibilityAndDefaults_UnknownAndProtectedFieldsAreFiltered()
    {
        var legacy = TableViewLayoutJson.Read("[\"Name\",\"Code\"]");
        var result = TableLayouts.Effective(TableCatalog.Contractors, [], legacy, null);
        Assert.Equal(new[] { "Code", "Name" }, result.VisibleColumns);
        Assert.Equal("Code", result.ColumnOrder![0]); Assert.Equal(266, result.ColumnWidths!["Name"]);
        var stored = new TableLayout(["Name", "Pesel", "Removed"], [.. new[] { "Pesel", "Removed", "Name", "Code" }.Union(TableCatalog.Contractors.Columns.Select(c => c.Id))], new() { ["Name"] = 327.5, ["Pesel"] = 400 });
        var read = TableViewLayoutJson.Read(TableViewLayoutJson.Write(stored));
        result = TableLayouts.Effective(TableCatalog.Contractors, [], read, null);
        Assert.Equal(new[] { "Name" }, result.VisibleColumns); Assert.Equal("Name", result.ColumnOrder![0]);
        Assert.DoesNotContain("Pesel", result.ColumnOrder); Assert.DoesNotContain("Pesel", result.ColumnWidths!.Keys);
        Assert.Equal(327.5, result.ColumnWidths["Name"]); Assert.Contains("UpdatedAtUtc", result.ColumnOrder);
        Assert.Null(TableViewLayoutJson.Read("{malformed")); Assert.False(TableLayouts.ValidWidth(double.NaN));
        Assert.False(TableLayouts.ValidWidth(double.PositiveInfinity)); Assert.False(TableLayouts.ValidWidth(23)); Assert.False(TableLayouts.ValidWidth(1201));
    }
    [Fact]
    public void WholeLayoutHierarchyAndHiddenColumns_AreStableWhenCatalogGrows()
    {
        var global = new TableLayout(["Code"], ["Name", "Code"], new() { ["Name"] = 410 });
        var own = new TableLayout(["Code"], [.. new[] { "TaxId", "Name", "Code" }.Union(TableCatalog.Contractors.Columns.Select(c => c.Id))], new() { ["Name"] = 333 });
        var result = TableLayouts.Effective(TableCatalog.Contractors, [], own, global);
        Assert.Equal(new[] { "TaxId", "Name", "Code" }, result.ColumnOrder![..3]); Assert.Equal(333, result.ColumnWidths!["Name"]);
        Assert.Equal(410, TableLayouts.Effective(TableCatalog.Contractors, [], null, global).ColumnWidths!["Name"]);
        Assert.Equal(266, TableLayouts.Effective(TableCatalog.Contractors, [], null, null).ColumnWidths!["Name"]);
        var grown = TableCatalog.Contractors with { Columns = [.. TableCatalog.Contractors.Columns, new("Future", "Nowe pole", "Text", 999)] };
        var future = TableLayouts.Effective(grown, [], own, global);
        Assert.Equal("Future", future.ColumnOrder![^1]); Assert.Equal(166, future.ColumnWidths!["Future"]);
        Assert.DoesNotContain("Future", future.VisibleColumns);
        // ADR-092: nowa kolumna domyślnie widoczna pokazuje się w zapisanym układzie; ukryte wcześniej zostają ukryte.
        var shown = grown with { Columns = [.. grown.Columns, new("Shown", "Nowa kolumna", "Text", 1000, true)] };
        Assert.Equal(["Code", "Shown"], TableLayouts.Effective(shown, [], own, global).VisibleColumns.Order());
    }

    // ADR-092 §11.22: nowa kolumna staje przy swojej poprzedniczce, a nie na końcu zapisanego układu.
    [Fact]
    public void NewColumn_StandsAfterItsNeighbour()
    {
        string[] before = [.. TableCatalog.Documents.Columns.Select(c => c.Id).Where(x => x != DocumentFields.ItemName)];
        var saved = new TableLayout(["Number", "CounterpartyName", "NetTotal"], ["Number", "NetTotal", "CounterpartyName", .. before.Except(["Number", "NetTotal", "CounterpartyName"])], []);
        var result = TableLayouts.Effective(TableCatalog.Documents, [], saved, null);
        Assert.Equal(["Number", "NetTotal", "CounterpartyName", DocumentFields.ItemName], result.ColumnOrder![..4]);
        Assert.Contains(DocumentFields.ItemName, result.VisibleColumns);
    }

    // Serwer odrzuca układ dłuższy niż 4096 znaków — najszersza tabela musi się w nim zmieścić ze wszystkimi kolumnami.
    [Fact]
    public void WidestTable_FitsStoredLayoutLimit()
    {
        var columns = TableCatalog.Documents.Columns;
        string[] ids = [.. columns.Select(c => c.Id)];
        var json = TableViewLayoutJson.Write(new TableLayout(ids, ids, ids.ToDictionary(x => x, _ => 1199.75)));
        Assert.True(json.Length <= 4096, $"Układ tabeli dokumentów ma {json.Length} znaków.");
    }
    [Fact]
    public async Task RapidGestures_AreSerializedAndCoalesced_DoNotReloadRows_AndRestoreAcrossCompaniesAndClients()
    {
        var api = new WorkspaceTestApi(); using var model = await TableViewTests.Open(api);
        var block = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); api.BeforeTableSave = () => block.Task;
        var first = model.ChangeTableLayout("Contractors", "Name", width: 300);
        Assert.Single(api.LayoutWrites);
        var second = model.ChangeTableLayout("Contractors", "Name", width: 380);
        var third = model.ChangeTableLayout("Contractors", "TaxId", "Code");
        Assert.Single(api.LayoutWrites); Assert.Equal(380, model.ContractorColumns.Single(c => c.Id == "Name").Width);
        block.SetResult(); await Task.WhenAll(first, second, third);
        Assert.Equal(2, api.LayoutWrites.Count); Assert.NotNull(api.LayoutWrites[1].RowVersion);
        Assert.False(model.HasPendingTableLayouts); Assert.Equal(1, api.SearchCalls);
        Assert.Equal("TaxId", model.ContractorColumns[0].Id);
        await model.ChangeColumnVisibility("Contractors", "Name", false); Assert.DoesNotContain(model.ContractorColumns, c => c.Id == "Name");
        await model.ChangeColumnVisibility("Contractors", "Name", true);
        Assert.Equal(380, model.ContractorColumns.Single(c => c.Id == "Name").Width);
        await model.ChangeCompany(); model.SelectedCompany = model.Companies[1]; await model.OpenCompany(); await model.NavigateContractors();
        Assert.Equal(380, model.ContractorColumns.Single(c => c.Id == "Name").Width);
        using var restarted = await TableViewTests.Open(api);
        Assert.Equal("TaxId", restarted.ContractorColumns[0].Id);
        Assert.Equal(380, restarted.ContractorColumns.Single(c => c.Id == "Name").Width);
        Assert.Equal(166, restarted.CurrencyColumns[0].Width);
    }
    [Fact]
    public async Task HeaderMenuVisibility_SavesImmediately_KeepsLastColumnAndProtectedColumns()
    {
        var api = new WorkspaceTestApi(); using var model = await TableViewTests.Open(api);
        var writes = api.LayoutWrites.Count;
        await model.ChangeColumnVisibility("Contractors", "Regon", true);
        Assert.Contains(model.ContractorColumns, c => c.Id == "Regon");
        Assert.Equal(writes + 1, api.LayoutWrites.Count); Assert.Contains("Regon", api.LayoutWrites[^1].Columns!);
        await model.ChangeColumnVisibility("Contractors", "Regon", false);
        Assert.DoesNotContain(model.ContractorColumns, c => c.Id == "Regon");
        // Kolumna niedostępna bez prawa (PESEL) nie pojawia się z menu.
        await model.ChangeColumnVisibility("Contractors", "Pesel", true);
        Assert.DoesNotContain(model.ContractorColumns, c => c.Id == "Pesel");
        foreach (var id in model.ContractorColumns.Select(c => c.Id).ToArray()) await model.ChangeColumnVisibility("Contractors", id, false);
        Assert.Single(model.ContractorColumns); // ostatniej kolumny nie da się ukryć
    }

    [Theory]
    [InlineData(100, 100)]
    [InlineData(59, 60)]
    [InlineData(151, 150)]
    [InlineData(103, 105)]
    [InlineData(double.NaN, 100)]
    public void TableZoom_IsNormalizedToFivePercentSteps(double value, int expected) =>
        Assert.Equal(expected, TableZoomLevels.Normalize(value));

    [Fact]
    public async Task TableZoom_IsRememberedPerLoginTarget()
    {
        var api = new WorkspaceTestApi(); var preferences = new MemoryLoginPreferencesStore();
        using (var model = await TableViewTests.Open(api, preferences))
        {
            Assert.Equal(100, model.TableZoom);
            model.TableZoom = 87; Assert.Equal(85, model.TableZoom);
        }
        using var reopened = await TableViewTests.Open(api, preferences);
        Assert.Equal(85, reopened.TableZoom);
    }

    [Fact]
    public async Task FailedSave_RetainsDraft_RetryAndConflictRequireExplicitResolution()
    {
        var api = new WorkspaceTestApi(); using var model = await TableViewTests.Open(api);
        api.TableSaveError = new HttpRequestException("offline");
        await model.ChangeTableLayout("Contractors", "Name", width: 444);
        Assert.True(model.HasTableLayoutSaveError && model.HasUnsavedChanges); Assert.Contains("Nie zapisano", model.TableLayoutStatus);
        api.TableSaveError = null; await model.RetryTableLayoutSave(); Assert.False(model.HasPendingTableLayouts);
        api.TableSaveError = new ApiException(409, "conflict"); await model.ChangeTableLayout("Contractors", "Name", width: 480);
        Assert.True(model.HasTableLayoutConflict); var count = api.LayoutWrites.Count;
        await model.RetryTableLayoutSave(); Assert.Equal(count, api.LayoutWrites.Count);
        api.TableSaveError = null; await model.RetryTableLayoutSave(true);
        Assert.False(model.HasTableLayoutConflict); Assert.Equal(480, model.ContractorColumns.Single(c => c.Id == "Name").Width);
        api.TableSaveError = new HttpRequestException("offline"); await model.ChangeTableLayout("Contractors", "Name", width: 500);
        api.TableSaveError = null; await model.ReloadSavedTableLayouts();
        Assert.False(model.HasPendingTableLayouts); Assert.Equal(480, model.ContractorColumns.Single(c => c.Id == "Name").Width);
    }
    [Theory]
    [InlineData(401)]
    [InlineData(403)]
    public async Task AutosaveAuthorizationFailure_ClearsCompanyAndPendingLayout(int status)
    {
        var api = new WorkspaceTestApi(); using var model = await TableViewTests.Open(api);
        api.TableSaveError = new ApiException(status, "denied");
        await model.ChangeTableLayout("Contractors", "Code", width: 250);
        Assert.False(model.IsWorkspace); Assert.False(model.HasPendingTableLayouts); Assert.Empty(model.Contractors);
        Assert.Equal(status == 401, model.IsLogin);
    }
}
