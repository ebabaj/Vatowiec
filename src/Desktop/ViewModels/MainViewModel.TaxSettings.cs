namespace Vatowiec.Desktop.ViewModels;

// ADR-067 §3.3: Ustawienia firmy → Podatki — logika w CompanyTaxSettingsViewModel (stabilizacja 3, przegląd §4.1).
// Okno przekazuje wykonanie operacji, komunikat, widoczność ekranu ustawień firmy i zajętość; odczyt przy otwarciu
// ustawień firmy, czyszczenie przy ich zamknięciu, zmianie firmy i końcu sesji.
public sealed partial class MainViewModel
{
    private CompanyTaxSettingsViewModel? taxSettings;
    public CompanyTaxSettingsViewModel TaxSettings => taxSettings ??= NewTaxSettings();
    private CompanyTaxSettingsViewModel NewTaxSettings()
    {
        var model = new CompanyTaxSettingsViewModel(Run, Report, () => IsDataPortSettings, () => busy);
        model.PropertyChanged += (_, _) => CompanySettingsChanged();
        return model;
    }

    private Task ReadTaxSettings() =>
        api == null || profile == null || !IsDataPortSettings ? Task.CompletedTask : TaxSettings.Read(api, profile.CompanyId);

    private void ResetTaxSettings() => taxSettings?.Reset();
}

// ADR-079 §13: Ustawienia firmy → Dokumenty (ta sama strona ustawień firmy, odczyt razem z parametrami podatkowymi).
public sealed partial class MainViewModel
{
    private CompanyDocumentSettingsViewModel? documentSettings;
    public CompanyDocumentSettingsViewModel DocumentSettings => documentSettings ??= NewDocumentSettings();
    private CompanyDocumentSettingsViewModel NewDocumentSettings()
    {
        var model = new CompanyDocumentSettingsViewModel(Run, Report, () => IsDataPortSettings, () => busy);
        model.PropertyChanged += (_, _) => CompanySettingsChanged();
        return model;
    }

    private Task ReadDocumentSettings() =>
        api == null || profile == null || !IsDataPortSettings ? Task.CompletedTask : DocumentSettings.Read(api, profile.CompanyId);

    private void ResetDocumentSettings() => documentSettings?.Reset();
}
