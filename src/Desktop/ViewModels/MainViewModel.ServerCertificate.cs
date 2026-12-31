namespace Vatowiec.Desktop.ViewModels;

// ADR-047: wyłącznie nawigacja do ekranu „Certyfikat serwera”; logika ekranu w ServerCertificateViewModel (ADR-046).
public sealed partial class MainViewModel
{
    private ServerCertificateViewModel? serverCertificate;
    public ServerCertificateViewModel? ServerCertificate => serverCertificate;
    public bool IsServerCertificateScreen => session != null && screen == ActiveScreen.ServerCertificate;

    public Task OpenServerCertificate()
    {
        if (!IsInstallationAdministrator || busy || IsOwnPasswordChange || api == null) return Task.CompletedTask;
        var screen = new ServerCertificateViewModel(api);
        return Run(async () =>
        {
            Show(ActiveScreen.ServerCertificate); serverCertificate = screen;
            screen.PropertyChanged += (_, _) => InstallationChanged();
            await screen.Load();
        });
    }

    public Task RefreshServerCertificate() => serverCertificate is { } screen && !busy ? Run(screen.Load) : Task.CompletedTask;

    public Task SaveServerCertificate() => serverCertificate is { IsDirty: true } screen && !busy
        ? Run(async () => message = await screen.Save()) : Task.CompletedTask;

    public Task RequestCaReplacement() => serverCertificate is { CanRequestCaReplacement: true } screen && !busy
        ? Run(async () => message = await screen.RequestCaReplacement()) : Task.CompletedTask;

    // Zapisuje podany tekst w miejscu wybranym przez użytkownika i podaje nazwę pliku; null — rezygnacja. Podaje okno.
    public Func<string, Task<string?>>? ConnectionFileSaver { get; set; }

    private async Task SaveConnectionFile()
    {
        if (serverCertificate is not { } screen || busy || ConnectionFileSaver is not { } save) return;
        string? text = null;
        await Run(async () => text = await screen.ConnectionFileText());
        if (text == null || await save(text) is not { } name) return;
        message = "Zapisano plik połączenia: " + name + ". Przekaż go stacjom zaufanym kanałem."; ChangedAll();
    }

    private async Task ReplaceInstallationCa()
    {
        if (AdministrationPrompts is { } prompts && await prompts.Confirm(
            "Wymienić CA instalacji? Po wymianie żadna stacja nie połączy się z serwerem, dopóki nie otrzyma nowego kodu albo pliku połączenia. " +
            "Używaj tego przy podejrzeniu wycieku klucza (np. kradzież serwera) albo przed końcem ważności CA."))
            await RequestCaReplacement();
    }
}
