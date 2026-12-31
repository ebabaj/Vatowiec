using Avalonia.Controls;
using Avalonia.Interactivity;
using Vatowiec.Desktop.ViewModels;

namespace Vatowiec.Desktop;

// ADR-110: Ustawienia firmy — lista działów i formularz wybranego; operacje podaje MainViewModel.CompanySections, tu tylko przyciski przy treści.
public partial class CompanySettingsView : UserControl
{
    private string? section;

    public CompanySettingsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => { if (DataContext is MainViewModel model) model.PropertyChanged += (_, _) => FollowSection(model); };
    }

    internal TextBox[] SecretBoxes => [DataPortKeyInput, FakturaXlTokenInput, KsefTokenInput, KsefCertificatePassword];
    private MainViewModel Model => (MainViewModel)DataContext!;
    private void Run(Func<Task>? action) { if (action != null) UiActions.Run(action, Model.ReportUnexpectedError); }

    // Kolejny dział zaczyna się od góry.
    private void FollowSection(MainViewModel model)
    {
        if (!model.IsDataPortSettings || section == model.CompanySection) return;
        section = model.CompanySection;
        SectionScroll.ScrollToHome();
    }

    private void ConfirmTaxSettingsClick(object? sender, RoutedEventArgs e) => Run(Model.TaxSettings.Confirm);
    private void CancelInactiveTaxOfficeClick(object? sender, RoutedEventArgs e) => Model.TaxSettings.CancelInactiveTaxOffice();
    private void SaveTaxYearClick(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is TaxYearRow row) Run(() => Model.TaxSettings.SaveTaxYear(row)); }
    private void DeleteTaxYearClick(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is TaxYearRow row) Run(() => Model.TaxSettings.DeleteTaxYear(row)); }
    private void SaveVatDeductionProportionClick(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is VatDeductionProportionRow row) Run(() => Model.TaxSettings.SaveVatDeductionProportion(row)); }
    private void OpenPeriodClick(object? sender, RoutedEventArgs e) { if ((sender as Control)?.DataContext is ClosedPeriodRow row) Run(() => Model.TaxSettings.OpenPeriod(row)); }

    private void DeleteKsefCertificateClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyIntegrations is { } x ? x.DeleteKsefCertificate : null);
    private void CancelKsefCertificateDeleteClick(object? sender, RoutedEventArgs e) => Model.CompanyIntegrations?.CancelKsefCertificateDelete();
    private void DeleteKsefTokenClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyIntegrations is { } x ? x.DeleteKsefToken : null);
    private void CancelKsefDeleteClick(object? sender, RoutedEventArgs e) => Model.CompanyIntegrations?.CancelKsefDelete();
    private void DeleteFakturaXlTokenClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyIntegrations is { } x ? x.DeleteFakturaXlToken : null);
    private void CancelFakturaXlDeleteClick(object? sender, RoutedEventArgs e) => Model.CompanyIntegrations?.CancelFakturaXlDelete();
    private void DeleteDataPortKeyClick(object? sender, RoutedEventArgs e) => Run(Model.CompanyIntegrations is { } x ? x.DeleteDataPortKey : null);
    private void CancelDataPortDeleteClick(object? sender, RoutedEventArgs e) => Model.CompanyIntegrations?.CancelDataPortDelete();
    private void DataPortWebsiteClick(object? sender, RoutedEventArgs e)
    {
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("https://dataport.pl/api") { UseShellExecute = true }); }
        catch (System.ComponentModel.Win32Exception) { /* adres jest w dymku przycisku */ }
    }
}
