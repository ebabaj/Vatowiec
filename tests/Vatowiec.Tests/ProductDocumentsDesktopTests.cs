using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-092 §11.32: z kartoteki towarów i usług do dokumentów z zaznaczonym towarem i z powrotem (dane fikcyjne).
public sealed class ProductDocumentsDesktopTests
{
    static ProductDocumentsDesktopTests() => DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);

    private static async Task<(MainViewModel Model, WorkspaceTestApi Api)> Open(string dictionary = "Products")
    {
        var api = new WorkspaceTestApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], KeepNewDocuments = true, ProductCount = 130 };
        var model = await TableViewTests.Open(api);
        await model.OpenDocumentDictionaries(dictionary);
        return (model, api);
    }
    private static WorkspaceOperation? Operation(MainViewModel model) => model.DictionaryOperations.SingleOrDefault(x => x.AutomationId == "ProductDocuments");
    private static async Task Until(Func<bool> done) { for (var i = 0; i < 100 && !done(); i++) await Task.Delay(20); Assert.True(done()); }

    [Fact]
    public async Task ShowsAllDocumentsOfProduct_AndReturnsToSameRowAndFilter()
    {
        var (model, api) = await Open();
        using var _m = model;
        // Autofiltr z wcześniejszej pracy na liście dokumentów nie może ukryć dokumentów towaru.
        await model.ApplyFilter("Documents", "KindSymbol", new TableFilter("KindSymbol", ["FZ"]));
        var catalogue = model.DocumentDictionaries!;
        Assert.False(Operation(model)!.Command.CanExecute(null)); // nic nie zaznaczono
        catalogue.Filter = "Towar"; await catalogue.Search(); await catalogue.LoadMore();
        // Towar spoza pierwszej porcji: po powrocie ma być wczytany i zaznaczony.
        catalogue.Selected = catalogue.Rows.Single(x => x.Id == 120);
        Assert.True(Operation(model)!.Command.CanExecute(null));
        await model.OpenProductDocuments();

        var request = api.DocumentSearches[^1];
        Assert.Equal((120, (int?)null, (TablePeriod?)null, (TableFilter[]?)null, (string?)null), (request.ProductId!.Value, request.ContractorId, request.Period, request.Filters, request.Direction));
        var list = model.Documents!;
        Assert.True(list.HasProduct); Assert.False(list.HasPeriod); Assert.False(list.HasContractor);
        Assert.Equal("Towar: Towar 120  ✕", list.ProductText);
        Assert.Contains("z towarem Towar 120", list.CountHint);

        model.CloseDocumentArea();
        await Until(() => model.IsDocumentDictionariesScreen && model.DocumentDictionaries!.Selected?.Id == 120);
        Assert.Same(catalogue, model.DocumentDictionaries);
        Assert.Equal(("Products", "Towar", 130), (catalogue.Definition!.Name, catalogue.Filter, catalogue.Rows.Count));
        model.CloseDocumentArea();
        await Until(() => !model.IsDocumentDictionariesScreen);
        Assert.False(model.IsDocumentsScreen); // jeden powrót, bez pętli
    }

    [Fact]
    public async Task RemovingLimit_ShowsMonthAgain_AndNewRowExplainsItself()
    {
        var (model, api) = await Open();
        using var _m = model;
        model.DocumentDictionaries!.Selected = model.DocumentDictionaries.Rows[0];
        await model.OpenProductDocuments();
        var list = model.Documents!;
        await list.AddRow();
        Assert.Contains("gdy wskażesz ten towar w pozycji", model.Message);
        await list.ShowAllOwners();
        Assert.Null(api.DocumentSearches[^1].ProductId);
        Assert.Equal(list.Period.Value, api.DocumentSearches[^1].Period);
        Assert.True(list.HasPeriod); Assert.False(list.HasProduct);
    }

    // ADR-092 §11.34: wspólny ekran, ale każde wejście z menu ma swój tytuł, listę wyboru i miejsce w menu.
    [Fact]
    public async Task CatalogueAndDictionaries_HaveOwnTitleChoicesAndMenuPlace()
    {
        var (model, _) = await Open();
        using var _m = model;
        var catalogue = model.DocumentDictionaries!;
        Assert.Equal(("Towary i usługi", "Products"), (catalogue.Title, model.MenuScreen));
        Assert.Equal(["Products", "ProductGroups"], catalogue.Definitions.Select(x => x.Name));
        Assert.Same(catalogue.Definitions, catalogue.Definitions);
        Assert.Contains("kartoteki „", catalogue.CountHint);
        catalogue.Definition = catalogue.Definitions[1]; await Until(() => !model.IsBusy && catalogue.Definition?.Name == "ProductGroups");
        Assert.Equal(("Towary i usługi", "Products"), (catalogue.Title, model.MenuScreen));

        await model.OpenDocumentDictionaries();
        var dictionaries = model.DocumentDictionaries!;
        Assert.Equal(("Słowniki dokumentów", "Dictionaries"), (dictionaries.Title, model.MenuScreen));
        Assert.NotEmpty(dictionaries.Definitions); Assert.DoesNotContain(dictionaries.Definitions, x => x.Name is "Products" or "ProductGroups");
        Assert.Contains(dictionaries.Definition, dictionaries.Definitions);
        Assert.Contains("słownika „", dictionaries.CountHint);
        // „Zamknij” wraca do kartoteki, z której otwarto słowniki.
        model.CloseDocumentArea(); await Until(() => !model.IsBusy && model.MenuScreen == "Products");
    }

    [Fact]
    public async Task OtherDictionaries_HaveNoSuchOperation()
    {
        var (model, api) = await Open("ProductGroups");
        using var _m = model;
        model.DocumentDictionaries!.Selected = model.DocumentDictionaries.Rows[0];
        Assert.Null(Operation(model));
        await model.OpenProductDocuments();
        Assert.False(model.IsDocumentsScreen); Assert.Empty(api.DocumentSearches);
    }
}
