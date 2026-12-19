using Avalonia.Controls;

namespace Vatowiec.Desktop;

// ADR-080: IMPORTY → „Import ze starego VATowca”. Operacje są w kolumnie po prawej (MainViewModel.LegacyImportOperations).
public partial class LegacyImportView : UserControl
{
    public LegacyImportView() => InitializeComponent();
}
