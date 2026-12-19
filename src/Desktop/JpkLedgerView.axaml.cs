using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-088: RAPORTY → „Pliki JPK: księga, ryczałt, środki trwałe”. Operacje są w kolumnie po prawej (MainViewModel.JpkLedgerOperations);
// Enter i podwójne kliknięcie uwagi otwierają wpis albo kartę środka.
public partial class JpkLedgerView : UserControl
{
    public JpkLedgerView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Model.OpenJpkLedgerTarget();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Model.OpenJpkLedgerTarget();
    }
}
