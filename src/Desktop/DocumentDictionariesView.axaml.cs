using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-049: SŁOWNIKI → Słowniki dokumentów, KARTOTEKI → Towary i usługi.
public partial class DocumentDictionariesView : UserControl
{
    public DocumentDictionariesView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private DocumentDictionariesViewModel? Screen => Model.DocumentDictionaries;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void SearchClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Search() ?? Task.CompletedTask);
    private void NewClick(object? s, RoutedEventArgs e) => Screen?.New();
    private void OpenClick(object? s, RoutedEventArgs e) => Screen?.Open();
    private void RowDoubleTapped(object? s, TappedEventArgs e) => Screen?.Open();
    // ADR-057: Enter na wierszu otwiera wpis.
    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Screen?.CanOpen != true) return;
        e.Handled = true;
        Screen.Open();
    }
    private void SaveClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Save() ?? Task.CompletedTask);
    private void CancelClick(object? s, RoutedEventArgs e) => Model.CancelDictionaryEntry();
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();
}
