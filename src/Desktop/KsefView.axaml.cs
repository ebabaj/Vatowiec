using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-055: DOKUMENTY → Faktury z KSeF. Operacje ekranu — MainViewModel.KsefOperations (kolumna po prawej, ADR-079 §10).
public partial class KsefView : UserControl
{
    public KsefView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    // Dokument utworzony z faktury — dwukrotne kliknięcie albo Ctrl+O, jak na pozostałych ekranach.
    private void RowsDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();
    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Model.Ksef?.DocumentToOpen is null) return;
        e.Handled = true;
        OpenDocument();
    }
    private void OpenDocument()
    {
        if (Model.Ksef?.DocumentToOpen is { } id) UiActions.Run(() => Model.OpenDocumentFromKsef(id), Model.ReportUnexpectedError);
    }
    private void HideXmlClick(object? s, RoutedEventArgs e) => Model.Ksef?.HideXml();
}
