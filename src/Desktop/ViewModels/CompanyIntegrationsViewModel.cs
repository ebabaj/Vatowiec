using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Ustawienia firmy → Integracje zewnętrzne: klucz DataPort (ADR-022), token FakturaXL (ADR-053) i ustawienia KSeF
// (ADR-055) jednej firmy. Stabilizacja 3 (§12 krok 8): wydzielony z MainViewModel; nawigacja ekranu ustawień firmy
// i sekcja „Podatki” (CompanyTaxSettingsViewModel) zostają osobno. Model zna identyfikator swojej firmy i odrzuca
// odpowiedź API dotyczącą innej firmy (502), jak dotąd.
public sealed class CompanyIntegrationsViewModel(
    IVatowiecApiClient api, Guid companyId, ScreenHost host, Func<bool> isOpen, Func<Guid?> currentCompanyId,
    Func<bool> hasIntegrationsRight) : INotifyPropertyChanged
{
    public static readonly TextChoice[] KsefEnvironments =
        [new("Production", "Produkcyjne (api.ksef.mf.gov.pl)"), new("Demo", "Przedprodukcyjne DEMO"), new("Test", "Testowe TEST")];

    private DataPortConfigurationResponse? dataPortConfiguration;
    private bool confirmDataPortDelete;
    private FakturaXlConfigurationResponse? fakturaXlConfiguration;
    private bool confirmFakturaXlDelete;
    private KsefSettingsResponse? ksefSettings;
    private TextChoice ksefEnvironment = KsefEnvironments[0];
    private string ksefInterval = "60", ksefDownloadFrom = "2026-02-01";
    private bool ksefEnabled, confirmKsefDelete;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool IsCurrent => currentCompanyId() != null && isOpen();

    // ---- DataPort ----
    public bool CanManageCompanyIntegrations => isOpen() && !host.IsBusy() && dataPortConfiguration != null && hasIntegrationsRight();
    public bool CanDeleteDataPortKey => CanManageCompanyIntegrations && dataPortConfiguration?.IsConfigured == true;
    public bool ConfirmDataPortDelete => confirmDataPortDelete;
    public string DataPortStatus => dataPortConfiguration == null ? "Stan niepobrany" : dataPortConfiguration.IsConfigured ? "Skonfigurowano" : "Nie skonfigurowano";
    public string DataPortPermission => hasIntegrationsRight()
        ? "Możesz zapisać, zastąpić lub usunąć klucz tej firmy." : "Zmiana klucza wymaga uprawnienia administratora firmy. Dostęp tylko do stanu konfiguracji.";

    // Odczyt stanu wszystkich integracji (otwarcie i odświeżenie ustawień firmy w MainViewModel, w ramach jego Run).
    internal async Task Load()
    {
        if (!IsCurrent) return;
        dataPortConfiguration = null;
        AcceptDataPortStatus(await api.DataPortConfiguration(companyId));
        await ReadFakturaXlStatus();
        await ReadKsefStatus();
    }

    private void Ensure(Guid responseCompanyId, string what)
    {
        if (currentCompanyId() != companyId || responseCompanyId != companyId) throw new ApiException(502, $"API zwróciło {what} innej firmy. Odmowa wyświetlenia.");
    }

    private void AcceptDataPortStatus(DataPortConfigurationResponse value)
    {
        Ensure(value.CompanyId, "konfigurację");
        dataPortConfiguration = value;
        confirmDataPortDelete = false;
    }

    public Task SaveDataPortKey(string key)
    {
        if (!CanManageCompanyIntegrations || dataPortConfiguration == null) return Task.CompletedTask;
        return host.Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Wpisz nowy klucz API DataPort.");
            AcceptDataPortStatus(await api.SaveDataPortKey(companyId, new() { ApiKey = key, RowVersion = dataPortConfiguration.RowVersion }));
            host.Report("Zapisano zaszyfrowany klucz DataPort dla tej firmy. Nie wykonano zapytania do usługi.");
        });
    }

    public void RequestDataPortDelete() { if (CanDeleteDataPortKey) { confirmDataPortDelete = true; host.ChangedAll(); } }
    public void CancelDataPortDelete() { confirmDataPortDelete = false; host.ChangedAll(); }

    public Task DeleteDataPortKey()
    {
        if (!CanDeleteDataPortKey || !confirmDataPortDelete) return Task.CompletedTask;
        return host.Run(async () =>
        {
            AcceptDataPortStatus(await api.DeleteDataPortKey(companyId, new(dataPortConfiguration!.RowVersion, true)));
            host.Report("Usunięto klucz DataPort tej firmy.");
        });
    }

    // ---- FakturaXL ----
    public bool CanManageFakturaXl => isOpen() && !host.IsBusy() && fakturaXlConfiguration != null && hasIntegrationsRight();
    public bool CanDeleteFakturaXlToken => CanManageFakturaXl && fakturaXlConfiguration?.IsConfigured == true;
    public bool ConfirmFakturaXlDelete => confirmFakturaXlDelete;
    public string FakturaXlStatus => fakturaXlConfiguration == null ? "Stan niepobrany" : fakturaXlConfiguration.IsConfigured ? "Token zapisany" : "Brak tokenu";

    private async Task ReadFakturaXlStatus()
    {
        if (!IsCurrent) return;
        fakturaXlConfiguration = null; confirmFakturaXlDelete = false;
        try { AcceptFakturaXlStatus(await api.FakturaXlConfiguration(companyId)); }
        catch (NotSupportedException) { }
    }

    private void AcceptFakturaXlStatus(FakturaXlConfigurationResponse value)
    {
        Ensure(value.CompanyId, "konfigurację");
        fakturaXlConfiguration = value; confirmFakturaXlDelete = false;
    }

    public Task SaveFakturaXlToken(string token)
    {
        if (!CanManageFakturaXl) return Task.CompletedTask;
        return host.Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(token)) throw new ArgumentException("Wpisz token API z ustawień konta FakturaXL.");
            AcceptFakturaXlStatus(await api.SaveFakturaXlToken(companyId, new() { Token = token, RowVersion = fakturaXlConfiguration!.RowVersion }));
            host.Report("Zapisano zaszyfrowany token FakturaXL dla tej firmy. Nie wykonano zapytania do FakturaXL.");
        });
    }

    public void RequestFakturaXlDelete() { if (CanDeleteFakturaXlToken) { confirmFakturaXlDelete = true; host.ChangedAll(); } }
    public void CancelFakturaXlDelete() { confirmFakturaXlDelete = false; host.ChangedAll(); }

    public Task DeleteFakturaXlToken()
    {
        if (!CanDeleteFakturaXlToken || !confirmFakturaXlDelete) return Task.CompletedTask;
        return host.Run(async () =>
        {
            AcceptFakturaXlStatus(await api.DeleteFakturaXlToken(companyId, new(fakturaXlConfiguration!.RowVersion, true)));
            host.Report("Usunięto token FakturaXL tej firmy.");
        });
    }

    // ---- KSeF ----
    public bool CanManageKsef => isOpen() && !host.IsBusy() && ksefSettings != null && hasIntegrationsRight();
    public bool CanDeleteKsefToken => CanManageKsef && ksefSettings?.TokenConfigured == true;
    public bool ConfirmKsefDelete => confirmKsefDelete;
    public TextChoice KsefEnvironment { get => ksefEnvironment; set { ksefEnvironment = value ?? KsefEnvironments[0]; Changed(); } }
    public string KsefInterval { get => ksefInterval; set { ksefInterval = value; Changed(); } }
    public bool KsefEnabled { get => ksefEnabled; set { ksefEnabled = value; Changed(); } }
    public string KsefDownloadFrom { get => ksefDownloadFrom; set { ksefDownloadFrom = value; Changed(); } }

    public string KsefStatus
    {
        get
        {
            if (ksefSettings is not { } s) return "Stan niepobrany";
            var local = CultureInfo.GetCultureInfo("pl-PL");
            string When(DateTimeOffset? value) => value is { } v ? v.ToLocalTime().ToString("yyyy-MM-dd HH:mm", local) : "—";
            var lines = new List<string>
            {
                s.TokenConfigured ? $"Token zapisany {When(s.TokenSavedAtUtc)} · środowisko {KsefText.Environment(s.Environment)}" : "Brak tokenu KSeF",
                s.IsEnabled ? $"Pobieranie automatyczne co {s.IntervalMinutes} min · następne: {When(s.NextRunAtUtc)}" : "Pobieranie automatyczne wyłączone"
            };
            if (s.LastDownload is { } d)
                lines.Add($"Ostatnie pobranie: {When(d.FinishedAtUtc ?? d.RequestedAtUtc)} — {KsefText.Status(d.Status)}" +
                    (d.Status == "Done" ? $" (sprzedaż {d.SalesCount ?? 0}, koszty {d.CostsCount ?? 0})" : "") + (d.ErrorText is { } e ? $": {e}" : ""));
            if (!s.ServiceReady) lines.Add("Usługa VATowiec Operations nie przygotowała jeszcze klucza — uruchom usługę, zanim zapiszesz token.");
            return string.Join(Environment.NewLine, lines);
        }
    }

    private async Task ReadKsefStatus()
    {
        if (!IsCurrent) return;
        ksefSettings = null; confirmKsefDelete = false;
        try { AcceptKsefSettings(await api.KsefSettings(companyId)); }
        catch (NotSupportedException) { }
    }

    private void AcceptKsefSettings(KsefSettingsResponse value)
    {
        Ensure(value.CompanyId, "ustawienia");
        ksefSettings = value; confirmKsefDelete = false;
        ksefEnvironment = KsefEnvironments.FirstOrDefault(x => x.Code == value.Environment) ?? KsefEnvironments[0];
        ksefInterval = value.IntervalMinutes.ToString(CultureInfo.InvariantCulture);
        ksefEnabled = value.IsEnabled;
        ksefDownloadFrom = value.DownloadFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    }

    public Task SaveKsefSettings(string? token)
    {
        if (!CanManageKsef) return Task.CompletedTask;
        return host.Run(async () =>
        {
            if (!int.TryParse(ksefInterval.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var interval))
                throw new ArgumentException("Podaj co ile minut pobierać faktury (15–1440).");
            DateOnly? from = null;
            if (!string.IsNullOrWhiteSpace(ksefDownloadFrom))
            {
                if (!DateOnly.TryParseExact(ksefDownloadFrom.Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                    throw new ArgumentException("Data „pobieraj od” w postaci RRRR-MM-DD, np. 2026-02-01.");
                from = d;
            }
            var hadToken = ksefSettings!.TokenConfigured;
            AcceptKsefSettings(await api.SaveKsefSettings(companyId, new SaveKsefSettingsRequest(ksefEnvironment.Code!,
                string.IsNullOrWhiteSpace(token) ? null : token, interval, ksefEnabled, from, ksefSettings.RowVersion)));
            host.Report(!string.IsNullOrWhiteSpace(token) ? "Zapisano zaszyfrowany token KSeF i ustawienia. Pierwsze pobranie wykona usługa Operations w ciągu kilku sekund."
                : hadToken ? "Zapisano ustawienia KSeF." : "Zapisano ustawienia KSeF. Pobieranie ruszy po wpisaniu tokenu.");
        });
    }

    public void RequestKsefDelete() { if (CanDeleteKsefToken) { confirmKsefDelete = true; host.ChangedAll(); } }
    public void CancelKsefDelete() { confirmKsefDelete = false; host.ChangedAll(); }

    public Task DeleteKsefToken()
    {
        if (!CanDeleteKsefToken || !confirmKsefDelete) return Task.CompletedTask;
        return host.Run(async () =>
        {
            AcceptKsefSettings(await api.DeleteKsefToken(companyId, new(ksefSettings!.RowVersion, true)));
            host.Report("Usunięto token KSeF tej firmy. Faktury w skrzynce zostają.");
        });
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    internal void Refresh() => Changed(string.Empty);
}
