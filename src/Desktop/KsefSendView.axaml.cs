using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-099 §4: panel „Wyślij do KSeF”; logika w KsefSendViewModel.
public partial class KsefSendView : UserControl
{
    public KsefSendView() => InitializeComponent();

    private MainViewModel? Main => this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel;
    private void Run(Func<KsefSendViewModel, Task> action)
    {
        if (DataContext is KsefSendViewModel model) UiActions.Run(() => action(model), error => Main?.ReportUnexpectedError(error));
    }
    private void Line(object? sender, Func<KsefSendViewModel, KsefSendLine, Task> action)
    {
        if ((sender as Control)?.DataContext is KsefSendLine line) Run(x => action(x, line));
    }
    private void CheckClick(object? s, RoutedEventArgs e) => Run(x => x.Check());
    private void SendClick(object? s, RoutedEventArgs e) => Run(x => x.Send());
    private void CloseClick(object? s, RoutedEventArgs e) => Main?.Documents?.ClosePanel();
    private void CloseSubmissionClick(object? s, RoutedEventArgs e) => Line(s, (x, line) => x.Close(line));
    private void UpoClick(object? s, RoutedEventArgs e) => Line(s, (x, line) => x.SaveUpo(line, Main?.CurrentCompany ?? ""));
}
