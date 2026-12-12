using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-033: Ustawienia instalacji → Użytkownicy i uprawnienia. ADR-079 §10: operacje ekranu są w kolumnie po prawej
// (MainViewModel.UserOperations); tu zostaje wybór konta, szukanie, przywrócenie usuniętego konta i stronicowanie historii.
public partial class UserAdministrationView : UserControl
{
    public UserAdministrationView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private UsersViewModel? Users => Model.Users;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));
    private void UserSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || Model.IsBusy || e.AddedItems.OfType<UserSummary>().FirstOrDefault() is not { } clicked || Users is not { } users) return;
        users.SelectedAdminUser = clicked;
        // Restore the visible row when the dirty-draft guard defers/rejects a switch.
        list.SetCurrentValue(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, users.SelectedAdminUser);
    }
    private void SearchKeyDown(object? s, KeyEventArgs e) => Run(async () => { if (e.Key == Key.Enter && Users is { } users) { e.Handled = true; await users.SearchAdminUsers(); } });
    private void HistoryClick(object? s, RoutedEventArgs e) => Run(() => Users?.LoadAdminHistory() ?? Task.CompletedTask);
    private void HistoryPreviousClick(object? s, RoutedEventArgs e) => Run(() => Users?.LoadAdminHistory(-1) ?? Task.CompletedTask);
    private void HistoryNextClick(object? s, RoutedEventArgs e) => Run(() => Users?.LoadAdminHistory(1) ?? Task.CompletedTask);
    private void RestoreSameClick(object? s, RoutedEventArgs e) => Run(() => Model.RestoreUser(false));
    private void ReuseLoginClick(object? s, RoutedEventArgs e) => Run(() => Model.RestoreUser(true));
}
