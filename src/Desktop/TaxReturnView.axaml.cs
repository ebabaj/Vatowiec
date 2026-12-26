using Avalonia.Controls;

namespace Vatowiec.Desktop;

// ADR-103: RAPORTY → „Zeznania roczne”. Operacje są w kolumnie po prawej (MainViewModel.TaxReturnOperations), wartości wpisuje się w komórkach.
public partial class TaxReturnView : UserControl
{
    public TaxReturnView() => InitializeComponent();
}
