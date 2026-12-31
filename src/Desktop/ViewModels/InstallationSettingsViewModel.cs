using System.ComponentModel;
using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-029: Ustawienia instalacji → POŁĄCZENIA (środowiska i adresy MF/GUS/VIES/bramki JPK), wspólny
// produkcyjny klucz GUS i próg zgodności nazwy (ADR-051). Stabilizacja 3 (§12 krok 7): wydzielony z MainViewModel.
// Model żyje od otwarcia Ustawień instalacji do ich opuszczenia — także gdy otwarty jest ekran podrzędny (Użytkownicy,
// Polityka haseł…), po którego zamknięciu wraca ten sam stan; nawigacja zostaje w MainViewModel.
public sealed class InstallationSettingsViewModel(
    IVatowiecApiClient api, ScreenHost host, Func<bool> isOpen, Func<bool> isInstallationAdministrator, Action? sessionLost = null) : INotifyPropertyChanged
{
    // ADR-105: konto SMS-fly instalacji.
    public SmsInstallationViewModel Sms { get; } = new(api, host, isOpen, isInstallationAdministrator, sessionLost);

    private GusConfigurationResponse? gusConfiguration;
    private bool confirmGusDelete;
    private RegistryConfigurationResponse[] registryConfigurations = [];
    private RegistryConfigurationEditor? registrySettingsEditor;

    public event PropertyChangedEventHandler? PropertyChanged;

    // ADR-110: dział wybrany na liście, gdy otwarty jest ekran „Ustawienia instalacji” (InstallationSections).
    private string section = InstallationSections.Gus;
    public string Section
    {
        get => section;
        set
        {
            if (host.IsBusy()) return;
            section = value; confirmGusDelete = false; Sms.CancelDelete();
            SelectRegistryEditor(); host.ChangedAll();
        }
    }
    // Usługa działu w konfiguracji serwera; null — dział bez środowiska i adresów.
    private string? Source => section switch
    {
        InstallationSections.Gus => "GUS",
        InstallationSections.Mf => "MF",
        InstallationSections.Vies => "VIES",
        InstallationSections.JpkGateway => "JPK",
        _ => null
    };
    public bool IsServiceSection => Source != null;
    public bool IsGusSection => section == InstallationSections.Gus;
    public bool IsSmsSection => section == InstallationSections.Sms;
    public bool IsLoaded => registryConfigurations.Length > 0;
    public string? EnvironmentOf(string source) => registryConfigurations.FirstOrDefault(x => x.Source == source)?.Environment;
    public bool? IsGusKeyConfigured => gusConfiguration?.IsConfigured;
    public bool IsDirty => registrySettingsEditor?.IsDirty == true || IsNameMatchDirty || Sms.IsDirty;
    public bool IsNameMatchDirty => gusConfiguration != null && gusNameMatchThreshold.Trim().TrimEnd('%') != gusConfiguration.NameMatchThreshold.ToString(CultureInfo.InvariantCulture);
    // Porzucenie zmian przy przejściu do innego działu: wartości wracają do zapisanych.
    internal void Discard()
    {
        SelectRegistryEditor(); Sms.Discard();
        if (gusConfiguration != null) GusNameMatchThreshold = gusConfiguration.NameMatchThreshold.ToString(CultureInfo.InvariantCulture);
    }

    public RegistryConfigurationEditor? RegistrySettingsEditor => registrySettingsEditor;
    public bool CanSaveRegistryConfiguration => isOpen() && !host.IsBusy() && isInstallationAdministrator() && registrySettingsEditor != null;
    public bool CanManageGus => isOpen() && isInstallationAdministrator() && !host.IsBusy() && gusConfiguration != null;
    public bool CanDeleteGusKey => CanManageGus && gusConfiguration?.IsConfigured == true;
    public bool ConfirmGusDelete => confirmGusDelete;
    public string GusStatus => gusConfiguration == null ? "Stan niepobrany" : gusConfiguration.IsConfigured ? "Skonfigurowano" : "Nie skonfigurowano";
    // ADR-051: próg zgodności nazwy przy kilku podmiotach z GUS (procent).
    private string gusNameMatchThreshold = "50";
    public string GusNameMatchThreshold { get => gusNameMatchThreshold; set { gusNameMatchThreshold = value ?? ""; Changed(nameof(IsDirty)); } }

    // Pełne wczytanie ekranu — otwarcie Ustawień instalacji (MainViewModel) w ramach własnego Run.
    internal async Task Load() { await ReadRegistryConfigurations(); await ReadGusStatus(); await Sms.Load(); }

    private async Task ReadRegistryConfigurations()
    {
        if (!isOpen()) return;
        registryConfigurations = []; registrySettingsEditor = null; host.ChangedAll();
        registryConfigurations = await api.RegistryConfigurations();
        SelectRegistryEditor();
    }

    private void SelectRegistryEditor() => Edit(registryConfigurations.SingleOrDefault(x => x.Source == Source));

    private void Edit(RegistryConfigurationResponse? row)
    {
        registrySettingsEditor = row == null ? null : new RegistryConfigurationEditor(row);
        if (registrySettingsEditor is { } editor) editor.PropertyChanged += (_, _) => Changed(nameof(IsDirty));
    }

    public Task SaveRegistryConfiguration()
    {
        if (!CanSaveRegistryConfiguration) return Task.CompletedTask;
        return host.Run(async () =>
        {
            var editor = registrySettingsEditor!;
            if (editor.SelectedEnvironment is not (0 or 1)) throw new ArgumentException("Wybierz TEST lub PRODUKCJA.");
            if (editor.IsProduction && !editor.ConfirmProduction)
                throw new ArgumentException("Zaznacz świadome potwierdzenie PRODUKCJI dla tej usługi.");
            var result = await api.SaveRegistryConfiguration(editor.Source, editor.Request());
            if (result.Source != editor.Source) throw new ArgumentException("Odpowiedź dotyczy innej usługi. Odśwież ustawienia.");
            registryConfigurations = registryConfigurations.Select(x => x.Source == result.Source ? result : x).ToArray();
            Edit(result);
            host.Report("Zapisano ustawienia " + editor.Name + ". Obowiązują dla nowych żądań bez restartu API. Nie wykonano zapytania do rejestru.");
        });
    }

    private async Task ReadGusStatus()
    {
        if (!isOpen()) return;
        gusConfiguration = null; confirmGusDelete = false;
        AcceptGusStatus(await api.GusConfiguration());
    }

    private void AcceptGusStatus(GusConfigurationResponse value)
    {
        gusConfiguration = value; confirmGusDelete = false;
        GusNameMatchThreshold = value.NameMatchThreshold.ToString(CultureInfo.InvariantCulture);
    }

    public Task SaveGusNameMatch()
    {
        if (!CanManageGus) return Task.CompletedTask;
        return host.Run(async () =>
        {
            if (!int.TryParse(GusNameMatchThreshold?.Trim().TrimEnd('%'), NumberStyles.None, CultureInfo.InvariantCulture, out var percent) || percent is < 1 or > 100)
                throw new ArgumentException("Próg zgodności nazwy: wpisz liczbę całkowitą od 1 do 100.");
            AcceptGusStatus(await api.SaveGusNameMatch(new SaveGusNameMatchRequest(percent, gusConfiguration!.RowVersion)));
            host.Report($"Zapisano próg zgodności nazwy: {percent}%. Dotyczy kolejnych sprawdzeń GUS we wszystkich firmach.");
        });
    }

    public Task SaveGusKey(string key)
    {
        if (!CanManageGus) return Task.CompletedTask;
        return host.Run(async () =>
        {
            if (string.IsNullOrWhiteSpace(key)) throw new ArgumentException("Wpisz produkcyjny klucz GUS uzyskany dla tej instalacji.");
            AcceptGusStatus(await api.SaveGusKey(new() { ApiKey = key, RowVersion = gusConfiguration!.RowVersion }));
            host.Report("Zapisano zaszyfrowany klucz GUS dla całej instalacji. Nie wykonano zapytania do rejestru.");
        });
    }

    public void RequestGusDelete() { if (CanDeleteGusKey) { confirmGusDelete = true; host.ChangedAll(); } }
    public void CancelGusDelete() { confirmGusDelete = false; host.ChangedAll(); }

    public Task DeleteGusKey()
    {
        if (!CanDeleteGusKey || !confirmGusDelete) return Task.CompletedTask;
        return host.Run(async () =>
        {
            AcceptGusStatus(await api.DeleteGusKey(new(gusConfiguration!.RowVersion, true)));
            host.Report("Usunięto wspólny klucz GUS. Produkcyjne zapytania wszystkich firm wymagają ponownej konfiguracji.");
        });
    }

    private void Changed(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    internal void Refresh() { Changed(string.Empty); Sms.Refresh(); }
}
