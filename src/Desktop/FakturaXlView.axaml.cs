using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-053: DOKUMENTY → FakturaXL.
public partial class FakturaXlView : UserControl
{
    public FakturaXlView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private FakturaXlViewModel? Screen => Model.FakturaXl;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void FetchClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Fetch() ?? Task.CompletedTask);
    private void RefreshClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Refresh() ?? Task.CompletedTask);
    private void SaveClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Save() ?? Task.CompletedTask);
    private void LoadKsefClick(object? s, RoutedEventArgs e) => Run(() => Screen?.LoadKsef() ?? Task.CompletedTask);
    private void AddToCostsClick(object? s, RoutedEventArgs e) =>
        Run(() => s is Control { DataContext: FakturaXlKsefRow row } && Screen is { } screen ? screen.AddToCosts(row) : Task.CompletedTask);
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();
}
