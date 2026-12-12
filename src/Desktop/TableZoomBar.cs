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
        Width = 140,
        VerticalAlignment = VerticalAlignment.Center
    };
    private readonly Button reset = new() { MinWidth = 56, Padding = new Thickness(6, 2) };

    public double Zoom { get => GetValue(ZoomProperty); set => SetValue(ZoomProperty, value); }
    public Slider Slider => slider;

    public TableZoomBar()
    {
        Orientation = Orientation.Horizontal;
        Spacing = 4;
        VerticalAlignment = VerticalAlignment.Center;
        var minus = new Button { Content = "−", Width = 28, Padding = new Thickness(0, 2) };
        var plus = new Button { Content = "+", Width = 28, Padding = new Thickness(0, 2) };
        AutomationProperties.SetName(minus, "Pomniejsz tabelę"); AutomationProperties.SetName(plus, "Powiększ tabelę");
        AutomationProperties.SetName(slider, "Powiększenie tabeli"); AutomationProperties.SetName(reset, "Powiększenie 100%");
        ToolTip.SetTip(reset, "Przywróć 100%");
        ToolTip.SetTip(slider, "Powiększenie tabel");
        minus.Click += (_, _) => Zoom = TableZoomLevels.Normalize(Zoom - TableZoomLevels.Step);
        plus.Click += (_, _) => Zoom = TableZoomLevels.Normalize(Zoom + TableZoomLevels.Step);
        reset.Click += (_, _) => Zoom = TableZoomLevels.Default;
        slider.ValueChanged += (_, e) => { if (Math.Abs(e.NewValue - Zoom) > 0.01) Zoom = TableZoomLevels.Normalize(e.NewValue); };
        Children.Add(minus); Children.Add(slider); Children.Add(plus); Children.Add(reset);
        Apply();
    }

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
