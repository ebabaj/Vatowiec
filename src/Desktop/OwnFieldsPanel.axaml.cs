using Avalonia;
using Avalonia.Controls;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-089 §5: pola własne w formularzach — jeden wygląd w pliku JPK, księdze, ewidencji przychodów, karcie środka i karcie kontrahenta.
public partial class OwnFieldsPanel : UserControl
{
    public static readonly StyledProperty<OwnValueInput[]?> InputsProperty = AvaloniaProperty.Register<OwnFieldsPanel, OwnValueInput[]?>(nameof(Inputs));
    public OwnValueInput[]? Inputs { get => GetValue(InputsProperty); set => SetValue(InputsProperty, value); }
    public OwnFieldsPanel() => InitializeComponent();

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property != InputsProperty) return;
        Items.ItemsSource = Inputs;
        IsVisible = Inputs is { Length: > 0 };
    }
}
