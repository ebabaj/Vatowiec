using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-069 §8: DOKUMENTY → Rejestry VAT.
public partial class VatRegistersView : UserControl
{
    public VatRegistersView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private VatRegistersViewModel? Screen => Model.VatRegisters;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void ShowClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Show() ?? Task.CompletedTask);
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();
    private void WithdrawClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Withdraw() ?? Task.CompletedTask);
    private void OpenDocumentClick(object? s, RoutedEventArgs e) => OpenDocument();
    private void EntryDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();
    private void PendingDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();
    private void SelectAllClick(object? s, RoutedEventArgs e) => Screen?.SelectAllPending(true);
    private void SelectNoneClick(object? s, RoutedEventArgs e) => Screen?.SelectAllPending(false);
    private void RegisterSelectedClick(object? s, RoutedEventArgs e) => Run(() => Screen?.RegisterSelected() ?? Task.CompletedTask);
    private void ReviewSelectedClick(object? s, RoutedEventArgs e) => Run(() => Screen?.ReviewSelected() ?? Task.CompletedTask);
    private void SelectAllBadDebtsClick(object? s, RoutedEventArgs e) => Screen?.SelectAllBadDebts(true);
    private void SelectNoBadDebtsClick(object? s, RoutedEventArgs e) => Screen?.SelectAllBadDebts(false);
    private void ApplyBadDebtsClick(object? s, RoutedEventArgs e) => Run(() => Screen?.ApplyBadDebts() ?? Task.CompletedTask);

    private void OpenDocument()
    {
        if (Screen?.DocumentToOpen is { } id) Run(() => Model.OpenDocumentFromVatRegisters(id));
    }
}
