using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-100: RAPORTY → „Terminy podatkowe”. Operacje są w kolumnie po prawej (MainViewModel.TaxCalendarOperations); Ctrl+O i podwójne kliknięcie
// otwierają ekran, na którym załatwia się termin.
public partial class TaxCalendarView : UserControl
{
    public TaxCalendarView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Model.OpenTaxDeadline();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e)) return;
        e.Handled = true;
        Model.OpenTaxDeadline();
    }
}
