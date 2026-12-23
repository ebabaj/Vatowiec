using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-087: DOKUMENTY → Środki trwałe. Operacje ekranu są w kolumnie po prawej (MainViewModel.AssetOperations); tu zostają Ctrl+O na wierszu,
// wybór miesiąca odpisów, stawki z Wykazu i przyciski paneli jednego zdarzenia albo korekty.
public partial class AssetsView : UserControl
{
    public AssetsView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private AssetsViewModel? Screen => Model.Assets;
    private AssetEditor? Card => Screen?.Card;
    private void Run(Func<Task>? action) { if (action is not null) UiActions.Run(action, error => Model.ReportUnexpectedError(error)); }

    private void RowsDoubleTapped(object? s, TappedEventArgs e) { if (Screen is { IsCard: false } screen) Run(screen.Enter); }

    private void RowsKeyDown(object? s, KeyEventArgs e)
    {
        if (!TableKeys.IsOpen(e) || Screen is not { IsCard: false } screen) return;
        e.Handled = true;
        Run(screen.Enter);
    }

    private void PreviousMonthClick(object? s, RoutedEventArgs e) => Run(() => Screen?.MoveMonth(-1) ?? Task.CompletedTask);
    private void NextMonthClick(object? s, RoutedEventArgs e) => Run(() => Screen?.MoveMonth(1) ?? Task.CompletedTask);
    private void MonthKeyDown(object? s, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || Screen is not { } screen) return;
        e.Handled = true;
        Run(screen.ShowMonth);
    }

    private void RateClick(object? s, RoutedEventArgs e) { if ((s as Control)?.DataContext is TaxRuleRate rate) Card?.TakeRate(rate); }
    private void SaveEventClick(object? s, RoutedEventArgs e) => Run(Card is { } card ? card.AddEvent : null);
    private void CancelEventClick(object? s, RoutedEventArgs e) => Card?.CancelEvent();
    private void SaveCorrectionClick(object? s, RoutedEventArgs e) => Run(Card is { } card ? card.Correct : null);
    private void CancelCorrectionClick(object? s, RoutedEventArgs e) => Card?.CancelCorrection();
}
