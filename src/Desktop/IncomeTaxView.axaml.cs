using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-084 §7: DOKUMENTY → Zaliczki na podatek dochodowy. Operacje ekranu są w kolumnie po prawej (MainViewModel.IncomeTaxOperations);
// tu zostają tylko przyciski panelu dodawania jednego wpisu.
public partial class IncomeTaxView : UserControl
{
    public IncomeTaxView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void AddClick(object? s, RoutedEventArgs e) => Run(() => Model.IncomeTax?.Add() ?? Task.CompletedTask);
    private void CancelClick(object? s, RoutedEventArgs e) => Model.IncomeTax?.CancelAdding();
}
