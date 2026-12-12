using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop;
using Vatowiec.Desktop.ViewModels;
using static Vatowiec.Tests.InstallationSecurityUiTests;

namespace Vatowiec.Tests;

// ADR-057: wspólne kroki natywnych testów tabel — tabela po identyfikatorze listy wierszy
// i ustawienia widoku otwierane z menu prawego przycisku na nagłówku.
internal static class TableUi
{
    public static ConfigurableTable Table(Window window, string listId) =>
        Find<ListBox>(window, listId).GetVisualAncestors().OfType<ConfigurableTable>().First();

    public static async Task<ContextMenu> OpenHeaderMenu(ConfigurableTable table)
    {
        var target = table.HeaderPanel;
        if (TopLevel.GetTopLevel(table) is Window window) { window.Activate(); await Task.Delay(80); }
        var point = target.PointToScreen(new Point(Math.Min(60, target.Bounds.Width / 2), target.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(8, 0, 0, 0, UIntPtr.Zero); mouse_event(16, 0, 0, 0, UIntPtr.Zero);
        await Until(() => table.OpenedHeaderMenu?.IsOpen == true);
        return table.OpenedHeaderMenu!;
    }

    public static async Task ClickHeader(ConfigurableTable table, int column)
    {
        if (TopLevel.GetTopLevel(table) is Window window) { window.Activate(); await Task.Delay(80); }
        var cell = (Control)table.HeaderCells.Children[column];
        var point = cell.PointToScreen(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(30); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(80);
    }

    public static async Task DoubleClick(Control control)
    {
        if (TopLevel.GetTopLevel(control) is Window window) { window.Activate(); await Task.Delay(80); }
        var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(40);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(120);
    }

    // Natywne naciśnięcie klawisza (np. Enter, Esc) — sprawdza, że lista nie przejmuje klawiszy edytora.
    public static async Task Press(byte virtualKey)
    {
        keybd_event(virtualKey, 0, 0, UIntPtr.Zero); keybd_event(virtualKey, 0, 2, UIntPtr.Zero);
        await Task.Delay(120);
    }
    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr info);

    public static async Task OpenSettings(ConfigurableTable table, MainViewModel model)
    {
        var menu = await OpenHeaderMenu(table);
        var settings = menu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == table.SettingsId);
        Assert.Equal("Kolumny…", settings.Header); // ADR-079: jedno wejście do okna kolumn
        settings.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); menu.Close();
        await Until(() => model.IsColumnSettingsOpen && !model.IsBusy);
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr info);
}
