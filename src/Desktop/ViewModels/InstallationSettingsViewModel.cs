using System.ComponentModel;
using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-029: Ustawienia instalacji → Integracje zewnętrzne (środowiska i adresy MF/GUS/VIES/bramki JPK), wspólny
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
    private int registryServiceIndex;

    public event PropertyChangedEventHandler? PropertyChanged;

    public RegistryConfigurationEditor? RegistrySettingsEditor => registrySettingsEditor;
    public int RegistryServiceIndex
    {
        get => registryServiceIndex;
        set
        {
            if (host.IsBusy()) return;
            registryServiceIndex = value;
            SelectRegistryEditor(); host.ChangedAll();
        }
    }
    public bool IsGusServiceSelected => registryServiceIndex == 0;
    public bool CanSaveRegistryConfiguration => isOpen() && !host.IsBusy() && isInstallationAdministrator() && registrySettingsEditor != null;
    public bool CanManageGus => isOpen() && isInstallationAdministrator() && !host.IsBusy() && gusConfiguration != null;
    public bool CanDeleteGusKey => CanManageGus && gusConfiguration?.IsConfigured == true;
    public bool ConfirmGusDelete => confirmGusDelete;
    public string GusStatus => gusConfiguration == null ? "Stan niepobrany" : gusConfiguration.IsConfigured ? "Skonfigurowano" : "Nie skonfigurowano";
    public string GusEnvironment => "Środowisko GUS: " + (registryConfigurations.FirstOrDefault(x => x.Source == "GUS")?.Environment ?? gusConfiguration?.Environment ?? "niepobrane") +
        ". Klucz produkcyjny jest używany wyłącznie w Production. TEST/MOCK nie potwierdzają danych produkcyjnych.";
    // ADR-051: próg zgodności nazwy przy kilku podmiotach z GUS (procent).
    public string GusNameMatchThreshold { get; set; } = "50";

    // Pełne wczytanie ekranu — otwarcie Ustawień instalacji (MainViewModel) w ramach własnego Run.
    internal async Task Load() { await ReadRegistryConfigurations(); await ReadGusStatus(); await Sms.Load(); }

    public Task RefreshRegistryConfigurations() => host.Run(ReadRegistryConfigurations);

    private async Task ReadRegistryConfigurations()
    {
        if (!isOpen()) return;
        registryConfigurations = []; registrySettingsEditor = null; host.ChangedAll();
        registryConfigurations = await api.RegistryConfigurations();
        SelectRegistryEditor();
    }

    private void SelectRegistryEditor()
    {
        var source = registryServiceIndex switch { 1 => "MF", 2 => "VIES", 3 => "JPK", _ => "GUS" };
        var row = registryConfigurations.SingleOrDefault(x => x.Source == source);
        registrySettingsEditor = row == null ? null : new RegistryConfigurationEditor(row);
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
            registrySettingsEditor = new(result);
            host.Report("Zapisano ustawienia " + editor.Name + ". Obowiązują dla nowych żądań bez restartu API. Nie wykonano zapytania do rejestru.");
        });
    }

    public Task RefreshGusStatus() => host.Run(ReadGusStatus);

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

    internal void Refresh() { PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty)); Sms.Refresh(); }
}
