using System.ComponentModel;
using System.Runtime.CompilerServices;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-105 §4: Ustawienia instalacji → SMS-fly — klucz API, domyślny nadawca i „Sprawdź połączenie”. Z serwisem łączy się usługa Operations, więc wynik
// przychodzi po chwili. Zapisanego klucza program nigdy nie odczytuje.
public sealed class SmsInstallationViewModel(IVatowiecApiClient api, ScreenHost host, Func<bool> isOpen, Func<bool> isInstallationAdministrator, Action? sessionLost = null) : INotifyPropertyChanged
{
    public const int MaxChecks = 20;
    private SmsInstallationResponse? settings;
    private SmsGatewayStatus? gateway;
    private string senderName = "";
    private bool confirmDelete, polling;
    private int checks;

    public event PropertyChangedEventHandler? PropertyChanged;
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(3);
    public Task Polling { get; private set; } = Task.CompletedTask;

    public bool CanManage => isOpen() && isInstallationAdministrator() && !host.IsBusy() && settings != null;
    public bool CanDelete => CanManage && settings!.KeyConfigured;
    public bool CanCheck => CanDelete;
    public bool ConfirmDelete => confirmDelete;
    public string SenderName { get => senderName; set { senderName = value ?? ""; Changed(); } }
    public string Status => settings is not { } s ? "Stan niepobrany"
        : !s.KeyConfigured ? "Brak klucza — żadna firma nie może wysyłać SMS-ów." + (s.ServiceReady ? "" : " Usługa VATowiec Operations nie przygotowała jeszcze zabezpieczenia klucza — uruchom ją i odśwież stan.")
        : "Klucz jest zapisany" + (s.KeySavedAtUtc is { } at ? $" od {TaxSmsText.Day(at)}." : ".") + (s.SenderName is null ? " Podaj nazwę nadawcy — bez niej SMS wyślą tylko firmy z własną nazwą." : "");

    public string Connection => settings is not { KeyConfigured: true } || gateway is not { } g ? ""
        : g.IsPending ? checks >= MaxChecks ? "Usługa VATowiec Operations jeszcze nie odpowiedziała. Sprawdź, czy działa, i naciśnij „Sprawdź połączenie”." : "Sprawdzam połączenie z SMS-fly…"
        : g.CheckedAtUtc is not { } at ? "Połączenia jeszcze nie sprawdzano."
        : g.Problem is { } problem ? $"{problem} (sprawdzono {TaxSmsText.Time(at)})"
        : $"Połączenie działa (sprawdzono {TaxSmsText.Time(at)})." + (g.Balance is { } balance ? $" Saldo: {DocumentText.Amount(balance)} zł." : "") +
            (g.PartPrice is { } price ? $" Jedna część SMS-a: {TaxSmsText.Price(price)}." : "") + (g.Senders.Length > 0 ? $" Nazwy nadawcy w koncie: {string.Join(", ", g.Senders)}." : " W koncie nie ma jeszcze zatwierdzonej nazwy nadawcy.");
    public bool IsConnectionProblem => gateway is { IsPending: false, Problem: not null } || UnknownSender.Length > 0;
    // Nazwa inna niż w koncie: SMS-fly odrzuci wiadomość.
    public string UnknownSender => settings?.SenderName is { } name && gateway is { IsPending: false, Senders.Length: > 0 } g && !g.Senders.Contains(name, StringComparer.Ordinal)
        ? $"Nazwy nadawcy „{name}” nie ma w koncie SMS-fly. Wpisz ją dokładnie tak jak w koncie." : "";

    public async Task Load()
    {
        if (!isOpen()) return;
        settings = null; gateway = null; confirmDelete = false;
        try { Accept(await api.SmsInstallation()); }
        catch (NotSupportedException) { }
    }

    public Task RefreshState() => host.Run(Load);

    private void Accept(SmsInstallationResponse value)
    {
        (settings, gateway, confirmDelete) = (value, value.Gateway, false);
        SenderName = value.SenderName ?? "";
        Watch();
    }

