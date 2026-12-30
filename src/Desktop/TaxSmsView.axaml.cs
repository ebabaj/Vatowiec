using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-105 §2: panel „Wyślij SMS do właściciela”; logika w TaxSmsViewModel.
public partial class TaxSmsView : UserControl
{
    public TaxSmsView() => InitializeComponent();

    private MainViewModel? Main => this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel;
    private void Run(Func<TaxSmsViewModel, Task> action)
    {
        if (DataContext is TaxSmsViewModel model) UiActions.Run(() => action(model), error => Main?.ReportUnexpectedError(error));
    }
    private void CheckClick(object? s, RoutedEventArgs e) => Run(x => x.Check());
    private void SendClick(object? s, RoutedEventArgs e) => Run(x => x.Send());
    private void CancelClick(object? s, RoutedEventArgs e) { if (s is Control { DataContext: TaxSmsLine line }) Run(x => x.Cancel(line)); }
    private void OwnerClick(object? s, RoutedEventArgs e) => Run(x => x.OpenOwnerContact());
    private void CloseClick(object? s, RoutedEventArgs e) => Main?.TaxCalendar?.CloseSms();
}
