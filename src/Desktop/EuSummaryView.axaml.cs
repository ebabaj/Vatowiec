using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-096: RAPORTY → „VAT-UE”. Operacje są w kolumnie po prawej (MainViewModel.EuSummaryOperations); Ctrl+O i podwójne kliknięcie otwierają dokument.
public partial class EuSummaryView : UserControl
{
    public EuSummaryView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Model.OpenEuSummaryDocument();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e)) return;
        e.Handled = true;
        Model.OpenEuSummaryDocument();
    }
}
