using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-075: RAPORTY → „Plik JPK_VAT”.
public partial class JpkVatFileView : UserControl
{
    public JpkVatFileView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private JpkVatFileViewModel? Screen => Model.JpkVat;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void LoadClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Load() ?? Task.CompletedTask);
    private void RecalculateClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Recalculate() ?? Task.CompletedTask);
    private void GenerateClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Generate() ?? Task.CompletedTask);
    private void ReplaceClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Replace() ?? Task.CompletedTask);
    private void CancelReplaceClick(object? s, RoutedEventArgs e) => Screen?.CancelReplace();
    private void HtmlClick(object? s, RoutedEventArgs e) => Screen?.OpenHtml();
    private void FolderClick(object? s, RoutedEventArgs e) => Screen?.OpenFolder();
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseDocumentArea();
}
