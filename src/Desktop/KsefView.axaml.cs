using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-055: DOKUMENTY → Faktury z KSeF. Operacje ekranu — MainViewModel.KsefOperations (kolumna po prawej, ADR-079 §10).
public partial class KsefView : UserControl
{
    public KsefView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void HideXmlClick(object? s, RoutedEventArgs e) => Model.Ksef?.HideXml();
}