    public Task Save(string? key) => !CanManage ? Task.CompletedTask : host.Run(async () =>
    {
        var sender = SenderName.Trim();
        if (sender.Length > 0 && !SmsSender.IsValid(sender)) throw new ArgumentException(SmsSender.Rule);
        var saved = string.IsNullOrWhiteSpace(key) ? null : key.Trim();
        Accept(await api.SaveSmsInstallation(new(saved, sender.Length == 0 ? null : sender, settings!.RowVersion)));
        host.Report(saved is null ? "Zapisano ustawienia SMS-ów; klucz bez zmian." : "Zapisano zaszyfrowany klucz SMS-fly. Program sprawdza teraz połączenie, bez wysyłania SMS-a.");
    });

    public Task Check() => !CanCheck ? Task.CompletedTask : host.Run(async () => { gateway = await api.CheckSmsGateway(); Watch(); });

    public void RequestDelete() { if (CanDelete) { confirmDelete = true; host.ChangedAll(); } }
    public void CancelDelete() { confirmDelete = false; host.ChangedAll(); }
    public Task Delete() => !CanDelete || !confirmDelete ? Task.CompletedTask : host.Run(async () =>
    {
        Accept(await api.DeleteSmsKey(new(settings!.RowVersion, true)));
        host.Report("Usunięto klucz SMS-fly. Żadna firma nie wyśle SMS-a, dopóki nie zapiszesz nowego.");
    });

    private void Watch()
    {
        checks = 0;
        if (!polling && gateway is { IsPending: true }) Polling = Poll();
    }

    private async Task Poll()
    {
        polling = true;
        try
        {
            await BackgroundPolling.Run(() => !isOpen(), () => gateway is { IsPending: true } && checks < MaxChecks, PollInterval, async () =>
            {
                gateway = await api.SmsGatewayState();
                checks++;
                Refresh();
            }, host.Report, "połączenie z SMS-fly", sessionLost);
        }
        finally { polling = false; }
    }

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    internal void Refresh() => Changed(string.Empty);
}

// ADR-105 §4: Ustawienia firmy → SMS — włącznik (domyślnie wyłączony) i własna nazwa nadawcy.
public sealed class CompanySmsSettingsViewModel(IVatowiecApiClient api, Guid companyId, ScreenHost host, Func<bool> isOpen, Func<bool> hasIntegrationsRight, Action<Guid> ensureCompany) : INotifyPropertyChanged
{
    private SmsCompanyResponse? settings;
    private bool isEnabled;
    private string senderName = "";

    public event PropertyChangedEventHandler? PropertyChanged;
    public bool CanManage => isOpen() && !host.IsBusy() && settings != null && hasIntegrationsRight();
    public bool IsEnabled { get => isEnabled; set { isEnabled = value; Changed(); } }
    public string SenderName { get => senderName; set { senderName = value ?? ""; Changed(); } }
    public string Status => settings is not { } s ? "Stan niepobrany"
        : (s.IsEnabled ? "Wysyłka SMS-ów jest włączona." : "Wysyłka SMS-ów jest wyłączona.") +
            (!s.InstallationReady ? " Administrator musi jeszcze podać klucz SMS-fly w Ustawieniach instalacji → Integracje zewnętrzne → SMS." : "") +
            ((s.SenderName ?? s.DefaultSender) is { } name ? $" Nadawca: {name}." : " Nie ustalono nazwy nadawcy.");

    public async Task Load()
    {
        settings = null;
        try { Accept(await api.SmsCompany(companyId)); }
        catch (NotSupportedException) { }
    }

    private void Accept(SmsCompanyResponse value)
    {
        ensureCompany(value.CompanyId);
        settings = value;
        (IsEnabled, SenderName) = (value.IsEnabled, value.SenderName ?? "");
    }

    public Task Save() => !CanManage ? Task.CompletedTask : host.Run(async () =>
    {
        var sender = SenderName.Trim();
        if (sender.Length > 0 && !SmsSender.IsValid(sender)) throw new ArgumentException(SmsSender.Rule);
        Accept(await api.SaveSmsCompany(companyId, new(IsEnabled, sender.Length == 0 ? null : sender, settings!.RowVersion)));
        host.Report(settings!.IsEnabled ? "Włączono SMS-y w tej firmie. Wysyła je użytkownik z prawem „Wysyłka SMS” na ekranie RAPORTY → Terminy podatkowe." : "SMS-y w tej firmie są wyłączone.");
    });

    private void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new(name));
    internal void Refresh() => Changed(string.Empty);
}
