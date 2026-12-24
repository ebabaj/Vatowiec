using Avalonia;
using Vatowiec.Desktop;

namespace Vatowiec.Tests;

// Zgłoszenie #4: okno programu większe niż ekran miało pasek tytułu poza ekranem.
public sealed class WindowPlacementTests
{
    // Ramka systemowa w jednostkach niezależnych od powiększenia: brzegi i pasek tytułu.
    private const double BorderWidth = 16, BorderHeight = 39;

    [Theory]
    // Laptop 1366×768 z paskiem zadań.
    [InlineData(0, 0, 1366, 728, 1.0, -25, -86)]
    // Full HD z powiększeniem 125%.
    [InlineData(0, 0, 1920, 1032, 1.25, 75, -48)]
    // Drugi monitor na lewo od głównego.
    [InlineData(-1366, 0, 1366, 728, 1.0, -1391, -86)]
    // Pasek zadań u góry ekranu.
    [InlineData(0, 40, 1366, 728, 1.0, -25, -46)]
    public void TooLargeWindow_FitsWorkingAreaWithItsFrame(int x, int y, int width, int height, double scaling, int left, int top)
    {
        var area = new PixelRect(x, y, width, height);
        var client = new Size(1400, 860);

        var (size, position) = WindowPlacement.Fit(area, scaling, client, Frame(client), new PixelPoint(left, top));

        var frame = PixelSize.FromSize(Frame(size), scaling);
        Assert.True(position.X >= area.X && position.Y >= area.Y, $"Pasek tytułu poza ekranem: {position}.");
        Assert.True(position.X + frame.Width <= area.Right, $"Okno wystaje w prawo: {position.X} + {frame.Width}.");
        Assert.True(position.Y + frame.Height <= area.Bottom, $"Okno wystaje w dół: {position.Y} + {frame.Height}.");
    }

    [Fact]
    public void WindowThatFits_KeepsSizeAndPosition()
    {
        var client = new Size(1400, 860);

        var (size, position) = WindowPlacement.Fit(new PixelRect(0, 0, 2560, 1400), 1.0, client, Frame(client), new PixelPoint(572, 250));

        Assert.Equal(client, size);
        Assert.Equal(new PixelPoint(572, 250), position);
    }

    // Uwaga właściciela 2026-12-24: wszystkie okna programu przy typowych ekranach i powiększeniach Windows.
    // Okna: główne, „Zgłoś błąd”, pierwsze uruchomienie, „Licencje”, komunikat „już uruchomiony”, „Zamykanie VATowca”.
    private static readonly (string Name, double Width, double Height, double MinWidth, double MinHeight)[] Windows =
    [
        ("Główne", 1400, 860, 900, 500), ("Zgłoś błąd", 1180, 800, 900, 560), ("Pierwsze uruchomienie", 640, 700, 520, 480),
        ("Licencje", 980, 640, 0, 0), ("Już uruchomiony", 500, 180, 0, 0), ("Zamykanie", 520, 180, 0, 0)
    ];
    // Rozdzielczość w pikselach i powiększenie; pasek zadań Windows 11 na dole ma 48 jednostek.
    private static readonly (int Width, int Height, double Scaling)[] Screens =
    [
        (1280, 720, 1.0), (1366, 768, 1.0), (1366, 768, 1.25), (1600, 900, 1.0), (1600, 900, 1.25), (1920, 1080, 1.0), (1920, 1080, 1.25),
        (1920, 1080, 1.5), (1920, 1080, 1.75), (2560, 1440, 1.5), (2560, 1440, 1.75), (3840, 2160, 2.0), (3840, 2160, 2.5)
    ];
    public static TheoryData<string, int, int, double> AllWindowsOnAllScreens()
    {
        var data = new TheoryData<string, int, int, double>();
        foreach (var w in Windows) foreach (var s in Screens) data.Add(w.Name, s.Width, s.Height, s.Scaling);
        return data;
    }

