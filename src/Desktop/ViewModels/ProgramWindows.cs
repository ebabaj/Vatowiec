using Vatowiec.Desktop.Services;

namespace Vatowiec.Desktop.ViewModels;

// ADR-093: okno programu widziane przez pozostałe okna (MainWindow; w testach atrapa).
public interface IProgramWindow
{
    bool IsActive { get; }
    // Okno kończące zapisy przy zamykaniu programu jest wyłączone — nie otwieramy z niego kolejnych.
    bool IsEnabled { get; }
    void BringToFront();
    void Close();
}

// ADR-093: otwarte okna jednego uruchomionego programu. Każde ma własny model (własną firmę), a wspólne jest tylko logowanie.
public sealed class ProgramWindows
{
    private readonly List<(MainViewModel Model, IProgramWindow Window)> open = [];
    // Tworzy i pokazuje okno dla modelu: (nowy, z którego okna otwarto).
    public Action<MainViewModel, MainViewModel>? Show { get; set; }
    public int Count => open.Count;
    public IEnumerable<MainViewModel> Models => open.Select(x => x.Model);

    public void Register(MainViewModel model, IProgramWindow window) => open.Add((model, window));
    public void Unregister(MainViewModel model) => open.RemoveAll(x => ReferenceEquals(x.Model, model));
    public IProgramWindow? WindowOf(MainViewModel model) => open.FirstOrDefault(x => ReferenceEquals(x.Model, model)).Window;
    public void BringToFront(MainViewModel model) => WindowOf(model)?.BringToFront();
    public void Close(MainViewModel model) => WindowOf(model)?.Close();
    // Nieoczekiwany błąd interfejsu pokazuje jedno okno: to, w którym użytkownik pracuje.
    public bool ReportsErrors(MainViewModel model) =>
        ReferenceEquals((open.FirstOrDefault(x => x.Window.IsActive).Model ?? open.FirstOrDefault().Model) ?? model, model);

    // Ponowne uruchomienie programu na jednym komputerze: nowe okno z listą firm. Bez zalogowania albo z oknem, w którym firma
    // nie jest jeszcze wybrana, wystarczy przywołać to okno.
    public void OpenAnother()
    {
        var usable = open.Where(x => x.Window.IsEnabled).ToArray();
        var waiting = usable.FirstOrDefault(x => x.Model.IsCompanySelection);
        var signedIn = usable.FirstOrDefault(x => x.Model.CanOpenAnotherWindow);
        if (waiting.Model is null && signedIn.Model is not null) signedIn.Model.OpenCompanyListWindow();
        else (waiting.Window ?? usable.FirstOrDefault().Window)?.BringToFront();
    }
}

// Zalogowane połączenie wspólne dla okien: zamyka je dopiero ostatnie okno, które z niego korzysta.
public sealed class SharedConnection(IVatowiecApiClient api)
{
    private int users = 1;
    public IVatowiecApiClient Api => api;
    public SharedConnection Share() { Interlocked.Increment(ref users); return this; }
    public void Release() { if (Interlocked.Decrement(ref users) == 0) api.Dispose(); }
}
