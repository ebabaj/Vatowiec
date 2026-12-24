using Avalonia;
using Avalonia.Controls;
using Avalonia.Threading;

namespace Vatowiec.Desktop;

/// <summary>Rozmiar i położenie okna przy otwarciu: całe okno razem z paskiem tytułu w obszarze roboczym ekranu.</summary>
public static class WindowPlacement
{
    // Zgłoszenie #4 i uwaga właściciela 2026-12-24: dotyczy każdego okna programu (główne, „Zgłoś błąd”, pierwsze uruchomienie,
    // „O programie”, „Licencje” i okna komunikatów), także dodanych później — dlatego jedna obsługa dla klasy Window.
    private static bool attached;
    /// <summary>Raz przy starcie programu: każde otwierane okno mieści się na swoim ekranie razem z paskiem tytułu.</summary>
    public static void KeepAllOnScreen()
    {
        if (attached) return;
        attached = true;
        Window.WindowOpenedEvent.AddClassHandler<Window>((window, _) => KeepOnScreen(window));
    }

    /// <summary>Zmniejsza i przesuwa okno, które wystaje poza obszar roboczy ekranu. Okno, które się mieści, zostaje bez zmian.</summary>
    public static void KeepOnScreen(Window window)
    {
        Apply(window);
        // Przy otwarciu położenie (wyśrodkowanie) i rozmiar dopasowany do treści nie zawsze są już ostateczne — drugi raz po ułożeniu okna.
        Dispatcher.UIThread.Post(() => { if (window.IsVisible) Apply(window); }, DispatcherPriority.Background);
    }

    private static void Apply(Window window)
    {
        var screen = window.Screens?.ScreenFromWindow(window) ?? window.Screens?.Primary;
        if (screen is null) return;
        var area = screen.WorkingArea;
        var client = window.ClientSize;
        var frame = window.FrameSize ?? client;
        var available = Available(area, screen.Scaling, client, frame);
        // Najmniejszy rozmiar okna nie może być większy niż ekran — inaczej okno i tak by wystawało.
        if (window.MinWidth > available.Width) window.MinWidth = available.Width;
        if (window.MinHeight > available.Height) window.MinHeight = available.Height;
        var (size, position) = Fit(area, screen.Scaling, client, frame, window.Position);
        if (size != client)
        {
            // Okno dopasowane do treści (np. „O programie”) dostaje stały rozmiar; treść przewija się w środku.
            window.SizeToContent = SizeToContent.Manual;
            window.Width = size.Width;
            window.Height = size.Height;
        }
        if (position != window.Position) window.Position = position;
    }

    /// <summary>Największy rozmiar treści okna, przy którym całe okno z ramką mieści się w obszarze roboczym.</summary>
    public static Size Available(PixelRect workingArea, double scaling, Size client, Size frame)
    {
        var border = new Size(Math.Max(0, frame.Width - client.Width), Math.Max(0, frame.Height - client.Height));
        return new(Math.Max(0, workingArea.Width / scaling - border.Width), Math.Max(0, workingArea.Height / scaling - border.Height));
    }

    /// <param name="workingArea">Obszar ekranu bez paska zadań, w pikselach.</param>
    /// <param name="client">Rozmiar treści okna (Width/Height), bez ramki, w jednostkach niezależnych od powiększenia.</param>
    /// <param name="frame">Rozmiar okna razem z ramką i paskiem tytułu, w tych samych jednostkach.</param>
    /// <param name="position">Lewy górny róg okna z ramką, w pikselach.</param>
    public static (Size Client, PixelPoint Position) Fit(PixelRect workingArea, double scaling, Size client, Size frame, PixelPoint position)
    {
        var border = new Size(Math.Max(0, frame.Width - client.Width), Math.Max(0, frame.Height - client.Height));
        var available = Available(workingArea, scaling, client, frame);
        var fitted = new Size(Math.Min(client.Width, available.Width), Math.Min(client.Height, available.Height));
        // W dół, żeby zaokrąglenie przy powiększeniu 125% czy 150% nie wysunęło okna poza obszar o piksel.
        var width = (int)Math.Floor((fitted.Width + border.Width) * scaling);
        var height = (int)Math.Floor((fitted.Height + border.Height) * scaling);
        // CenterScreen liczy położenie dla rozmiaru sprzed zmniejszenia — bez przesunięcia pasek tytułu zostaje nad ekranem.
        // Lewy górny róg ma pierwszeństwo: z paska tytułu okno da się przesunąć i zamknąć.
        return (fitted, new PixelPoint(
            Math.Max(workingArea.X, Math.Min(position.X, workingArea.Right - width)),
            Math.Max(workingArea.Y, Math.Min(position.Y, workingArea.Bottom - height))));
    }
}
