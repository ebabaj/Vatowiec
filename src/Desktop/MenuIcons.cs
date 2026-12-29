using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Media;

namespace Vatowiec.Desktop;

public enum MenuIcon
{
    None, Down, Up, Person, Box, Document, Documents, Inbox, List, Book, Chart, Car, Coin, Percent, Shield, Send, Folder, Import, Cloud, Archive,
    Trend, Gear, Disk, Swap, Alert, Info, Scale, Key, Eraser, Sliders, Exit, Window, Globe, Calendar, ClearFilters
}

// ADR-092 §11.9 (uwaga właściciela 2026-12-23: „ładne ikonki do menu”): własne konturowe ikony menu w polu 16 × 16, jedna grubość linii.
// Kolor linii to kolor tekstu pozycji (styl Path.menuIcon), więc zmienia się razem z wyróżnieniem i niedostępnością.
public static class MenuIcons
{
    private static readonly Dictionary<MenuIcon, string> Shapes = new()
    {
        [MenuIcon.Down] = "M4,6 L8,10 L12,6",
        [MenuIcon.Up] = "M4,10 L8,6 L12,10",
        [MenuIcon.Person] = "M5.3,5 A2.7,2.7 0 1 0 10.7,5 A2.7,2.7 0 1 0 5.3,5 M3,14 V12.8 A3,3 0 0 1 6,9.8 H10 A3,3 0 0 1 13,12.8 V14",
        [MenuIcon.Box] = "M8,1.8 L13.6,4.8 V11.2 L8,14.2 L2.4,11.2 V4.8 Z M2.4,4.8 L8,7.8 L13.6,4.8 M8,7.8 V14.2",
        [MenuIcon.Document] = "M4,2 H9.5 L12.5,5 V14 H4 Z M9.3,2 V5.2 H12.5",
        [MenuIcon.Documents] = "M5.5,1.8 H10.5 L13.3,4.6 V11.6 H5.5 Z M10.3,1.8 V4.8 H13.3 M3,4.6 V14.2 H10.6",
        [MenuIcon.Inbox] = "M2,9 L4,3 H12 L14,9 V13 H2 Z M2,9 H5.4 L6.4,10.8 H9.6 L10.6,9 H14",
        [MenuIcon.List] = "M5.5,4 H14 M5.5,8 H14 M5.5,12 H14 M2.2,4 H2.6 M2.2,8 H2.6 M2.2,12 H2.6",
        [MenuIcon.Book] = "M8,3.2 V13.4 M8,3.2 H2.2 V13.4 H13.8 V3.2 Z",
        [MenuIcon.Chart] = "M2.2,2.2 V13.8 H13.8 M5.2,11 V8.4 M8.4,11 V5.4 M11.6,11 V3.4",
        [MenuIcon.Car] = "M2,8.2 L3.7,4.2 H12.3 L14,8.2 V11.8 H2 Z M2,8.2 H14 M3.6,11.8 V13.2 M12.4,11.8 V13.2 M4.6,10 H5 M11,10 H11.4",
        [MenuIcon.Coin] = "M2,8 A6,6 0 1 0 14,8 A6,6 0 1 0 2,8 M10,6 A2,1.5 0 0 0 8,5 A1.7,1.5 0 0 0 8,8 A1.7,1.5 0 0 1 8,11 A2,1.5 0 0 1 6,10 M8,4 V5 M8,11 V12",
        [MenuIcon.Percent] = "M12.6,3.4 L3.4,12.6 M3,4.7 A1.7,1.7 0 1 0 6.4,4.7 A1.7,1.7 0 1 0 3,4.7 M9.6,11.3 A1.7,1.7 0 1 0 13,11.3 A1.7,1.7 0 1 0 9.6,11.3",
        [MenuIcon.Shield] = "M8,1.8 L13.2,3.8 V8 C13.2,11 11,13.2 8,14.2 C5,13.2 2.8,11 2.8,8 V3.8 Z M5.8,8 L7.4,9.6 L10.4,6.4",
        [MenuIcon.Send] = "M14,2 L2,6.8 L7,9 L9.2,14 Z M14,2 L7,9",
        [MenuIcon.Folder] = "M2,13 V3.4 H6.2 L7.8,5.2 H14 V13 Z",
        [MenuIcon.Import] = "M8,2 V10 M4.8,7 L8,10.2 L11.2,7 M2.4,11 V13.8 H13.6 V11",
        [MenuIcon.Cloud] = "M4.6,11 A2.8,2.8 0 0 1 4.6,5.4 A3.6,3.6 0 0 1 11.5,5.8 A2.6,2.6 0 0 1 11.6,11 M8,8 V14 M6,12 L8,14 L10,12",
        [MenuIcon.Archive] = "M2,2.8 H14 V6 H2 Z M3,6 V13.4 H13 V6 M6.4,8.6 H9.6",
        [MenuIcon.Trend] = "M2,12 L6,7.6 L9,10 L14,4 M10.4,4 H14 V7.6",
        [MenuIcon.Gear] = "M5.9,8 A2.1,2.1 0 1 0 10.1,8 A2.1,2.1 0 1 0 5.9,8 M3.6,8 A4.4,4.4 0 1 0 12.4,8 A4.4,4.4 0 1 0 3.6,8 M8,1.8 V3.6 M8,12.4 V14.2 M1.8,8 H3.6 M12.4,8 H14.2 M3.6,3.6 L4.9,4.9 M11.1,11.1 L12.4,12.4 M3.6,12.4 L4.9,11.1 M11.1,4.9 L12.4,3.6",
        [MenuIcon.Disk] = "M2.4,2.4 H11.4 L13.6,4.6 V13.6 H2.4 Z M5,2.4 V5.8 H10.4 V2.4 M4.6,13.6 V9 H11.4 V13.6",
        [MenuIcon.Swap] = "M2.4,5.2 H13.2 M10.6,2.6 L13.2,5.2 L10.6,7.8 M13.6,10.8 H2.8 M5.4,8.2 L2.8,10.8 L5.4,13.4",
        [MenuIcon.Alert] = "M8,2.2 L14.4,13.4 H1.6 Z M8,6.4 V9.6 M8,11.4 V11.5",
        [MenuIcon.Info] = "M2,8 A6,6 0 1 0 14,8 A6,6 0 1 0 2,8 M8,7.4 V11 M8,5 V5.1",
        [MenuIcon.Scale] = "M8,2 V13.8 M5,13.8 H11 M2.8,4.2 H13.2 M3.6,4.2 L1.8,9 A1.9,1.6 0 0 0 5.4,9 Z M12.4,4.2 L10.6,9 A1.9,1.6 0 0 0 14.2,9 Z",
        [MenuIcon.Key] = "M2.2,10.6 A2.9,2.9 0 1 0 8,10.6 A2.9,2.9 0 1 0 2.2,10.6 M7.2,8.6 L13.6,2.2 M11.4,4.4 L13.4,6.4 M9.4,6.4 L10.8,7.8",
        [MenuIcon.Eraser] = "M6,13.4 L2.2,9.6 L9.2,2.6 L13.8,7.2 L7.6,13.4 Z M5.6,6.2 L10.2,10.8 M7.6,13.4 H13.8",
        [MenuIcon.Sliders] = "M2,4.6 H8.6 M12,4.6 H14 M2,11.4 H4 M7.4,11.4 H14 M8.6,4.6 A1.7,1.7 0 1 0 12,4.6 A1.7,1.7 0 1 0 8.6,4.6 M4,11.4 A1.7,1.7 0 1 0 7.4,11.4 A1.7,1.7 0 1 0 4,11.4",
        [MenuIcon.Exit] = "M9,2.4 H2.8 V13.6 H9 M6.4,8 H14 M11.2,5.2 L14,8 L11.2,10.8",
        [MenuIcon.Window] = "M7,3.4 H2.8 V13.2 H12.6 V9 M9.4,2.6 H13.4 V6.6 M13.4,2.6 L7.6,8.4",
        [MenuIcon.Globe] = "M2,8 A6,6 0 1 0 14,8 A6,6 0 1 0 2,8 M2,8 H14 M8,2 C5,5 5,11 8,14 M8,2 C11,5 11,11 8,14",
        [MenuIcon.Calendar] = "M2.4,3.4 H13.6 V13.8 H2.4 Z M2.4,6.6 H13.6 M5.4,1.8 V4.6 M10.6,1.8 V4.6 M5.2,9.2 H6 M8,9.2 H8.8 M10.6,9.2 H11 M5.2,11.6 H6 M8,11.6 H8.8",
        [MenuIcon.ClearFilters] = "M1.8,2.6 H12.2 L8.4,7.2 V9 M1.8,2.6 L5.6,7.2 V12.6 L7.4,11.6 M9.8,10 L14,14.2 M14,10 L9.8,14.2"
    };
    private static readonly Dictionary<MenuIcon, Geometry> Parsed = [];

