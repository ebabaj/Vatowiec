using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-095 §3.9: „Uzupełnij kurs” dla zaznaczonych dokumentów; logika w DocumentRatesViewModel.
public partial class DocumentRatesView : UserControl
{
    private DocumentRatesViewModel? watched;

    public DocumentRatesView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) =>
        {
            if (watched is { } old) old.SaveFocusRequested -= FocusSave;
            watched = DataContext as DocumentRatesViewModel;
            if (watched is { } model) model.SaveFocusRequested += FocusSave;
        };
    }

    // Po zakończeniu działania okna (w jego trakcie przyciski są nieaktywne).
    private void FocusSave() => Dispatcher.UIThread.Post(() => SaveButton.Focus(NavigationMethod.Tab), DispatcherPriority.Background);

    private MainViewModel? Main => this.FindAncestorOfType<MainWindow>()?.DataContext as MainViewModel;
    private void Run(Func<DocumentRatesViewModel, Task> action)
    {
        if (DataContext is DocumentRatesViewModel model) UiActions.Run(() => action(model), error => Main?.ReportUnexpectedError(error));
    }
    private void CheckClick(object? s, RoutedEventArgs e) => Run(x => x.Check());
    private void SaveClick(object? s, RoutedEventArgs e) => Run(x => x.Save());
    private void CloseClick(object? s, RoutedEventArgs e) => Main?.Documents?.ClosePanel();
}
