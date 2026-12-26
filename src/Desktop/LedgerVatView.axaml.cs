using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-102: RAPORTY → „Księga a VAT”. Operacje są w kolumnie po prawej (MainViewModel.LedgerVatOperations); Ctrl+O i podwójne kliknięcie otwierają dokument.
public partial class LedgerVatView : UserControl
{
    public LedgerVatView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Model.OpenLedgerVatDocument();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e)) return;
        e.Handled = true;
        Model.OpenLedgerVatDocument();
    }
}