    [Theory]
    [MemberData(nameof(AllWindowsOnAllScreens))]
    public void EveryWindow_FitsEveryScreen(string name, int screenWidth, int screenHeight, double scaling)
    {
        var w = Windows.Single(x => x.Name == name);
        var area = new PixelRect(0, 0, screenWidth, screenHeight - (int)Math.Round(48 * scaling));
        var client = new Size(w.Width, w.Height);
        // Położenie „na środku ekranu” liczone dla pełnego rozmiaru — tak jak robi to system przed dopasowaniem.
        var full = PixelSize.FromSize(Frame(client), scaling);
        var center = new PixelPoint((area.Width - full.Width) / 2, (area.Height - full.Height) / 2);

        var (size, position) = WindowPlacement.Fit(area, scaling, client, Frame(client), center);
        // Najmniejszy rozmiar okna nie może przekroczyć ekranu (WindowPlacement.KeepOnScreen obniża go do dostępnego miejsca).
        var available = WindowPlacement.Available(area, scaling, client, Frame(client));
        size = new(Math.Max(size.Width, Math.Min(w.MinWidth, available.Width)), Math.Max(size.Height, Math.Min(w.MinHeight, available.Height)));

        var frame = PixelSize.FromSize(Frame(size), scaling);
        Assert.True(position.X >= area.X && position.Y >= area.Y, $"{name}: pasek tytułu poza ekranem ({position}).");
        Assert.True(position.X + frame.Width <= area.Right && position.Y + frame.Height <= area.Bottom,
            $"{name}: okno wystaje poza ekran ({position} + {frame}, obszar {area}).");
    }

    private static Size Frame(Size client) => new(client.Width + BorderWidth, client.Height + BorderHeight);
}

// Prawdziwe okna Windows na monitorze, na którym uruchomiono test (VATOWIEC_REAL_UI=1): ramka i pasek tytułu systemu.
public sealed class WindowPlacementRealUiTests
{
    [RealSecurityUiFact]
    public async Task OversizedDialogs_FitMonitorWithTitleBar()
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                Avalonia.AppBuilder.Configure<InstallationSecurityUiTests.SecurityTestApp>().UsePlatformDetect().AfterSetup(_ => Avalonia.Threading.Dispatcher.UIThread.Post(async () =>
                {
                    var lifetime = (Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)Avalonia.Application.Current!.ApplicationLifetime!;
                    WindowPlacement.KeepAllOnScreen();
                    var owner = new Avalonia.Controls.Window { Width = 400, Height = 300, Title = "Właściciel" }; lifetime.MainWindow = owner;
                    try
                    {
                        owner.Show(); await Task.Delay(200);
                        // Stały rozmiar większy niż ekran (jak „Zgłoś błąd” na małym ekranie) i okno dopasowane do bardzo wysokiej treści (jak „O programie”).
                        await Check(owner, new Avalonia.Controls.Window { Title = "Stały rozmiar", Width = 6000, Height = 4000, MinWidth = 5000, MinHeight = 3000, WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner });
                        await Check(owner, new Avalonia.Controls.Window
                        {
                            Title = "Według treści",
                            Width = 720,
                            SizeToContent = Avalonia.Controls.SizeToContent.Height,
                            CanResize = false,
                            WindowStartupLocation = Avalonia.Controls.WindowStartupLocation.CenterOwner,
                            Content = new Avalonia.Controls.ScrollViewer { Content = new Avalonia.Controls.Border { Height = 5000 } }
                        });
                        completion.TrySetResult();
                    }
                    catch (Exception e) { completion.TrySetException(e); }
                    finally { owner.Close(); lifetime.Shutdown(); }
                })).StartWithClassicDesktopLifetime([], Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
            }
            catch (Exception e) { completion.TrySetException(e); }
        })
        { IsBackground = true };
        if (OperatingSystem.IsWindows()) thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        await completion.Task.WaitAsync(TimeSpan.FromSeconds(60));
    }

    private static async Task Check(Avalonia.Controls.Window owner, Avalonia.Controls.Window dialog)
    {
        _ = dialog.ShowDialog(owner); await Task.Delay(500);
        try
        {
            var screen = dialog.Screens!.ScreenFromWindow(dialog)!;
            var area = screen.WorkingArea;
            var frame = PixelSize.FromSize(dialog.FrameSize!.Value, screen.Scaling);
            // Windows 11 dolicza niewidoczne brzegi okna (cień) — kilka pikseli poza obszarem nie zasłania paska tytułu ani przycisków.
            const int shadow = 12;
            var title = $"{dialog.Title}: położenie {dialog.Position}, ramka {frame}, obszar {area}, powiększenie {screen.Scaling}";
            Assert.True(dialog.Position.X >= area.X - shadow && dialog.Position.Y >= area.Y - shadow, $"Pasek tytułu poza ekranem — {title}.");
            Assert.True(dialog.Position.X + frame.Width <= area.Right + shadow && dialog.Position.Y + frame.Height <= area.Bottom + shadow, $"Okno wystaje — {title}.");
            Console.WriteLine(title);
        }
        finally { dialog.Close(); await Task.Delay(100); }
    }
}
