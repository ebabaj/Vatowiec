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
        await EnsureForeground();
        var point = target.PointToScreen(new Point(Math.Min(60, target.Bounds.Width / 2), target.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(8, 0, 0, 0, UIntPtr.Zero); mouse_event(16, 0, 0, 0, UIntPtr.Zero);
        await Until(() => table.OpenedHeaderMenu?.IsOpen == true);
        return table.OpenedHeaderMenu!;
    }

    public static async Task ClickHeader(ConfigurableTable table, int column)
    {
        if (TopLevel.GetTopLevel(table) is Window window) { window.Activate(); await Task.Delay(80); }
        await EnsureForeground();
        var cell = (Control)table.HeaderCells.Children[column];
        var point = cell.PointToScreen(new Point(cell.Bounds.Width / 2, cell.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(30); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(80);
    }

    public static async Task Click(Control control)
    {
        await EnsureForeground();
        var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y)); await Task.Delay(60);
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); await Task.Delay(30); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(120);
    }

    public static async Task RightClick(Control control)
    {
        await EnsureForeground();
        var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y)); await Task.Delay(60);
        mouse_event(8, 0, 0, 0, UIntPtr.Zero); await Task.Delay(30); mouse_event(16, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(120);
    }

    public static async Task Hover(Control control)
    {
        var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y)); await Task.Delay(60);
    }

    public static async Task DoubleClick(Control control)
    {
        if (TopLevel.GetTopLevel(control) is Window window) { window.Activate(); await Task.Delay(80); }
        await EnsureForeground();
        var point = control.PointToScreen(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2));
        Assert.True(SetCursorPos(point.X, point.Y));
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(120); // jak człowiek: po pierwszym kliknięciu wiersz zaznacza się i rysuje od nowa
        mouse_event(2, 0, 0, 0, UIntPtr.Zero); mouse_event(4, 0, 0, 0, UIntPtr.Zero);
        await Task.Delay(120);
    }

    // Natywne naciśnięcie klawisza (np. Enter, Esc) — sprawdza, że lista nie przejmuje klawiszy edytora.
    public static async Task Press(byte virtualKey)
    {
        await EnsureForeground();
        keybd_event(virtualKey, 0, 0, UIntPtr.Zero); keybd_event(virtualKey, 0, 2, UIntPtr.Zero);
        await Task.Delay(120);
    }

    // Klawisz z przytrzymanym Shift albo Ctrl; strzałki jako klawisze rozszerzone (inaczej Num Lock zwalnia Shift).
    public static async Task Press(byte virtualKey, byte modifier)
    {
        await EnsureForeground();
        uint extended = virtualKey is >= 0x25 and <= 0x28 ? 1u : 0u;
        keybd_event(modifier, 0, 0, UIntPtr.Zero);
        try { keybd_event(virtualKey, 0, extended, UIntPtr.Zero); keybd_event(virtualKey, 0, extended | 2, UIntPtr.Zero); }
        finally { keybd_event(modifier, 0, 2, UIntPtr.Zero); }
        await Task.Delay(120);
    }

    // Windows nie oddaje pierwszego planu procesowi, który nie dostał ostatniego wejścia (np. gdy w tym czasie
    // użytkownik pisze w innym programie) — Activate() wtedy nie wystarcza i klawisze trafiają do innego okna.
    // Okno główne testu przejmuje pierwszy plan tylko wtedy, gdy ma go obcy proces (menu i okienka testu zostają).
    private static async Task EnsureForeground()
    {
        if (Application.Current?.ApplicationLifetime is not Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow: { } window } ||
            window.TryGetPlatformHandle()?.Handle is not { } handle) return;
        var foreground = GetForegroundWindow();
        var foregroundThread = GetWindowThreadProcessId(foreground, out var processId);
        if (processId == (uint)Environment.ProcessId) return;
        var thread = GetCurrentThreadId();
        var attached = foregroundThread != 0 && foregroundThread != thread && AttachThreadInput(thread, foregroundThread, true);
        try { BringWindowToTop(handle); SetForegroundWindow(handle); }
        finally { if (attached) AttachThreadInput(thread, foregroundThread, false); }
        await Task.Delay(100);
    }

    [DllImport("user32.dll")] private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr info);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);
    [DllImport("user32.dll")] private static extern bool AttachThreadInput(uint attach, uint attachTo, bool on);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] private static extern bool BringWindowToTop(IntPtr window);
    [DllImport("kernel32.dll")] private static extern uint GetCurrentThreadId();

    // ADR-079 §9: kolumny wybiera się ptaszkami w menu nagłówka („Kolumny” ▸ nazwa) — menu nie zamyka się po kliknięciu.
    public static MenuItem ColumnsSubmenu(ContextMenu menu, ConfigurableTable table) =>
        menu.Items.OfType<MenuItem>().Single(x => AutomationProperties.GetAutomationId(x) == (table.SettingsId ?? table.TableId) + "Menu");
    public static MenuItem ColumnItem(ContextMenu menu, ConfigurableTable table, string columnId) =>
        ColumnsSubmenu(menu, table).Items.OfType<MenuItem>().Single(x => Equals(x.Tag, columnId));

    public static async Task ToggleColumn(ContextMenu menu, ConfigurableTable table, MainViewModel model, string columnId)
    {
        ColumnItem(menu, table, columnId).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        await Until(() => !model.IsBusy && !model.IsTableLayoutSaving && !model.HasPendingTableLayouts);
        await Task.Delay(60);
    }

    // Widoczne dokładnie wskazane kolumny (najpierw włączenie, potem wyłączenie — ostatniej kolumny nie da się ukryć).
    public static async Task ShowColumns(ConfigurableTable table, MainViewModel model, IReadOnlyCollection<string> ids)
    {
        var menu = await OpenHeaderMenu(table);
        foreach (var id in ids.Where(id => table.View!.VisibleColumns.Contains(id) == false)) await ToggleColumn(menu, table, model, id);
        foreach (var id in table.View!.VisibleColumns.Where(id => !ids.Contains(id)).ToArray()) await ToggleColumn(menu, table, model, id);
        menu.Close(); await Task.Delay(60);
    }

    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr info);
}
