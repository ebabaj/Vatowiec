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

    // ADR-090: zakładka do opisu miejsca w zgłoszeniu. Zdarzenie dochodzi też z list wewnątrz zakładki — liczą się tylko same zakładki.
    private void TabSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, sender) && sender is TabControl { SelectedItem: TabItem tab }) Model?.RememberReportTab(nameof(ActiveScreen.PrintTemplates), tab.Header as string);
    }

    private void FooterClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        UiActions.Run(async () => { if (Model is { } model && sender is CheckBox box) await model.SetPrintFooter(box.IsChecked == true); }, error => Model?.ReportUnexpectedError(error));

    private void KindSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (e.AddedItems.Count == 1 && e.AddedItems[0] is PrintTemplateSummary kind) Model?.SelectPrintTemplate(kind.Code);
    }
}
