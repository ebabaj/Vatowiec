using System.ComponentModel;
using System.Globalization;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// Ustawienia firmy → POŁĄCZENIA: klucz DataPort (ADR-022), token FakturaXL (ADR-053) i ustawienia KSeF
// (ADR-055) jednej firmy. Stabilizacja 3 (§12 krok 8): wydzielony z MainViewModel; nawigacja ekranu ustawień firmy
// i sekcja „Podatki” (CompanyTaxSettingsViewModel) zostają osobno. Model zna identyfikator swojej firmy i odrzuca
// odpowiedź API dotyczącą innej firmy (502), jak dotąd.
public sealed class CompanyIntegrationsViewModel(
    IVatowiecApiClient api, Guid companyId, ScreenHost host, Func<bool> isOpen, Func<Guid?> currentCompanyId,
    Func<bool> hasIntegrationsRight, Func<FilePickRequest, Task<FilePickResult>>? pickFile = null) : INotifyPropertyChanged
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
    private bool ksefEnabled, ksefSending, confirmKsefDelete, confirmKsefCertificateDelete;

    public event PropertyChangedEventHandler? PropertyChanged;

    private bool IsCurrent => currentCompanyId() != null && isOpen();

    // ADR-105: SMS-y o podatkach w tej firmie.
    private CompanySmsSettingsViewModel? sms;
    public CompanySmsSettingsViewModel Sms => sms ??= new(api, companyId, host, isOpen, hasIntegrationsRight, id => Ensure(id, "ustawienia SMS"));

    // ---- DataPort ----
    public bool HasRight => hasIntegrationsRight();
    public bool CanManageCompanyIntegrations => isOpen() && !host.IsBusy() && dataPortConfiguration != null && hasIntegrationsRight();
    public bool CanDeleteDataPortKey => CanManageCompanyIntegrations && dataPortConfiguration?.IsConfigured == true;
    public bool ConfirmDataPortDelete => confirmDataPortDelete;
    public bool? IsDataPortConfigured => dataPortConfiguration?.IsConfigured;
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
        await Sms.Load();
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
    public bool? IsFakturaXlConfigured => fakturaXlConfiguration?.IsConfigured;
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
    // ADR-110: niezapisane ustawienia pobierania i wysyłki.
    private SettingsSnapshot? savedKsef;
    private string?[] KsefValues() => [ksefEnvironment.Code, ksefInterval, ksefDownloadFrom, ksefEnabled.ToString(), ksefSending.ToString()];
    public bool IsKsefDirty => savedKsef?.IsDirty == true;
    public bool IsDirty => IsKsefDirty || sms?.IsDirty == true;
    public void Discard()
    {
        if (ksefSettings is { } value) AcceptKsefSettings(value);
        sms?.Discard();
        Changed(string.Empty);
    }

    /// <summary>Krótki stan logowania na liście działów: środowisko, brak logowania albo kończąca się ważność certyfikatu lub tokenu.</summary>
    public (string Text, SettingsTone Tone) KsefState
    {
        get
        {
            if (ksefSettings is not { } s) return ("", SettingsTone.Neutral);
            if (!s.CanLogIn) return ("nie podłączono", SettingsTone.Neutral);
            var warning = s.CertificateConfigured ? Expiry(s.CertificateValidToUtc, "") : TokenExpiry(s);
            if (warning.Contains('⚠')) return (warning.Contains("stracił") ? "stracił ważność" : "kończy się ważność", SettingsTone.Attention);
            return s.Environment switch { "Production" => ("PRODUKCJA", SettingsTone.Good), "Demo" => ("DEMO", SettingsTone.Attention), _ => ("TEST", SettingsTone.Attention) };
        }
    }
    public TextChoice KsefEnvironment { get => ksefEnvironment; set { ksefEnvironment = value ?? KsefEnvironments[0]; Changed(); } }
    public string KsefInterval { get => ksefInterval; set { ksefInterval = value; Changed(); } }
    public bool KsefEnabled { get => ksefEnabled; set { ksefEnabled = value; Changed(); } }
    // ADR-099 §4: wysyłka faktur; w każdej firmie wyłączona, dopóki ktoś jej nie włączy.
    public bool KsefSending { get => ksefSending; set { ksefSending = value; Changed(); } }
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
                (s.CertificateConfigured ? "Program loguje się certyfikatem" : s.TokenConfigured ? "Program loguje się tokenem" : "Brak certyfikatu i tokenu KSeF") +
                    $" · środowisko {KsefText.Environment(s.Environment)}",
                s.CertificateConfigured ? $"Certyfikat {s.CertificateName}, ważny do {When(s.CertificateValidToUtc)}{Expiry(s.CertificateValidToUtc, "wczytaj nowy")}" : "Certyfikat: brak",
                s.TokenConfigured ? $"Token zapisany {When(s.TokenSavedAtUtc)}{TokenExpiry(s)}" : "Token: brak",
                s.IsEnabled ? $"Pobieranie automatyczne co {s.IntervalMinutes} min · następne: {When(s.NextRunAtUtc)}" : "Pobieranie automatyczne wyłączone",
                s.SendingEnabled ? "Wysyłka faktur do KSeF włączona (DOKUMENTY → Dokumenty → „Wyślij do KSeF…”)" : "Wysyłka faktur do KSeF wyłączona"
            };
            if (s.LastDownload is { } d)
                lines.Add($"Ostatnie pobranie: {When(d.FinishedAtUtc ?? d.RequestedAtUtc)} — {KsefText.Status(d.Status)}" +
                    (d.Status == "Done" ? $" (sprzedaż {d.SalesCount ?? 0}, koszty {d.CostsCount ?? 0})" : "") + (d.ErrorText is { } e ? $": {e}" : ""));
            if (!s.ServiceReady) lines.Add("Usługa VATowiec Operations nie przygotowała jeszcze klucza — uruchom usługę, zanim zapiszesz certyfikat albo token.");
            return string.Join(Environment.NewLine, lines);
        }
    }

    // Miesiąc przed końcem ważności — czas na nowy certyfikat albo token.
    private static string Expiry(DateTimeOffset? validTo, string advice) => validTo is not { } end ? "" : (end - DateTimeOffset.UtcNow).TotalDays switch
    {
        <= 0 => $" — ⚠ stracił ważność, {advice}",
        <= 30 and var days => $" — ⚠ zostało dni: {(int)Math.Ceiling(days)}, {advice}",
        _ => ""
    };

    // ADR-099 §1: token jest ważny do końca podanego dnia. Nieużywany token (jest certyfikat) nie wymaga ostrzeżenia.
    private static string TokenExpiry(KsefSettingsResponse s)
    {
        var validTo = s.TokenValidTo is { } day ? $", ważny do {day:yyyy-MM-dd}" : "";
        if (s.CertificateConfigured) return validTo + " (nieużywany, dopóki jest certyfikat)";
        if (s.TokenValidTo is not { } last) return ". Data końca ważności jest nieznana — sprawdź ją w Aplikacji Podatnika KSeF";
        var end = last.AddDays(1).ToDateTime(TimeOnly.MinValue);
        return validTo + Expiry(new DateTimeOffset(end, PolishTime.Zone.GetUtcOffset(end)), "wygeneruj nowy w Aplikacji Podatnika KSeF i wpisz go poniżej");
    }

    private async Task ReadKsefStatus()
    {
        if (!IsCurrent) return;
        ksefSettings = null; savedKsef?.Forget(); confirmKsefDelete = confirmKsefCertificateDelete = false;
        try { AcceptKsefSettings(await api.KsefSettings(companyId)); }
        catch (NotSupportedException) { }
    }

    // keepEdits — zapis certyfikatu albo usunięcie tokenu nie kasuje niezapisanych pól obok.
    private void AcceptKsefSettings(KsefSettingsResponse value, bool keepEdits = false)
    {
        Ensure(value.CompanyId, "ustawienia");
        var typed = keepEdits && IsKsefDirty ? (ksefEnvironment, ksefInterval, ksefDownloadFrom, ksefEnabled, ksefSending) : default((TextChoice, string, string, bool, bool)?);
        ksefSettings = value; confirmKsefDelete = confirmKsefCertificateDelete = false;
        ksefEnvironment = KsefEnvironments.FirstOrDefault(x => x.Code == value.Environment) ?? KsefEnvironments[0];
        ksefInterval = value.IntervalMinutes.ToString(CultureInfo.InvariantCulture);
        ksefEnabled = value.IsEnabled;
        ksefSending = value.SendingEnabled;
        ksefDownloadFrom = value.DownloadFrom?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "";
        (savedKsef ??= new(KsefValues)).Accept();
        if (typed is { } edits) (ksefEnvironment, ksefInterval, ksefDownloadFrom, ksefEnabled, ksefSending) = edits;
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
            var hadToken = ksefSettings!.CanLogIn;
            AcceptKsefSettings(await api.SaveKsefSettings(companyId, new SaveKsefSettingsRequest(ksefEnvironment.Code!,
                string.IsNullOrWhiteSpace(token) ? null : token, interval, ksefEnabled, from, ksefSettings.RowVersion)
            { SendingEnabled = ksefSending }));
            host.Report(!string.IsNullOrWhiteSpace(token) ? "Zapisano zaszyfrowany token KSeF i ustawienia. Pierwsze pobranie wykona usługa Operations w ciągu kilku sekund."
                : hadToken ? "Zapisano ustawienia KSeF." : "Zapisano ustawienia KSeF. Pobieranie ruszy po dodaniu certyfikatu albo tokenu.");
        });
    }

    public void RequestKsefDelete() { if (CanDeleteKsefToken) { confirmKsefDelete = true; host.ChangedAll(); } }
    public void CancelKsefDelete() { confirmKsefDelete = false; host.ChangedAll(); }

    public Task DeleteKsefToken()
    {
        if (!CanDeleteKsefToken || !confirmKsefDelete) return Task.CompletedTask;
        return host.Run(async () =>
        {
            AcceptKsefSettings(await api.DeleteKsefToken(companyId, new(ksefSettings!.RowVersion, true)), keepEdits: true);
            host.Report("Usunięto token KSeF tej firmy. Faktury w skrzynce zostają.");
        });
    }

    // ---- Certyfikat KSeF (ADR-099) ----
    public bool CanDeleteKsefCertificate => CanManageKsef && ksefSettings?.CertificateConfigured == true;
    public bool ConfirmKsefCertificateDelete => confirmKsefCertificateDelete;
    public void RequestKsefCertificateDelete() { if (CanDeleteKsefCertificate) { confirmKsefCertificateDelete = true; host.ChangedAll(); } }
    public void CancelKsefCertificateDelete() { confirmKsefCertificateDelete = false; host.ChangedAll(); }

    public Task SaveKsefCertificate(string? password)
    {
        if (!CanManageKsef || pickFile == null) return Task.CompletedTask;
        return host.Run(async () =>
        {
            const string large = "Plik jest większy niż 64 KB — to nie jest certyfikat KSeF.";
            async Task<byte[]?> Pick(string title, string type, params string[] patterns)
            {
                var picked = await pickFile(new(title, type, patterns, 64 * 1024, large));
                return picked.Rejected is { } rejected ? throw new ArgumentException(rejected) : picked.File?.Content;
            }
            if (await Pick("Certyfikat KSeF", "Certyfikat KSeF (.p12, .pfx, .crt, .pem)", "*.p12", "*.pfx", "*.crt", "*.cer", "*.pem") is not { } certificate) return;
            byte[]? key = null;
            if (NeedsKey(certificate) && (key = await Pick("Klucz prywatny pobrany razem z certyfikatem", "Klucz prywatny (.key)", "*.key", "*.pem")) is null) return;
            AcceptKsefSettings(await api.SaveKsefCertificate(companyId, new(certificate, key, string.IsNullOrEmpty(password) ? null : password, ksefSettings!.RowVersion)), keepEdits: true);
            host.Report("Zapisano zaszyfrowany certyfikat KSeF. Od teraz program loguje się nim do KSeF." + (ksefSettings!.IsEnabled ? "" : " Pobieranie automatyczne jest wyłączone — możesz je włączyć powyżej."));
        });
    }

    // Sam certyfikat (.crt) nie ma klucza prywatnego — program prosi wtedy o plik .key. Plik .p12 i PEM z kluczem wystarczają same.
    private static bool NeedsKey(byte[] file)
    {
        if (file.AsSpan().IndexOf("-----BEGIN"u8) >= 0) return file.AsSpan().IndexOf("PRIVATE KEY-----"u8) < 0;
        try { return X509Certificate2.GetCertContentType(file) == X509ContentType.Cert; }
        catch (CryptographicException) { return false; }
    }

    public Task DeleteKsefCertificate()
    {
        if (!CanDeleteKsefCertificate || !confirmKsefCertificateDelete) return Task.CompletedTask;
        return host.Run(async () =>
        {
            AcceptKsefSettings(await api.DeleteKsefCertificate(companyId, new(ksefSettings!.RowVersion, true)), keepEdits: true);
            host.Report(ksefSettings!.TokenConfigured ? "Usunięto certyfikat KSeF. Program loguje się teraz tokenem." : "Usunięto certyfikat KSeF. Faktury w skrzynce zostają.");
        });
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    internal void Refresh() { Changed(string.Empty); Sms.Refresh(); }
}
