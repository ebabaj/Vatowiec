using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-086 §5: Ustawienia instalacji → Reguły podatkowe. Operacje są w kolumnie po prawej (MainViewModel.TaxRuleOperations); tu zostaje
// otwieranie zestawu z wiersza (dwukrotne kliknięcie albo Ctrl+O) i przycisk próbnego przeliczenia przy wyborze firmy i roku.
public partial class TaxRulesView : UserControl
{
    public TaxRulesView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private TaxRulesViewModel? Screen => Model.TaxRules;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));

    private void RowsDoubleTapped(object? s, TappedEventArgs e) => Open();

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen is not { IsList: true }) return;
        e.Handled = true;
        Open();
    }

    private void Open()
    {
        if (Screen is { IsList: true } screen) Run(screen.Open);
    }

    private void TryClick(object? s, RoutedEventArgs e) => Run(() => Screen?.Try() ?? Task.CompletedTask);
}
