using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-105 §4: Ustawienia firmy → SMS; logika w CompanySmsSettingsViewModel.
public partial class CompanySmsSettingsView : UserControl
{
    public CompanySmsSettingsView() => InitializeComponent();

    private CompanySmsSettingsViewModel? Model => DataContext as CompanySmsSettingsViewModel;
    private void Run(Func<CompanySmsSettingsViewModel, Task> action)
    {
        if (Model is { } model) UiActions.Run(() => action(model), error => (this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel)?.ReportUnexpectedError(error));
    }

    private void SaveClick(object? s, RoutedEventArgs e) => Run(x => x.Save());
    private void SampleClick(object? s, RoutedEventArgs e) => Run(x => x.ShowSample());
    private void AddTemplateClick(object? s, RoutedEventArgs e) => Model?.AddTemplate();
    private void RemoveTemplateClick(object? s, RoutedEventArgs e) => Model?.RemoveTemplate();
    private void AddVariableClick(object? s, RoutedEventArgs e) => Model?.AddVariable();
    private void RemoveVariableClick(object? s, RoutedEventArgs e) { if ((s as Control)?.DataContext is SmsItemRow row) Model?.RemoveVariable(row); }

    // W miejscu kursora, jak wpisane z klawiatury.
    private void InsertClick(object? s, RoutedEventArgs e)
    {
        if ((s as Control)?.DataContext is not SmsSnippet snippet || Model is not { CanEditTemplate: true, Current: { } template }) return;
        var at = Math.Clamp(ContentInput.CaretIndex, 0, template.Content.Length);
        template.Content = template.Content.Insert(at, snippet.Text);
        ContentInput.Focus();
        ContentInput.CaretIndex = at + snippet.Text.Length;
    }
}
