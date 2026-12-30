using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-105 §4: Ustawienia instalacji → SMS-fly; logika w SmsInstallationViewModel.
public partial class SmsInstallationView : UserControl
{
    public SmsInstallationView() => InitializeComponent();

    private void Run(Func<SmsInstallationViewModel, Task> action)
    {
        if (DataContext is SmsInstallationViewModel model) UiActions.Run(() => action(model), error => (this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel)?.ReportUnexpectedError(error));
    }
    // Wpisany klucz znika z pola od razu, także gdy zapis się nie uda.
    private string TakeKey() { var key = KeyInput.Text ?? ""; KeyInput.Text = ""; return key; }
    private void SaveClick(object? s, RoutedEventArgs e) { var key = TakeKey(); Run(x => x.Save(key)); }
    private void CheckClick(object? s, RoutedEventArgs e) => Run(x => x.Check());
    private void RefreshClick(object? s, RoutedEventArgs e) { TakeKey(); Run(x => x.RefreshState()); }
    private void RequestDeleteClick(object? s, RoutedEventArgs e) { TakeKey(); (DataContext as SmsInstallationViewModel)?.RequestDelete(); }
    private void CancelDeleteClick(object? s, RoutedEventArgs e) => (DataContext as SmsInstallationViewModel)?.CancelDelete();
    private void DeleteClick(object? s, RoutedEventArgs e) => Run(x => x.Delete());
}
