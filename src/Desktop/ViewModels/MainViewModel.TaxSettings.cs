namespace Vatowiec.Desktop.ViewModels;

// ADR-067 §3.3: Ustawienia firmy → Podatki — logika w CompanyTaxSettingsViewModel (stabilizacja 3, przegląd §4.1).
// Okno przekazuje wykonanie operacji, komunikat, widoczność ekranu ustawień firmy i zajętość; odczyt przy otwarciu
// ustawień firmy, czyszczenie przy ich zamknięciu, zmianie firmy i końcu sesji.
public sealed partial class MainViewModel
{
    private CompanyTaxSettingsViewModel? taxSettings;
    public CompanyTaxSettingsViewModel TaxSettings => taxSettings ??= new(Run, Report, () => IsDataPortSettings, () => busy);

    private Task ReadTaxSettings() =>
        api == null || profile == null || !IsDataPortSettings ? Task.CompletedTask : TaxSettings.Read(api, profile.CompanyId);

    private void ResetTaxSettings() => taxSettings?.Reset();
}
