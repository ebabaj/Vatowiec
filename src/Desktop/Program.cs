using Avalonia;

namespace Vatowiec.Desktop;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // ADR-093: na jednym komputerze działa jeden program — ponowne uruchomienie prosi go o nowe okno i od razu się kończy.
        if (Services.PersonalBackend.IsSelected(args, Services.ProgramDirectory.Path) && Services.PersonalSingleInstance.Awaken()) return;
        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
