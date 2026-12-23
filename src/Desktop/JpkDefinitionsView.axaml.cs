using Avalonia.Controls;
using Avalonia.Input;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-089 §4: Ustawienia instalacji → Pliki JPK. Operacje są w kolumnie po prawej (MainViewModel.JpkDefinitionOperations); tu zostaje otwieranie
// definicji z wiersza (dwukrotne kliknięcie albo Ctrl+O).
public partial class JpkDefinitionsView : UserControl
{
    public JpkDefinitionsView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Open();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Model.JpkDefinitions is not { IsFileList: true }) return;
        e.Handled = true;
        Open();
    }

    private void Open()
    {
        if (Model.JpkDefinitions is { IsFileList: true } screen) UiActions.Run(screen.Open, error => Model.ReportUnexpectedError(error));
    }
}
