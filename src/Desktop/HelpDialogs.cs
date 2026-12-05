using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-056: okna menu POMOC.
internal static class HelpDialogs
{
    public static Task About(Window owner, AboutLine[] lines)
    {
        var grid = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 16, RowSpacing = 6 };
        for (var i = 0; i < lines.Length; i++)
        {
            grid.RowDefinitions.Add(new(GridLength.Auto));
            var label = new TextBlock { Text = lines[i].Label, Opacity = 0.75 };
            var value = new SelectableTextBlock { Text = lines[i].Value, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold };
            value.SetValue(AutomationProperties.AutomationIdProperty, "About" + i);
            Grid.SetRow(label, i); Grid.SetRow(value, i); Grid.SetColumn(value, 1);
            grid.Children.Add(label); grid.Children.Add(value);
        }
        var close = new Button { Content = "Zamknij", IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        var window = new Window
        {
            Title = "O programie",
            Width = 620,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Content = new StackPanel
            {
                Margin = new Thickness(24),
                Spacing = 16,
                Children = { new TextBlock { Text = "VATowiec", FontSize = 24, FontWeight = FontWeight.SemiBold }, grid, close }
            }
        };
        close.Click += (_, _) => window.Close();
        return window.ShowDialog(owner);
    }

    public static Task Licenses(Window owner, LicenseEntry[] entries) => LicensesWindow(entries).ShowDialog(owner);

    internal static Window LicensesWindow(LicenseEntry[] entries)
    {
        var text = new TextBox { IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true, FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace") };
        text.SetValue(AutomationProperties.AutomationIdProperty, "LicenseText");
        var list = new ListBox { ItemsSource = entries, Width = 300, Classes = { "licenseList" }, ItemTemplate = new FuncDataTemplate<LicenseEntry>((entry, _) => LicenseItem(entry)) };
        list.SetValue(AutomationProperties.AutomationIdProperty, "Licenses");
        list.SelectionChanged += (_, _) => text.Text = (list.SelectedItem as LicenseEntry)?.Text ?? "";
        var close = new Button { Content = "Zamknij", IsCancel = true, HorizontalAlignment = HorizontalAlignment.Right };
        var body = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 12 };
        Grid.SetColumn(text, 1); body.Children.Add(list); body.Children.Add(text);
        var layout = new Grid { RowDefinitions = new("Auto,*,Auto"), RowSpacing = 12, Margin = new Thickness(16) };
        var intro = new TextBlock { Text = "VATowiec jest udostępniany na licencji MIT. Program korzysta z bibliotek zewnętrznych na ich własnych licencjach.", TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(body, 1); Grid.SetRow(close, 2);
        layout.Children.Add(intro); layout.Children.Add(body); layout.Children.Add(close);
        var window = new Window { Title = "Licencje", Width = 980, Height = 640, WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = layout };
        window.Styles.Add(new StyleInclude(new Uri("avares://Vatowiec.Desktop/")) { Source = new Uri("avares://Vatowiec.Desktop/LicenseStyles.axaml") });
        close.Click += (_, _) => window.Close();
        if (entries.Length > 0) list.SelectedIndex = 0;
        return window;
    }

    // Ikona 20×20 po lewej stronie nazwy; nazwa ta sama co dotąd (LicenseEntry.Name).
    private static Control LicenseItem(LicenseEntry? entry)
    {
        var icon = new PathIcon { Classes = { "licenseIcon" }, VerticalAlignment = VerticalAlignment.Center };
        icon.Bind(PathIcon.DataProperty, icon.GetResourceObservable(LicenseIcons.ResourceKey(entry?.Name)));
        var name = new TextBlock { Text = entry?.Name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        return new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 10, Children = { icon, name } };
    }
}
