using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-089 §14: „Zarządzaj polami własnymi…” z menu nagłówka tabeli otwiera definicje pól jej miejsca i wraca do tej tabeli (dane fikcyjne).
public sealed class OwnFieldShortcutDesktopTests
{
    private const string Products = "Dictionary.Products";

    private sealed class Api : WorkspaceTestApi, IVatowiecApiClient
    {
        public readonly List<OwnFieldItem> Fields =
        [
            new(1, new(OwnFieldPlaces.Document, "cel", "Cel", OwnFieldKinds.Text), true, "AAAAAAAAAAE="),
            new(2, new(OwnFieldPlaces.Product, "polka", "Półka", OwnFieldKinds.Text), true, "AAAAAAAAAAE="),
            new(3, new(OwnFieldPlaces.Product, "dawne", "Dawne pole", OwnFieldKinds.Text), false, "AAAAAAAAAAE=")
        ];
        public bool Administrator = true;
        Task<SessionResponse> IVatowiecApiClient.Login(string u, string p) => Task.FromResult(new SessionResponse(u, DateTimeOffset.UtcNow.AddHours(1), Administrator, UserId: A));
        Task<OwnFieldItem[]> IVatowiecApiClient.OwnFieldDefinitions() => Task.FromResult(Fields.ToArray());
    }

    private static async Task<(MainViewModel Model, Api Api)> Open(bool administrator = true)
    {
        var api = new Api { AdditionalPermissions = ["ViewDocuments", "EditDocuments"], KeepNewDocuments = true, ProductCount = 130, Administrator = administrator };
        return (await TableViewTests.Open(api), api);
    }
    private static async Task Until(Func<bool> done) { for (var i = 0; i < 100 && !done(); i++) await Task.Delay(20); Assert.True(done()); }

    [Fact]
    public async Task Products_ShowOnlyTheirFields_AndReturnToSameRow()
    {
        var (model, _) = await Open();
        using var _m = model;
        await model.OpenDocumentDictionaries("Products");
        var catalogue = model.DocumentDictionaries!;
        catalogue.Selected = catalogue.Rows[3];
        await model.ManageOwnFields(catalogue.TableId!);

        Assert.True(model.IsOwnFieldsScreen); Assert.False(model.IsDocumentDictionariesScreen);
        var fields = model.OwnFields!;
        Assert.Equal(("Pola własne — towar lub usługa", "Miejsce: towar lub usługa  ✕"), (fields.Title, fields.PlaceText));
        Assert.Equal(["Półka"], fields.Rows.Select(x => x.Item.Field.Label));
        fields.ShowHidden = true;
        Assert.Equal(["Półka", "Dawne pole"], fields.Rows.Select(x => x.Item.Field.Label));
        fields.Start();
        Assert.Equal(OwnFieldPlaces.Product, fields.NewPlace.Code);
        fields.Cancel();
        fields.ShowAllPlaces();
        Assert.Equal((3, "Pola własne", false), (fields.Rows.Length, fields.Title, fields.CanShowAllPlaces));

        model.CloseOwnFields();
        await Until(() => model.IsDocumentDictionariesScreen && !model.IsBusy);
        Assert.Same(catalogue, model.DocumentDictionaries);
        Assert.Equal(catalogue.Rows[3].Id, catalogue.Selected?.Id);
        Assert.False(model.IsOwnFieldsScreen);
        model.CloseDocumentArea();
        await Until(() => !model.IsDocumentDictionariesScreen && !model.IsBusy);
        Assert.False(model.IsOwnFieldsScreen); // bez pętli powrotów
    }

