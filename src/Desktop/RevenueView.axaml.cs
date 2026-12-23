using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-085 §5: DOKUMENTY → Ewidencja przychodów. Operacje są w kolumnie po prawej (MainViewModel.RevenueOperations); tu zostaje
// otwieranie dokumentu z wiersza (dwukrotne kliknięcie albo Ctrl+O) i przyciski panelu wpisu bez dokumentu.
public partial class RevenueView : UserControl
{
    public RevenueView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private RevenueViewModel? Screen => Model.Revenue;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen?.DocumentToOpen is null) return;
        e.Handled = true;
        OpenDocument();
    }

    private void OpenDocument()
    {
        if (Screen?.DocumentToOpen is { } id) Run(() => Model.OpenDocumentFromRevenue(id));
    }

    private void AddClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Add() ?? Task.CompletedTask);
    private void CancelClick(object? s, RoutedEventArgs e) => Screen?.CancelAdding();
}
