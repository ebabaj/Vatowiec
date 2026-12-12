using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop;

// ADR-057/079: suwak powiększenia tabel (−, suwak, +, przywrócenie 100%). Powiększenie jest jedno dla wszystkich tabel
// (zapamiętane lokalnie dla adresu API i loginu), więc stoi raz — po prawej w globalnym pasku stanu (makieta właściciela
// „New Screen”).
public sealed class TableZoomBar : StackPanel
{
    public static readonly StyledProperty<double> ZoomProperty =
        AvaloniaProperty.Register<TableZoomBar, double>(nameof(Zoom), TableZoomLevels.Default, defaultBindingMode: Avalonia.Data.BindingMode.TwoWay);

    private readonly Slider slider = new()
    {
        Minimum = TableZoomLevels.Minimum,
        Maximum = TableZoomLevels.Maximum,
        TickFrequency = TableZoomLevels.Step,
        IsSnapToTickEnabled = true,
        SmallChange = TableZoomLevels.Step,
        LargeChange = 10,
        Width = 150,
        VerticalAlignment = VerticalAlignment.Center
    };
    // Zwarte przyciski — pasek stanu ma jedną niską linię (uwaga właściciela 2026-12-12: „pasek stanu wąziutki”).
    private readonly Button reset = Small(null, 48);

    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public Slider Slider => slider;

    public TableZoomBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        VerticalAlignment = VerticalAlignment.Center;
        var minus = Small("−", 24);
        var plus = Small("+", 24);
        AutomationProperties.SetName(minus, "Pomniejsz tabelę"); AutomationProperties.SetName(plus, "Powiększ tabelę");
        AutomationProperties.SetName(slider, "Powiększenie tabeli"); AutomationProperties.SetName(reset, "Powiększenie 100%");
        ToolTip.SetTip(reset, "Przywróć 100%");
        ToolTip.SetTip(slider, "Powiększenie tabel");
        minus.Click += (_, _) => Zoom = TableZoomLevels.Normalize(Zoom - TableZoomLevels.Step);
        plus.Click += (_, _) => Zoom = TableZoomLevels.Normalize(Zoom + TableZoomLevels.Step);
        reset.Click += (_, _) => Zoom = TableZoomLevels.Default;
        slider.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - Zoom) > 0.01) Zoom = TableZoomLevels.Normalize(e.NewValue); };
        // Suwak motywu Fluent ma stałą wysokość szablonu — w niskim pasku stanu jest zmniejszony skalą (70 %).
        var compact = new LayoutTransformControl { LayoutTransform = new Avalonia.Media.ScaleTransform(0.7, 0.7), Child = slider, VerticalAlignment = VerticalAlignment.Center };
        Children.Add(minus); Children.Add(compact); Children.Add(plus); Children.Add(reset);
        Apply();
    }

    private static Button Small(string? text, double width) => new()
    {
        Content = text,
        MinWidth = width,
        Height = 20,
        MinHeight = 0,
        Padding = new Thickness(4, 0),
        FontSize = 12,
        VerticalAlignment = VerticalAlignment.Center,
        HorizontalContentAlignment = HorizontalAlignment.Center,
        VerticalContentAlignment = VerticalAlignment.Center
    };

    private void Apply()
    {
        var value = TableZoomLevels.Normalize(Zoom);
        if (Math.Abs(slider.Value - value) > 0.01) slider.Value = value;
        reset.Content = $"{value} %";
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == ZoomProperty) Apply();
    }
}
