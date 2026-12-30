using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-105 §4: Ustawienia firmy → SMS; logika w CompanySmsSettingsViewModel.
public partial class CompanySmsSettingsView : UserControl
{
    public CompanySmsSettingsView() => InitializeComponent();

    private void SaveClick(object? s, RoutedEventArgs e)
    {
        if (DataContext is CompanySmsSettingsViewModel model) UiActions.Run(model.Save, error => (this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel)?.ReportUnexpectedError(error));
    }
}
