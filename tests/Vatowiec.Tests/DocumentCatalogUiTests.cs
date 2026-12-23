using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-092 §4.7 B: kartoteka towarów i usług w prawdziwym oknie. Zrzuty: %LOCALAPPDATA%\Vatowiec\Verification\ADR-092.
[Collection("LocalSql")]
public sealed class DocumentCatalogUiTests
{
    private const byte F2 = 0x71, Enter = 0x0D, Down = 0x28, Shift = 0x10, Ctrl = 0x11;

    [RealSecurityUiFact]
    public async Task Catalog_FillsDocuments_AndIsEditedInTable()
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                AppBuilder.Configure<SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (IClassicDesktopStyleApplicationLifetime)Application.Current!.ApplicationLifetime!;
                    var api = DocumentCatalogDesktopTests.Api(); api.ProductCount = 4;
                    using var model = new MainViewModel(_ => api) { UserName = "fixture" };
                    var window = new MainWindow(model) { Width = 1280, Height = 720 }; lifetime.MainWindow = window;
                    var output = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Vatowiec", "Verification", "ADR-092");
                    Directory.CreateDirectory(output);
                    try
                    {
                        window.Show(); await Task.Delay(150);
                        await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Task.Delay(100);
                        await model.OpenDocuments(); await Task.Delay(200);
                        await Steps(window, model, api, output);
                        completion.TrySetResult();
                    }
                    catch (Exception ex) { Save(window, Path.Combine(output, "catalog-failure.png")); completion.TrySetException(ex); }
                    finally { window.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception ex) { completion.TrySetException(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA); thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(60));
        thread.Join(TimeSpan.FromSeconds(10));
    }

    private static async Task Steps(Window window, MainViewModel model, WorkspaceTestApi api, string output)
    {
        var documents = model.Documents!;
        ListBox List(string id) => window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        T Part<T>(Visual root, string id) where T : Control => root.GetVisualDescendants().OfType<T>().Single(x => AutomationProperties.GetAutomationId(x) == id);
        ListBoxItem Item(ListBox list, int index) => (ListBoxItem)list.ContainerFromIndex(index)!;
        TableCells Cells(ListBox list, int index) => Item(list, index).GetVisualDescendants().OfType<TableCells>().First();
        var rows = List("DocumentRows");
        window.Activate(); await Task.Delay(80);

        // Trzy dokumenty i „Uzupełnij z kartoteki”: propozycja czeka na zatwierdzenie, „Sprawdź” przenosi kursor na „Zapisz”.
        rows.SelectedIndex = 0; Item(rows, 0).Focus(); await Until(() => Item(rows, 0).IsFocused);
        await TableUi.Press(Down, Shift); await TableUi.Press(Down, Shift);
        await Until(() => documents.Marked.Count == 3);
        model.DocumentOperations.Single(x => x.AutomationId == "FillDocumentsFromCatalog").Command.Execute(null);
        await Until(() => documents.IsCatalog && documents.Catalog.HasProposals && !model.IsBusy);
        var panel = window.GetVisualDescendants().OfType<DocumentCatalogView>().Single();
        await Until(() => panel.IsEffectivelyVisible && panel.GetVisualDescendants().OfType<CheckBox>().Any());
        await Task.Delay(150);
        Assert.False(window.GetVisualDescendants().OfType<DocumentAssignmentView>().Single().IsEffectivelyVisible);
        await TableUi.Click(Part<CheckBox>(panel, "CatalogAcceptAll"));
        Assert.True(documents.Catalog.AllAccepted);
        await TableUi.Click(Part<Button>(panel, "CatalogCheck"));
        var save = Part<Button>(panel, "CatalogSave");
        await Until(() => save.IsFocused);
        await Task.Delay(100);
        Save(window, Path.Combine(output, "catalog-checked-1280x720.png"));
        await TableUi.Press(Enter);
        await Until(() => api.DocumentBatches.Any(x => !x.Preview) && !model.IsBusy);
        Assert.Equal(1, api.DocumentContents[1].Data.Lines![0].AccountingCategoryId);
        await documents.CatalogRefreshing;
        await TableUi.Click(Part<Button>(panel, "CatalogClose"));
        Assert.False(documents.IsCatalog);

        // Jeden dokument: towar w pozycji z podpowiedzi — pisanie, strzałka, Enter.
        Item(rows, 3).Focus(); rows.SelectedIndex = 3;
        await Until(() => documents.IsOne && documents.Selected?.Id == 4 && documents.Details.Lines.Count == 3);
        window.Width = 1440; window.Height = 900; await Task.Delay(250);
        var lines = List("DocumentDetailLines");
        var table = TableUi.Table(window, "DocumentDetailLines");
        // Kolumna jest domyślnie ukryta — włącza ją prawy przycisk na nagłówku.
        var menu = await TableUi.OpenHeaderMenu(table);
        await TableUi.ToggleColumn(menu, table, model, ProductSearch.Column); menu.Close(); await Task.Delay(100);
        lines.SelectedIndex = 0; table.CurrentColumn = ProductSearch.Column;
        lines.ContainerFromIndex(0)!.Focus(); await Task.Delay(80);
        await TableUi.Press(F2);
        await Until(() => Cells(lines, 0).Editor is AutoCompleteBox);
        var editor = (AutoCompleteBox)Cells(lines, 0).Editor!;
        foreach (var letter in "TOWAR"u8.ToArray()) await TableUi.Press(letter);
        await Until(() => editor.IsDropDownOpen);
        await Task.Delay(100);
        Save(window, Path.Combine(output, "catalog-product-1440x900.png"));
        await TableUi.Press(Down); await TableUi.Press(Enter);
        await Until(() => api.DocumentPatches.Count > 0);
        Assert.Equal((DocumentFields.Product, "1"), (api.DocumentPatches[0].Changes[0].Field, api.DocumentPatches[0].Changes[0].Value));
        await Until(() => (string?)documents.Details.Lines[0].Cell(ProductSearch.Column) == "T1 · Towar 1");
        await Task.Delay(100);
        Save(window, Path.Combine(output, "catalog-line-1440x900.png"));

        // Kartoteka: Shift+↓ i Ctrl+Enter wpisują grupę do zaznaczonych towarów.
        await model.OpenDocumentDictionaries("Products"); await Task.Delay(200);
        var screen = model.DocumentDictionaries!;
        var products = List("DictionaryRows");
        products.SelectedIndex = 1; TableUi.Table(window, "DictionaryRows").CurrentColumn = "ProductGroupId";
        Item(products, 1).Focus(); await Until(() => Item(products, 1).IsFocused);
        await TableUi.Press(Down, Shift);
        await Until(() => screen.Marked.Count == 2);
        await TableUi.Press(F2);
        await Until(() => Cells(products, 2).Editor is ComboBox { IsDropDownOpen: true });
        var group = (ComboBox)Cells(products, 2).Editor!;
        group.SelectedItem = group.Items.OfType<CellChoice>().Single(x => x.Value == "4");
        await TableUi.Press(Enter, Ctrl);
        await Until(() => api.SavedDictionaryRows.Count == 2);
        Assert.All(screen.Rows.Skip(1).Take(2), x => Assert.Equal("USL · Usługi", x.Cell("ProductGroupId")));
        await Task.Delay(150);
        Assert.Equal(2, screen.Marked.Count);
        Save(window, Path.Combine(output, "catalog-products-1440x900.png"));
    }

    private static void Save(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
}
