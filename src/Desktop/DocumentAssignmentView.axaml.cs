using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-092 §4.7: „Przypisz kategorie” dla zaznaczonych dokumentów; logika w DocumentAssignmentViewModel.
public partial class DocumentAssignmentView : UserControl
{
    private DocumentAssignmentViewModel? watched;

    public DocumentAssignmentView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (watched is { } old) { old.FieldsFocusRequested -= FocusFields; old.SaveFocusRequested -= FocusSave; }
            watched = DataContext as DocumentAssignmentViewModel;
            if (watched is { } model) { model.FieldsFocusRequested += FocusFields; model.SaveFocusRequested += FocusSave; }
        };
    }

    // Po zakończeniu działania okna (w jego trakcie przyciski są nieaktywne).
    private void FocusFields() => Dispatcher.UIThread.Post(() => FirstField.Focus(NavigationMethod.Tab), DispatcherPriority.Background);
    private void FocusSave() => Dispatcher.UIThread.Post(() => SaveButton.Focus(NavigationMethod.Tab), DispatcherPriority.Background);

    private void Run(Func<DocumentAssignmentViewModel, Task> action)
    {
        if (DataContext is DocumentAssignmentViewModel model)
            UiActions.Run(() => action(model), error => (this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel)?.ReportUnexpectedError(error));
    }
    private void CheckClick(object? s, RoutedEventArgs e) => Run(x => x.Check());
    private void SaveClick(object? s, RoutedEventArgs e) => Run(x => x.Save());
}
