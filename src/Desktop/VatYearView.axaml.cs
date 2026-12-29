using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-108: RAPORTY → „Zestawienie roczne VAT”. Operacje są w kolumnie po prawej (MainViewModel.VatYearOperations); Ctrl+O i podwójne kliknięcie otwierają rejestr sprzedaży okresu.
public partial class VatYearView : UserControl
{
    public VatYearView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Model.OpenVatYearRegister(VatRegisterSides.Sale);

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e)) return;
        e.Handled = true;
        Model.OpenVatYearRegister(VatRegisterSides.Sale);
    }
}
