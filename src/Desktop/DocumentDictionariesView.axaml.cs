using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-049: SŁOWNIKI → Słowniki dokumentów, KARTOTEKI → Towary i usługi. ADR-079 §10: operacje ekranu są w kolumnie po prawej
// (MainViewModel.DictionaryOperations); tu zostaje klawiatura i mysz tabeli oraz Enter w polu szukania.
public partial class DocumentDictionariesView : UserControl
{
    public DocumentDictionariesView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private DocumentDictionariesViewModel? Screen => Model.DocumentDictionaries;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void FilterKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        e.Handled = true;
        Run(() => Screen?.Search() ?? Task.CompletedTask);
    }
    private void OpenSeriesClick(object? s, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if ((s as Control)?.DataContext is DictionaryField field) Run(() => Screen?.OpenSeries(field) ?? Task.CompletedTask);
    }
    private void RowDoubleTapped(object? s, TappedEventArgs e) => Screen?.Open();
    // ADR-057: Ctrl+O na wierszu otwiera wpis.
    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen?.CanOpen != true) return;
        e.Handled = true;
        Screen.Open();
    }
}
