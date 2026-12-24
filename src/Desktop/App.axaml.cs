using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;

namespace Vatowiec.Desktop;

public partial class App : Avalonia.Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            // Zgłoszenie #4: każde okno programu razem z paskiem tytułu na ekranie, przy każdej rozdzielczości i powiększeniu.
            WindowPlacement.KeepAllOnScreen();
            // ADR-064: pliki PDF z danymi firmy w TEMP — sprzątanie przy starcie i zamknięciu.
            Services.DocumentTempFiles.ClearAbandoned();
            desktop.Exit += (_, _) => Services.DocumentTempFiles.Clear();
            if (Services.PersonalBackend.IsSelected(desktop.Args ?? [], Services.ProgramDirectory.Path))
            {
                var single = Services.PersonalSingleInstance.TryAcquire();
                if (single == null)
                {
                    desktop.MainWindow = new Avalonia.Controls.Window
                    {
                        Title = "VATowiec jest już uruchomiony",
                        Width = 500,
                        Height = 180,
                        Content = new Avalonia.Controls.TextBlock
                        {
                            Margin = new(24),
                            TextWrapping = Avalonia.Media.TextWrapping.Wrap,
                            Text = "VATowiec już działa na tym komputerze albo właśnie się zamyka. Wróć do otwartego okna programu (pasek zadań na dole ekranu) lub uruchom program ponownie za chwilę."
                        }
                    };
                    base.OnFrameworkInitializationCompleted(); return;
                }
                string? root = null;
                var args = desktop.Args!;
                var rootIndex = Array.IndexOf(args, "--personal-data-root");
                if (rootIndex >= 0 && rootIndex + 1 < args.Length) root = args[rootIndex + 1];
                Services.PersonalBackend backend;
                try { backend = new Services.PersonalBackend(root); }
                catch (ArgumentException)
                {
                    single.Dispose();
                    desktop.MainWindow = new Avalonia.Controls.Window
                    {
                        Title = "Nieprawidłowy katalog danych",
                        Width = 500,
                        Height = 180,
                        Content = new Avalonia.Controls.TextBlock { Margin = new(24), Text = "Nieprawidłowy katalog danych. Nie uruchomiono programu ani nie zmieniono danych.", TextWrapping = Avalonia.Media.TextWrapping.Wrap }
                    };
                    base.OnFrameworkInitializationCompleted(); return;
                }
                var windows = new ViewModels.ProgramWindows();
                var setup = new PersonalSetupWindow(backend, windows: windows);
                desktop.MainWindow = setup;
                // ADR-093: ponowne uruchomienie programu otwiera kolejne okno w tym samym programie.
                single.Awakened += () => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (windows.Count > 0) windows.OpenAnother(); else setup.Activate(); });
                desktop.Exit += (_, _) => { backend.Dispose(); single.Dispose(); };
            }
            else
            {
                desktop.MainWindow = new MainWindow();
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
