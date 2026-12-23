using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-069 §8, ADR-079 §10: DOKUMENTY → Rejestry VAT. Operacje są w kolumnie po prawej (MainViewModel.VatRegisterOperations);
// tu zostaje tylko otwieranie dokumentu z wiersza — dwukrotne kliknięcie albo Ctrl+O.
public partial class VatRegistersView : UserControl
{
    public VatRegistersView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private VatRegistersViewModel? Screen => Model.VatRegisters;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => OpenDocument();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen?.DocumentToOpen is null) return;
        e.Handled = true;
        OpenDocument();
    }

    private void OpenDocument()
    {
        if (Screen?.DocumentToOpen is { } id) Run(() => Model.OpenDocumentFromVatRegisters(id));
    }
}
