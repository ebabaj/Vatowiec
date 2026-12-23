using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-092 §4.7 B: „Uzupełnij z kartoteki” dla zaznaczonych dokumentów; logika w DocumentCatalogViewModel.
public partial class DocumentCatalogView : UserControl
{
    private DocumentCatalogViewModel? watched;

    public DocumentCatalogView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (watched is { } old) old.SaveFocusRequested -= FocusSave;
            watched = DataContext as DocumentCatalogViewModel;
            if (watched is { } model) model.SaveFocusRequested += FocusSave;
        };
    }

    // Po zakończeniu działania okna (w jego trakcie przyciski są nieaktywne).
    private void FocusSave() => Dispatcher.UIThread.Post(() => SaveButton.Focus(NavigationMethod.Tab), DispatcherPriority.Background);

    private MainViewModel? Main => this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel;
    private void Run(Func<DocumentCatalogViewModel, Task> action)
    {
        if (DataContext is DocumentCatalogViewModel model) UiActions.Run(() => action(model), error => Main?.ReportUnexpectedError(error));
    }
    private void CheckClick(object? s, RoutedEventArgs e) => Run(x => x.Check());
    private void SaveClick(object? s, RoutedEventArgs e) => Run(x => x.Save());
    private void CloseClick(object? s, RoutedEventArgs e) => Main?.Documents?.CloseCatalog();
}
