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

// ADR-092 §4.7: hurtowe przypisywanie w prawdziwym oknie, samą klawiaturą — Shift+strzałka zaznacza, Ctrl+Enter wpisuje wartość do
// zaznaczonych, Enter na „Zapisz”, Ctrl+Z cofa całość, Ctrl+A zaznacza listę. Zrzuty: %LOCALAPPDATA%\Vatowiec\Verification\ADR-092.
[Collection("LocalSql")]
public sealed class DocumentAssignmentUiTests
{
    private const byte F2 = 0x71, Enter = 0x0D, Down = 0x28, Shift = 0x10, Ctrl = 0x11, A = 0x41, Z = 0x5A;

    [RealSecurityUiFact]
    public async Task MarkedDocuments_AreAssignedFromKeyboard()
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
                    var api = DocumentAssignmentDesktopTests.Api(130);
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
                    catch (Exception ex) { Save(window, Path.Combine(output, "assignment-failure.png")); completion.TrySetException(ex); }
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
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == "DocumentRows");
        var table = TableUi.Table(window, "DocumentRows");
        ListBoxItem Item(int index) => (ListBoxItem)list.ContainerFromIndex(index)!;
        TableCells Row(int index) => Item(index).GetVisualDescendants().OfType<TableCells>().First();
        window.Activate(); await Task.Delay(80);

        // Trzy wiersze: Shift+↓ dwa razy. Zamiast szczegółów — „Przypisz kategorie”.
        list.SelectedIndex = 0; table.CurrentColumn = "VatCategory";
        Item(0).Focus(); await Until(() => Item(0).IsFocused);
        await TableUi.Press(Down, Shift); await TableUi.Press(Down, Shift);
        await Until(() => documents.Marked.Count == 3);
        var panel = window.GetVisualDescendants().OfType<DocumentAssignmentView>().Single();
        Assert.True(panel.IsEffectivelyVisible);
        Assert.False(window.GetVisualDescendants().OfType<DocumentDetailsView>().Single().IsEffectivelyVisible);
        Assert.Contains(model.DocumentOperations, x => x.AutomationId == "AssignDocumentCategories" && x.Command.CanExecute(null));
        Assert.Contains(model.DocumentOperations, x => x.AutomationId == "OpenDocument" && !x.Command.CanExecute(null));

        // F2 w wierszu z kursorem (trzecim), pozycja z listy, Ctrl+Enter: sprawdzenie bez zapisu, zaznaczenie zostaje, kursor na „Zapisz”.
        await TableUi.Press(F2);
        await Until(() => Row(2).Editor is ComboBox { IsDropDownOpen: true });
        ((ComboBox)Row(2).Editor!).SelectedItem = ((ComboBox)Row(2).Editor!).Items.OfType<CellChoice>().Single(x => x.Value == "1");
        await TableUi.Press(Enter, Ctrl);
        var save = panel.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetAutomationId(x) == "AssignSave");
        await Until(() => save.IsFocused);
        Assert.Equal(3, documents.Marked.Count);
        Assert.True(Assert.Single(api.DocumentBatches).Preview);
        Assert.Single(documents.Assignment.Reasons); // nr 3 ma już kategorię
        await Task.Delay(100);
        Save(window, Path.Combine(output, "assignment-checked-1280x720.png"));

        await TableUi.Press(Enter);
        await Until(() => documents.Rows.Take(3).All(x => x.VatCategoryIds == "1") && !model.IsBusy);
        Assert.Equal(3, documents.Selected!.Id); // pominięty zostaje zaznaczony
        Assert.True(Item(2).IsSelected);

        await TableUi.Press(Z, Ctrl);
        await Until(() => documents.Rows[0].VatCategoryIds is null && documents.Rows[1].VatCategoryIds is null && !model.IsBusy);
        Assert.Equal("1", documents.Rows[2].VatCategoryIds);

        // Ctrl+A: cała lista, także druga porcja.
        Item(0).Focus(); await Until(() => Item(0).IsFocused);
        await TableUi.Press(A, Ctrl);
        await Until(() => documents.Marked.Count == 130 && !model.IsBusy);
        Assert.Equal(130, list.Selection.SelectedItems.Count);
        // §11.29: „Usuń dokument” dla wszystkich zaznaczonych — jedno okno z pytaniem; „Anuluj” niczego nie usuwa.
        api.RemovalAnswer = (item, _) => item.DocumentId == 2 ? new(2, Code: "document_in_sent_jpk", Message: "Tego dokumentu nie da się usunąć — jest w wysłanym pliku JPK_V7K za 02.2026. Wystaw do niego korektę do zera.")
            : item.DocumentId % 2 == 1 ? new(item.DocumentId, Questions: new($"zgoda-{item.DocumentId}", [new(DocumentQuestion.Sent, "Dokument jest w wysłanym pliku JPK_V7K za 02.2026. Po usunięciu trzeba będzie wysłać korektę tego pliku, chyba że dodasz dokument ponownie z tą samą treścią."), new("document_removal", "Usunąć?") { InRegisters = true }])) : null;
        InstallationSecurityUiTests.Click(window, "RemoveDocument");
        await Until(() => window.OwnedWindows.Count == 1); await Task.Delay(150);
        var question = window.OwnedWindows[0];
        Save(question, Path.Combine(output, "removal-many.png"));
        Assert.Contains(question.GetVisualDescendants().OfType<TextBlock>(), x => x.Text?.StartsWith("Usunąć 129 dokumentów?", StringComparison.Ordinal) == true);
        question.GetVisualDescendants().OfType<Button>().Single(x => x.IsCancel).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        await Until(() => window.OwnedWindows.Count == 0 && !model.IsBusy);
        Assert.Equal((130, 130), (api.DocumentList.Length, documents.Marked.Count));

        documents.Assign();
        var first = panel.GetVisualDescendants().OfType<ComboBox>().Single(x => AutomationProperties.GetAutomationId(x) == "AssignVatCategory");
        await Until(() => first.IsFocused);
        window.Width = 1440; window.Height = 900; await Task.Delay(250);
        documents.Assignment.PurchaseRegister = documents.Assignment.PurchaseRegisters[1];
        documents.Assignment.SaleAccounting = documents.Assignment.AccountingCategories[1];
        await documents.Assignment.Check(); await Task.Delay(150);
        // Wybrane wartości widać w polach po odświeżeniu okna.
        Assert.Equal(["Zakup (100%)"], panel.GetVisualDescendants().OfType<ComboBox>().Where(x => AutomationProperties.GetAutomationId(x) == "AssignPurchaseRegister").Select(x => (x.SelectedItem as CellChoice)?.Label));
        Save(window, Path.Combine(output, "assignment-all-1440x900.png"));

        // Zwykła strzałka wraca do jednego dokumentu i jego szczegółów.
        list.ScrollIntoView(1); await Task.Delay(100);
        Item(1).Focus(); await Until(() => Item(1).IsFocused);
        await TableUi.Press(Down);
        await Until(() => documents.IsOne && documents.Selected is not null);
        Assert.True(window.GetVisualDescendants().OfType<DocumentDetailsView>().Single().IsEffectivelyVisible);

        // Pozycje: Shift+↓ i Ctrl+Enter — jeden zapis dla obu.
        await Until(() => documents.Details.Lines.Count == 3);
        var lines = window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == "DocumentDetailLines");
        var lineTable = TableUi.Table(window, "DocumentDetailLines");
        lines.SelectedIndex = 0; lineTable.CurrentColumn = "AccountingCategory";
        lines.ContainerFromIndex(0)!.Focus(); await Task.Delay(80);
        await TableUi.Press(Down, Shift);
        await Until(() => documents.Details.MarkedLines.Count == 2);
        TableCells Line(int index) => lines.ContainerFromIndex(index)!.GetVisualDescendants().OfType<TableCells>().First();
        await TableUi.Press(F2);
        await Until(() => Line(1).Editor is ComboBox { IsDropDownOpen: true });
        ((ComboBox)Line(1).Editor!).SelectedItem = ((ComboBox)Line(1).Editor!).Items.OfType<CellChoice>().Single(x => x.Value == "1");
        await TableUi.Press(Enter, Ctrl);
        await Until(() => api.DocumentPatches.Count == 1);
        Assert.Equal(2, api.DocumentPatches[0].Changes.Length);
        await Task.Delay(200);
        Assert.Equal(2, documents.Details.MarkedLines.Count);
        Save(window, Path.Combine(output, "assignment-lines-1440x900.png"));
    }

    private static void Save(Window window, string path)
    {
        using var bitmap = new RenderTargetBitmap(new PixelSize((int)window.Bounds.Width, (int)window.Bounds.Height));
        bitmap.Render(window); bitmap.Save(path, PngBitmapEncoderOptions.Default);
    }
}
