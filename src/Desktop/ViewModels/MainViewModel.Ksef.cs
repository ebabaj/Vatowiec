using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-055: Ustawienia firmy → Integracje zewnętrzne → KSeF oraz ekran DOKUMENTY → Faktury z KSeF (KsefViewModel).
public sealed partial class MainViewModel
{
    public static readonly TextChoice[] KsefEnvironments =
        [new("Production", "Produkcyjne (api.ksef.mf.gov.pl)"), new("Demo", "Przedprodukcyjne DEMO"), new("Test", "Testowe TEST")];
    private KsefSettingsResponse? ksefSettings;
    private TextChoice ksefEnvironment = KsefEnvironments[0];
    private string ksefInterval = "60", ksefDownloadFrom = "2026-02-01";
    private bool ksefEnabled, confirmKsefDelete;
    private KsefViewModel? ksef;

    public bool CanManageKsef => IsDataPortSettings && !busy && ksefSettings != null && selectedCompany?.Permissions.Contains("ManageCompanyIntegrations") == true;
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
        if (api == null || profile == null || !IsDataPortSettings) return;
        ksefSettings = null; confirmKsefDelete = false;
        try { AcceptKsefSettings(await api.KsefSettings(profile.CompanyId)); }
        catch (NotSupportedException) { }
    }

    private void AcceptKsefSettings(KsefSettingsResponse value)
    {
        if (profile == null || value.CompanyId != profile.CompanyId) throw new ApiException(502, "API zwróciło ustawienia innej firmy. Odmowa wyświetlenia.");
        ksefSettings = value; confirmKsefDelete = false;
        ksefEnvironment = KsefEnvironments.FirstOrDefault(x => x.Code == value.Environment) ?? KsefEnvironments[0];
        ksefInterval = value.IntervalMinutes.ToString(CultureInfo.InvariantCulture);
        ksefEnabled = value.IsEnabled;
        ksefDownloadFrom = value.DownloadFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
    }

    public Task SaveKsefSettings(string? token)
    {
        if (!CanManageKsef) return Task.CompletedTask;
        return Run(async () =>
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
            AcceptKsefSettings(await api!.SaveKsefSettings(profile!.CompanyId, new SaveKsefSettingsRequest(ksefEnvironment.Code!,
                string.IsNullOrWhiteSpace(token) ? null : token, interval, ksefEnabled, from, ksefSettings.RowVersion)));
            message = !string.IsNullOrWhiteSpace(token) ? "Zapisano zaszyfrowany token KSeF i ustawienia. Pierwsze pobranie wykona usługa Operations w ciągu kilku sekund."
                : hadToken ? "Zapisano ustawienia KSeF." : "Zapisano ustawienia KSeF. Pobieranie ruszy po wpisaniu tokenu.";
        });
    }

    public void RequestKsefDelete() { if (CanDeleteKsefToken) { confirmKsefDelete = true; ChangedAll(); } }
    public void CancelKsefDelete() { confirmKsefDelete = false; ChangedAll(); }

    public Task DeleteKsefToken()
    {
        if (!CanDeleteKsefToken || !confirmKsefDelete) return Task.CompletedTask;
        return Run(async () =>
        {
            AcceptKsefSettings(await api!.DeleteKsefToken(profile!.CompanyId, new(ksefSettings!.RowVersion, true)));
            message = "Usunięto token KSeF tej firmy. Faktury w skrzynce zostają.";
        });
    }

    // ---- DOKUMENTY → Faktury z KSeF ----
    public KsefViewModel? Ksef => ksef;
    public bool IsKsefScreen => IsWorkspace && ksef != null;

    public Task OpenKsef()
    {
        if (!CanViewDocuments || busy || api == null || selectedCompany == null) return Task.CompletedTask;
        if (HasUnsavedChanges) { RequestDiscard(() => { ClearNavigationDrafts(); _ = OpenKsef(); }); return Task.CompletedTask; }
        CancelContractorLoading(); ClearNavigationDrafts();
        Show(ActiveScreen.DocumentArea);
        ksef = new KsefViewModel(api, selectedCompany.CompanyId, CanEditDocuments && CanEditContractors, Run, Report,
            DateKindPreference("KsefInvoices"), kind => SaveDateKind("KsefInvoices", kind), () => KsefSort, () => KsefFilters, RefuseBusyChange, BackgroundSessionLost);
        ChangedAll();
        return ksef.Load();
    }
}
