using Avalonia.Controls;

namespace Vatowiec.Desktop;

// ADR-089 §12: Ustawienia instalacji → Pola własne. Operacje są w kolumnie po prawej (MainViewModel.OwnFieldOperations).
public partial class OwnFieldsView : UserControl
{
    public OwnFieldsView() => InitializeComponent();
}
