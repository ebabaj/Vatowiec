using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-110: Ustawienia instalacji — lista działów i formularz wybranego; operacje podaje MainViewModel.InstallationSections, tu tylko przyciski przy treści.
public partial class InstallationSettingsView : UserControl
{
    private string? section;

    public InstallationSettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (DataContext is MainViewModel model) model.PropertyChanged += (_, _) => FollowSection(model); };
    }

    internal TextBox[] SecretBoxes => [GusKeyInput, SmsKeyInput];
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void Run(Func<Task>? action) { if (action != null) UiActions.Run(action, Model.ReportUnexpectedError); }

    // Kolejny dział zaczyna się od góry.
    private void FollowSection(MainViewModel model)
    {
        if (!model.IsInstallationFrame || section == model.InstallationSection) return;
        section = model.InstallationSection;
        SectionScroll.ScrollToHome();
    }

    private void GusWebsiteClick(object? sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://api.stat.gov.pl/Home/RegonApi") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
    private void DeleteGusKeyClick(object? sender, RoutedEventArgs e) => Run(Model.InstallationSettings is { } x ? x.DeleteGusKey : null);
    private void CancelGusDeleteClick(object? sender, RoutedEventArgs e) => Model.InstallationSettings?.CancelGusDelete();
    private void DeleteSmsKeyClick(object? sender, RoutedEventArgs e) => Run(Model.InstallationSettings?.Sms is { } x ? x.Delete : null);
    private void CancelDeleteSmsKeyClick(object? sender, RoutedEventArgs e) => Model.InstallationSettings?.Sms.CancelDelete();
    private void ConfirmRestoreClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyOperationsScreen is { } x ? x.ConfirmRestore : null);
    private void CancelRestoreClick(object? sender, RoutedEventArgs e) => Model.CompanyOperationsScreen?.CancelRestoreConfirmation();
    private void ConfirmCompanyDeleteClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyOperationsScreen is { } x ? x.ConfirmCompanyDelete : null);
    private void CancelCompanyDeleteClick(object? sender, RoutedEventArgs e) => Model.CompanyOperationsScreen?.CancelCompanyDeleteConfirmation();
    private void CompanyOperationsPreviousClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyOperationsScreen is { } x ? () => x.RefreshCompanyOperations(-1) : null);
    private void CompanyOperationsNextClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyOperationsScreen is { } x ? () => x.RefreshCompanyOperations(1) : null);
    private void PolicyHistoryPreviousClick(object? sender, RoutedEventArgs e) => Run(Model.PasswordPolicyScreen is { } x ? () => x.LoadPolicyHistory(-1) : null);
    private void PolicyHistoryRefreshClick(object? sender, RoutedEventArgs e) => Run(Model.PasswordPolicyScreen is { } x ? () => x.LoadPolicyHistory(0) : null);
    private void PolicyHistoryNextClick(object? sender, RoutedEventArgs e) => Run(Model.PasswordPolicyScreen is { } x ? () => x.LoadPolicyHistory(1) : null);
}
