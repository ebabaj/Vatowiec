using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-089 §12: Ustawienia instalacji → Pola własne. Operacje są w kolumnie po prawej (MainViewModel.OwnFieldOperations).
public partial class OwnFieldsView : UserControl
{
    public OwnFieldsView() => InitializeComponent();
    private void ShowAllPlacesClick(object? sender, RoutedEventArgs e) => (DataContext as MainViewModel)?.OwnFields?.ShowAllPlaces();
}
