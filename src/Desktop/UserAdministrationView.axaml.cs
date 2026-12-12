using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

public partial class UserAdministrationView : UserControl
{
    public UserAdministrationView() => InitializeComponent();
    private MainViewModel Model => (MainViewModel)DataContext!;
    private UsersViewModel? Users => Model.Users;
    private void Run(Func<Task> action) => UiActions.Run(action, error => Model.ReportUnexpectedError(error));
    private Window Owner => (Window)TopLevel.GetTopLevel(this)!;
    private void UserSelectionChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (sender is not ListBox list || Model.IsBusy || e.AddedItems.OfType<UserSummary>().FirstOrDefault() is not { } clicked || Users is not { } users) return;
        users.SelectedAdminUser = clicked;
        // Restore the visible row when the dirty-draft guard defers/rejects a switch.
        list.SetCurrentValue(Avalonia.Controls.Primitives.SelectingItemsControl.SelectedItemProperty, users.SelectedAdminUser);
    }
    private void SearchClick(object? s, RoutedEventArgs e) => Run(() => Users?.SearchAdminUsers() ?? Task.CompletedTask);
    private void SearchKeyDown(object? s, KeyEventArgs e) => Run(async () => { if (e.Key == Key.Enter && Users is { } users) { e.Handled = true; await users.SearchAdminUsers(); } });
    private void BackClick(object? s, RoutedEventArgs e) => Model.CloseUsersSettings();
    private void RefreshClick(object? s, RoutedEventArgs e) => Run(() => Users?.RefreshAdminUser() ?? Task.CompletedTask);
    private void SaveClick(object? s, RoutedEventArgs e) => Run(() => Users?.SaveAdminUserAccess() ?? Task.CompletedTask);
    private void HistoryClick(object? s, RoutedEventArgs e) => Run(() => Users?.LoadAdminHistory() ?? Task.CompletedTask);
    private void HistoryPreviousClick(object? s, RoutedEventArgs e) => Run(() => Users?.LoadAdminHistory(-1) ?? Task.CompletedTask);
    private void HistoryNextClick(object? s, RoutedEventArgs e) => Run(() => Users?.LoadAdminHistory(1) ?? Task.CompletedTask);
    private void CreateClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Users is not { } users) return;
        var choice = await AdministrationDialogs.ChooseTemporaryPassword(Owner, "Utwórz konto", "Nowe konto: „" + users.NewUserName + "”.");
        if (choice == null) return;
        var result = await users.CreateAdminUser(choice.Password);
        if (result != null) await AdministrationDialogs.TemporaryPassword(Owner, result.User.User.UserName, result.TemporaryPassword, result.IsGenerated);
    });
    private void ResetClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Users is not { } users) return;
        var choice = await AdministrationDialogs.ChooseTemporaryPassword(Owner, "Resetuj hasło", "Zresetować hasło konta „" + users.AdminAccountName + "”? Dotychczasowe sesje przestaną działać.");
        if (choice == null) return;
        var result = await users.ResetAdminPassword(choice.Password);
        if (choice.Password == null && result is { IsGenerated: true })
            await AdministrationDialogs.TemporaryPassword(Owner, result.User.User.UserName, result.TemporaryPassword, result.IsGenerated);
    });
    private void BlockClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Users is not { } users) return;
        if (await AdministrationDialogs.Confirm(Owner, users.AdminBlockAction + " Konto: „" + users.AdminAccountName + "”. Dotychczasowe sesje zostaną unieważnione.")) await users.ToggleAdminBlock();
    });
    private void ArchiveClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Users is not { } users) return;
        if (await AdministrationDialogs.Confirm(Owner, "Usunąć logicznie użytkownika „" + users.AdminAccountName + "”? Wszystkie sesje, role i prawa do firm zostaną wyłączone. Tożsamość i historia pozostaną w archiwum."))
            await users.ArchiveAdminUser();
    });
    private async Task Restore(bool newPerson)
    {
        if (Users is not { } users) return;
        var action = newPerson ? "To nowa osoba — wykorzystaj login" : "To ta sama osoba — przywróć konto";
        var explanation = newPerson ? "Stara tożsamość pozostanie na zawsze w archiwum. Powstanie nowa osoba bez dawnych praw, haseł i sesji."
            : "Zachowasz oryginalną tożsamość i historię. Dawne uprawnienia nie zostaną przywrócone.";
        var choice = await AdministrationDialogs.ChooseTemporaryPassword(Owner, action, "Konto: „" + users.AdminAccountName + "”. " + explanation);
        if (choice == null) return;
        var result = await users.RestoreAdminUser(newPerson, choice.Password);
        if (choice.Password == null && result is { IsGenerated: true })
            await AdministrationDialogs.TemporaryPassword(Owner, result.User.User.DisplayName, result.TemporaryPassword);
    }
    private void RestoreSameClick(object? s, RoutedEventArgs e) => Run(() => Restore(false));
    private void ReuseLoginClick(object? s, RoutedEventArgs e) => Run(() => Restore(true));
    private void RoleClick(object? s, RoutedEventArgs e) => Run(async () =>
    {
        if (Users is not { } users) return;
        var text = users.AdministratorRole ? "Nadać rolę administratora instalacji" : "Odebrać rolę administratora instalacji";
        if (await AdministrationDialogs.Confirm(Owner, text + " użytkownikowi „" + users.AdminAccountName + "”? Jego dotychczasowe sesje zostaną unieważnione. Dostęp do firm pozostanie bez zmian."))
            await users.SaveAdministratorRole();
    });
}
