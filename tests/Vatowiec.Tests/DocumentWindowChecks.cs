using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// Przegląd 2026-12-24 (E1, E2, E5): okno główne z ekranem Dokumenty w trybie bez ekranu — edycja szczegółów pod listą i listy
// wyboru formularza. Wywołuje je DesktopStartupSmokeTests (Avalonia uruchamia się raz na proces). Dane fikcyjne.
internal static class DocumentWindowChecks
{
    private static async Task Settle(int milliseconds = 60)
    {
        Dispatcher.UIThread.RunJobs(); await Task.Delay(milliseconds); Dispatcher.UIThread.RunJobs();
    }

    private static DocumentListItem Item(int id) => new(id, 1, "FS", "Sale", $"FV {id}/2026", null, new(2026, 11, 2), null, "PLN", 123m, null, null, 1, "Dane fikcyjne", "AAAAAAAAAAE=");

    private static async Task InWindow(Func<MainWindow, MainViewModel, WorkspaceTestApi, Task> check)
    {
        var api = new WorkspaceTestApi
        {
            AdditionalPermissions = ["ViewDocuments", "EditDocuments"],
            DocumentList = [Item(7), Item(9)],
            OpenedDocument = new DocumentResponse(7, WorkspaceTestApi.A, new DocumentData(new DocumentHeaderData(1, Number: "FV 7/2026", IssueDate: new(2026, 11, 2), SaleDate: new(2026, 11, 1), CurrencyCode: "PLN"),
                Lines: [new(1, Name: "Usługa A", NetAmount: 60m, VatAmount: 13.8m, VatRateId: 1), new(2, Name: "Usługa B", NetAmount: 40m, VatAmount: 9.2m, VatRateId: 1)],
                Descriptions: [new(1, 1, "Klucz", "Opis drugiej pozycji")]), null, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow, "AAAAAAAAAAE=")
            { LineIds = [71, 72] }
        };
        var delay = DocumentDetailsViewModel.Delay;
        DocumentDetailsViewModel.Delay = TimeSpan.FromMilliseconds(20);
        using var model = new MainViewModel(_ => api) { UserName = "fixture" };
        var window = new MainWindow(model) { Width = 1700, Height = 1000 };
        try
        {
            window.Show(); await Settle();
            await model.Login("memory-only"); model.SelectedCompany = model.Companies[0]; await model.OpenCompany(); await Settle();
            await model.OpenDocuments(); await Settle();
            await check(window, model, api);
        }
        finally
        {
            DocumentDetailsViewModel.Delay = delay;
            window.Close();
            if (model.DiscardPrompt) model.ConfirmDiscard();
            await Settle();
        }
    }

    private static ListBox List(Window window, string id) => window.GetVisualDescendants().OfType<ListBox>().Single(x => AutomationProperties.GetAutomationId(x) == id);

    private static async Task Press(Window window, Key key)
    {
        window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null); window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null); await Settle();
    }

    private static async Task Click(Window window, Control target)
    {
        var at = target.TranslatePoint(new Point(30, target.Bounds.Height / 2), window)!.Value;
        window.MouseDown(at, MouseButton.Left); window.MouseUp(at, MouseButton.Left); await Settle();
    }

    private static async Task<ListBox> EditFirstDate(Window window, DocumentsViewModel screen)
    {
        screen.Selected = screen.Rows[0]; await Settle(150); await screen.Details.Loading; await Settle();
        var lines = List(window, "DocumentDetailLines");
        lines.SelectedIndex = 0;
        lines.FindAncestorOfType<ConfigurableTable>()!.CurrentColumn = "LineSaleDate";
        lines.ContainerFromIndex(0)!.Focus(); await Settle();
        await Press(window, Key.F2);
        Assert.NotNull(lines.ContainerFromIndex(0)!.GetVisualDescendants().OfType<TableCells>().Single().Editor);
        return lines;
    }

    // E2: F2 i Enter na pustej dacie pozycji niczego nie zapisują.
    public static Task EmptyLineDateStaysEmpty() => InWindow(async (window, model, api) =>
    {
        await EditFirstDate(window, model.Documents!);
        await Press(window, Key.Enter);
        Assert.Empty(api.DocumentPatches);
    });

    // E1: wartość wpisana w szczegółach zapisuje się po kliknięciu innego dokumentu.
    public static Task TypedDateIsSavedWhenAnotherDocumentIsClicked() => InWindow(async (window, model, api) =>
    {
        var lines = await EditFirstDate(window, model.Documents!);
        window.KeyTextInput("15.11.2026"); await Settle();
        var list = window.GetVisualDescendants().OfType<ListBox>().Single(x => x.ItemsSource == (System.Collections.IEnumerable)model.Documents!.Rows);
        await Click(window, list.ContainerFromIndex(1)!); await Settle(150);
        Assert.Equal(9, model.Documents!.Selected?.Id);
        var sent = Assert.Single(api.DocumentPatches);
        Assert.Equal(("Line.LineSaleDate", "2026-11-15", (int?)1), (sent.Changes[0].Field, sent.Changes[0].Value, sent.Changes[0].Line));
    });

    // E5: dodanie pozycji nie kasuje przypisania opisu do pozycji.
    public static Task AddedLineKeepsDescriptionAssignment() => InWindow(async (window, model, _) =>
    {
        var screen = model.Documents!;
        await screen.OpenId(7); await Settle();
        var editor = screen.Editor!;
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        var tabs = window.GetVisualDescendants().OfType<TabControl>().Single(x => x.IsEffectivelyVisible && x.Items.OfType<TabItem>().Any(t => (t.Header as string) == "Opisy"));
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (t.Header as string) == "Opisy"); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        tabs.SelectedIndex = 0; await Settle();
        editor.AddLine(); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
        tabs.SelectedItem = tabs.Items.OfType<TabItem>().Single(t => (t.Header as string) == "Opisy"); await Settle();
        editor.AddLine(); await Settle();
        Assert.Equal(1, editor.Descriptions[0].Line.Id);
    });
}