    public static Geometry Data(MenuIcon icon) => Parsed.TryGetValue(icon, out var shape) ? shape : Parsed[icon] = Geometry.Parse(Shapes[icon]);

    public static Avalonia.Controls.Shapes.Path Shape(MenuIcon icon)
    {
        var path = new Avalonia.Controls.Shapes.Path { Data = Data(icon), Stretch = Stretch.None };
        path.Classes.Add("menuIcon");
        return path;
    }

    // Treść pozycji menu: ikona, nazwa i liczba (SideMenu.Badge); podwójne podkreślenie w nazwie to zwykły znak „_”.
    public static Control Row(MenuIcon icon, string? text, Button item)
    {
        var name = new AccessText { Text = text, TextWrapping = TextWrapping.Wrap, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
        var shape = Shape(icon);
        shape.Margin = new(0, 0, 11, 0);
        DockPanel.SetDock(shape, Dock.Left);
        var count = new TextBlock();
        count.Bind(TextBlock.TextProperty, item.GetObservable(SideMenu.BadgeProperty));
        var badge = new Border { Child = count };
        badge.Classes.Add("menuBadge");
        badge.Bind(Visual.IsVisibleProperty, item.GetObservable(SideMenu.BadgeProperty, x => !string.IsNullOrEmpty(x)));
        DockPanel.SetDock(badge, Dock.Right);
        return new DockPanel { Children = { shape, badge, name } };
    }
}
