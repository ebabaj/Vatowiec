using System.ComponentModel;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// „Dodaj firmę” na ekranie wyboru firmy (administrator instalacji, ADR-044 §8): nazwa, zlecenie i postęp na miejscu; gotowa firma sama
// pojawia się na liście. To samo zlecenie co w Ustawieniach instalacji → Nowa firma — tam jest pełna lista zleceń i ponawianie.
public sealed class NewCompanyViewModel(IVatowiecApiClient api, ScreenHost host, Func<bool> isClosed, Func<Guid, Task<bool>> ready, Action close, Action sessionLost) : INotifyPropertyChanged
{
    // Zlecenie, którego usługa długo nie wykonuje: program przestaje pytać (sesja nie może być przedłużana bez końca, ADR-054).
    public const int MaxChecks = 200;
    private ServerProfileResponse[] servers = [];
    private ServerProfileResponse? server;
    private string name = "";
    private CompanyOperationRow? operation;
    private int checks;
    // Ten sam klucz przy ponowieniu po utracie odpowiedzi; nowy po zmianie danych — jedno zlecenie nie założy dwóch firm.
    private Guid operationKey = Guid.NewGuid();

    public event PropertyChangedEventHandler? PropertyChanged;
    public TimeSpan PollInterval { get; init; } = TimeSpan.FromSeconds(3);
    public Task Waiting { get; private set; } = Task.CompletedTask;

    public string Name { get => name; set { if (name != value) { name = value; operationKey = Guid.NewGuid(); Refresh(); } } }
    public ServerProfileResponse[] Servers => servers;
    public ServerProfileResponse? Server { get => server; set { if (server != value) { server = value; operationKey = Guid.NewGuid(); Refresh(); } } }
    public bool IsServerChoiceVisible => servers.Length > 1;
    public bool IsEntering => operation is null;
    public bool IsWaiting => operation?.Value.Status is "Pending" or "Running" && checks < MaxChecks;
    public string Hint => name.Trim().Length == 0 ? "Wpisz nazwę firmy. Pozostałe dane uzupełnisz po jej otwarciu."
        : CompanyDatabaseNames.FromCompanyName(name) is null ? "Nazwa firmy musi zawierać litery lub cyfry." : "";
    public bool CanCreate => IsEntering && !host.IsBusy() && server != null && name.Trim().Length is > 0 and <= 256 && CompanyDatabaseNames.FromCompanyName(name) != null;
    public string Progress => operation is not { } o ? ""
        : IsWaiting ? $"Program zakłada firmę „{o.Value.CompanyName}”: {o.Stage.ToLowerInvariant()}, {o.Status.ToLowerInvariant()}. To zwykle trwa kilkanaście sekund."
        : checks >= MaxChecks && o.Value.Status is "Pending" or "Running" ? $"Firma „{o.Value.CompanyName}” nadal nie jest gotowa. Sprawdź, czy działa usługa VATowiec Operations. Zlecenie czeka — stan pokazują Ustawienia instalacji → Nowa firma."
        : $"Nie udało się założyć firmy „{o.Value.CompanyName}”: {o.Status.ToLowerInvariant()}. {o.Error} Zlecenie ponowisz w Ustawieniach instalacji → Nowa firma.".Replace("  ", " ");
    public WorkspaceCommand CreateCommand => new(() => UiActions.Run(Create, _ => host.Report("Nie udało się założyć firmy — nieoczekiwany błąd programu.")), () => CanCreate);

    internal async Task Load()
    {
        servers = await api.ServerProfiles();
        server = servers.Length == 1 ? servers[0] : null;
        Refresh();
    }

    public Task Create() => !CanCreate ? Task.CompletedTask : host.Run(async () =>
    {
        operation = new(await api.ProvisionCompany(new(operationKey, name.Trim(), server!.Key)));
        Refresh();
        Waiting = Wait();
    });

    private Task Wait() => BackgroundPolling.Run(isClosed, () => IsWaiting, PollInterval, async () =>
    {
        checks++;
        if (host.IsBusy()) return; // trwa działanie użytkownika — lista firm nie zmienia się pod nim
        if ((await api.CompanyOperations(0)).FirstOrDefault(x => x.Id == operation!.Value.Id) is not { } fresh || host.IsBusy()) return;
        if (fresh.Status == "Completed")
        {
            if (!await ready(fresh.CompanyId)) return;
            operation = new(fresh);
            host.Report($"Firma „{fresh.CompanyName}” jest gotowa.");
            close();
            return;
        }
        operation = new(fresh);
        Refresh();
    }, host.Report, "zakładanie firmy", sessionLost);

    internal void Refresh() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(""));
}