    [Fact]
    public async Task Documents_ReturnToSameList_AndEmptyPlaceExplainsItself()
    {
        var (model, api) = await Open();
        using var _m = model;
        api.Fields.RemoveAll(x => x.Field.Place != OwnFieldPlaces.Product);
        await model.OpenDocuments();
        var list = model.Documents!;
        await model.ManageOwnFields("DocumentLines");
        Assert.Equal("Pola własne — pozycja dokumentu", model.OwnFields!.Title);
        Assert.Contains("w miejscu „pozycja dokumentu”", model.OwnFields.StateText);
        model.CloseOwnFields();
        await Until(() => model.IsDocumentsScreen && !model.IsBusy);
        Assert.Same(list, model.Documents);
    }

    [Fact]
    public async Task ContractorList_ReturnsToSameContractor()
    {
        var (model, _) = await Open();
        using var _m = model;
        await model.NavigateContractors();
        var row = model.Contractors[^1];
        model.SelectedContractor = row;
        await model.ManageOwnFields("Contractors");
        Assert.Equal("Pola własne — kontrahent", model.OwnFields!.Title);
        model.CloseOwnFields();
        await Until(() => model.IsBrowsingWorkspace && !model.IsBusy);
        Assert.Equal(row.Id, model.SelectedContractor?.Id);
    }

    // Uprawnienie bez zmian: definicje pól ma tylko administrator instalacji; tabela bez pól własnych nie prowadzi nigdzie.
    [Fact]
    public async Task OnlyAdministrator_AndOnlyTablesWithOwnFields()
    {
        var (model, _) = await Open(administrator: false);
        using var _m = model;
        await model.OpenDocuments();
        await model.ManageOwnFields("Documents");
        Assert.True(model.IsDocumentsScreen); Assert.Null(model.OwnFields);

        var (administrator, _) = await Open();
        using var _a = administrator;
        await administrator.OpenDocuments();
        await administrator.ManageOwnFields("KsefInvoices");
        Assert.True(administrator.IsDocumentsScreen); Assert.Null(administrator.OwnFields);
    }

    // Wejście z Ustawień instalacji zostaje jak dotąd: wszystkie miejsca i powrót do listy działów.
    [Fact]
    public async Task FromSettings_ShowsAllPlaces_AndReturnsToSettings()
    {
        var (model, _) = await Open();
        using var _m = model;
        await model.OpenOwnFields();
        Assert.Equal(("Pola własne", false, 2), (model.OwnFields!.Title, model.OwnFields.HasPlace, model.OwnFields.Rows.Length));
        model.CloseOwnFields();
        Assert.True(model.IsGusSettings);
    }
}

// Skrót w prawdziwym oknie (VATOWIEC_REAL_UI=1, osobny przebieg): menu nagłówka → pola kontrahenta → „Zamknij” → ta sama tabela.
public sealed partial class DesktopTests
{
    [RealSecurityUiFact]
    public Task OwnFields_ShortcutFromTableMenu_InRealWindow() =>
        InRealWindow(new FakeApi { InstallationAdmin = true, Permissions = ["ViewProfile", "ViewContractors", "EditContractors"] }, "installation-admin", async (window, model) =>
        {
            model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await model.NavigateContractors();
            await Until(() => window.GetVisualDescendants().OfType<ConfigurableTable>().Any(x => x.IsEffectivelyVisible && x.TableId == "Contractors"));
            var table = window.GetVisualDescendants().OfType<ConfigurableTable>().Single(x => x.IsEffectivelyVisible && x.TableId == "Contractors");
            var menu = await TableUi.OpenHeaderMenu(table);
            var item = menu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x)?.EndsWith("OwnFields", StringComparison.Ordinal) == true);
            Assert.Equal("Zarządzaj polami własnymi…", item.Header);
            item.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent));
            menu.Close();
            await Until(() => model.IsOwnFieldsScreen && !model.IsBusy);
            Assert.Equal("Miejsce: kontrahent  ✕", (await Shown<Button>(window, "OwnFieldsPlaceFilter")).Content);
            await Task.Delay(150);
            Snapshot(window, "wlasne-skrot");
            Click(window, "OwnFieldsClose");
            await Until(() => model.IsBrowsingWorkspace && table.IsEffectivelyVisible && !model.IsBusy);
        });
}
