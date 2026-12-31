using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-048: Ustawienia instalacji → Kursy NBP.
public partial class ExchangeRateAdministrationView : UserControl
{
    public ExchangeRateAdministrationView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void NextHistoryClick(object? s, RoutedEventArgs e) => Run(() => Model.NextExchangeRateHistory());
    private void PreviousHistoryClick(object? s, RoutedEventArgs e) => Run(() => Model.PreviousExchangeRateHistory());
}
