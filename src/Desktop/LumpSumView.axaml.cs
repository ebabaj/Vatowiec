using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-085 §5: DOKUMENTY → Ryczałt. Operacje ekranu są w kolumnie po prawej (MainViewModel.LumpSumOperations); tu zostają tylko
// przyciski paneli jednego wpisu i ustawień roku.
public partial class LumpSumView : UserControl
{
    public LumpSumView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void AddClick(object? s, RoutedEventArgs e) => Run(() => Model.LumpSum?.Add() ?? Task.CompletedTask);
    private void CancelClick(object? s, RoutedEventArgs e) => Model.LumpSum?.CancelAdding();
    private void SaveChoiceClick(object? s, RoutedEventArgs e) => Run(() => Model.LumpSum?.SaveChoice() ?? Task.CompletedTask);
    private void CancelChoiceClick(object? s, RoutedEventArgs e) => Model.LumpSum?.CancelChoosing();
}
