using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-082 §5: DOKUMENTY → Księga przychodów i rozchodów. Operacje są w kolumnie po prawej (MainViewModel.KpirOperations);
// tu zostaje tylko otwieranie dokumentu z wiersza — dwukrotne kliknięcie albo Enter.
public partial class KpirView : UserControl
{
    public KpirView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private KpirViewModel? Screen => Model.Kpir;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Screen?.DocumentToOpen is null) return;
        e.Handled = true;
        OpenDocument();
    }

    private void OpenDocument()
    {
        if (Screen?.DocumentToOpen is { } id) Run(() => Model.OpenDocumentFromKpir(id));
    }
}
