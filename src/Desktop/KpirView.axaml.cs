using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-082 §5: DOKUMENTY → Księga przychodów i rozchodów. Operacje są w kolumnie po prawej (MainViewModel.KpirOperations);
// tu zostaje tylko otwieranie dokumentu z wiersza — dwukrotne kliknięcie albo Ctrl+O.
public partial class KpirView : UserControl
{
    public KpirView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private KpirViewModel? Screen => Model.Kpir;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen?.DocumentToOpen is null) return;
        e.Handled = true;
        OpenDocument();
    }

    // ADR-082 §8: spis z natury z listy — dwukrotne kliknięcie albo Ctrl+O.
    private void InventoryDoubleTapped(object? s, TappedEventArgs e) { if (Screen is { CanOpenInventory: true } k) Run(k.OpenInventory); }

    private void InventoryKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen is not { CanOpenInventory: true } k) return;
        e.Handled = true;
        Run(k.OpenInventory);
    }

    private void OpenDocument()
    {
        if (Screen?.DocumentToOpen is { } id) Run(() => Model.OpenDocumentFromKpir(id));
    }
}
