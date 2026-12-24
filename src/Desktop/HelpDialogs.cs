using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.Styling;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-056: okna menu POMOC.
internal static class HelpDialogs
{
    public static Task About(Window owner, AboutLine[] lines) => AboutWindow(lines).ShowDialog(owner);

    // Jasne tło ilustracji, granat i czerwień z ikony programu.
    private static readonly Color AboutBackground = Color.Parse("#FBFCFF");
    private static readonly IBrush AboutNavy = new SolidColorBrush(Color.Parse("#012F6A"));
    private static readonly IBrush AboutLabel = new SolidColorBrush(Color.Parse("#304966"));
    private static readonly IBrush AboutText = new SolidColorBrush(Color.Parse("#101828"));

    internal static Window AboutWindow(AboutLine[] lines)
    {
        var grid = AboutGrid(lines, "About");
        var credits = AboutGrid(HelpInfo.Credits, "AboutCredit");
        var separator = new Border { Height = 1, Background = new SolidColorBrush(Color.Parse("#C9D6E6")) };
        var close = new Button { Content = "Zamknij", IsCancel = true, IsDefault = true, HorizontalAlignment = HorizontalAlignment.Right };
        var title = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Spacing = 14,
            Children =
            {
                new Image { Source = Asset("vatowiec-128.png"), Width = 52, Height = 52 },
                new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center,
                    Spacing = 4,
                    Children =
                    {
                        new TextBlock { Text = "VATowiec", FontSize = 28, FontWeight = FontWeight.Bold, Foreground = AboutNavy },
                        new Border { Width = 56, Height = 3, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left, Background = new SolidColorBrush(Color.Parse("#EC1E22")) },
                    }
                }
            }
        };
        var content = new StackPanel
        {
            [Grid.IsSharedSizeScopeProperty] = true,
            Margin = new Thickness(28, 24),
            Spacing = 16,
            Children = { title, grid, separator, credits, close }
        };
        // Ilustracja po prawej, wtopiona w tło; gradient z lewej utrzymuje czytelność tekstu.
        var illustration = new Image
        {
            Source = Asset("about-background.jpg"),
            Width = 440,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Margin = new Thickness(0, 0, -75, -20),
        };
        var fade = new Border
        {
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
                EndPoint = new RelativePoint(1, 0, RelativeUnit.Relative),
                GradientStops =
                {
                    new GradientStop(AboutBackground, 0),
                    new GradientStop(AboutBackground, 0.45),
                    new GradientStop(Color.FromArgb(150, AboutBackground.R, AboutBackground.G, AboutBackground.B), 0.8),
                    new GradientStop(Color.FromArgb(70, AboutBackground.R, AboutBackground.G, AboutBackground.B), 1),
                }
            }
        };
        var window = new Window
        {
            Title = "O programie",
            Width = 720,
            SizeToContent = SizeToContent.Height,
            CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            // Jasna ilustracja — okno zawsze w jasnym motywie, także przy ciemnym motywie Windows.
            RequestedThemeVariant = Avalonia.Styling.ThemeVariant.Light,
            Background = new SolidColorBrush(AboutBackground),
            // Na niskim ekranie WindowPlacement zmniejsza okno — wtedy treść się przewija zamiast znikać pod krawędzią.
            Content = new ScrollViewer { HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled, Content = new Grid { ClipToBounds = true, Children = { illustration, fade, content } } }
        };
        close.Click += (_, _) => window.Close();
        return window;
    }

    private static Bitmap Asset(string name) =>
        new(AssetLoader.Open(new Uri("avares://Vatowiec.Desktop/Assets/" + name)));

    // Etykieta po lewej, wartość pogrubiona po prawej (z logo firmy, jeśli wiersz je ma);
    // wiersz bez etykiety i bez logo to akapit na całą szerokość.
    private static Grid AboutGrid(AboutLine[] lines, string automationPrefix)
    {
        var grid = new Grid { ColumnDefinitions = { new(GridLength.Auto) { SharedSizeGroup = "AboutLabel" }, new(1, GridUnitType.Star) }, ColumnSpacing = 16, RowSpacing = 6 };
        for (var i = 0; i < lines.Length; i++)
        {
            grid.RowDefinitions.Add(new(GridLength.Auto));
            var line = lines[i];
            var paragraph = line.Label.Length == 0 && line.Logo == null;
            var value = new SelectableTextBlock { Text = line.Value, TextWrapping = TextWrapping.Wrap, FontWeight = paragraph ? FontWeight.Normal : FontWeight.SemiBold, Foreground = AboutText, VerticalAlignment = VerticalAlignment.Center };
            value.SetValue(AutomationProperties.AutomationIdProperty, automationPrefix + i);
            Control cell = value;
            if (line.Logo != null)
            {
                Grid.SetColumn(value, 1);
                cell = new Grid { ColumnDefinitions = new("Auto,*"), ColumnSpacing = 8, Children = { AboutLogos.Create(line.Logo), value } };
            }
            Grid.SetRow(cell, i);
            if (paragraph) { Grid.SetColumnSpan(cell, 2); value.MaxWidth = 540; value.HorizontalAlignment = HorizontalAlignment.Left; }
            else
            {
                var label = new TextBlock { Text = line.Label, Foreground = AboutLabel };
                Grid.SetRow(label, i); Grid.SetColumn(cell, 1);
                grid.Children.Add(label);
            }
            grid.Children.Add(cell);
        }
        return grid;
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
