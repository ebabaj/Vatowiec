using Avalonia.Controls;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-083: Ustawienia instalacji → Wydruki. Operacje są w kolumnie po prawej (MainViewModel.PrintTemplateOperations);
// tu zostaje tylko wybór wydruku z listy.
public partial class PrintTemplatesView : UserControl
{
    public PrintTemplatesView() => InitializeComponent();
    private MainViewModel? Model => DataContext as MainViewModel;

    private void KindSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 1 && e.AddedItems[0] is PrintTemplateSummary kind) Model?.SelectPrintTemplate(kind.Code);
    }
}
