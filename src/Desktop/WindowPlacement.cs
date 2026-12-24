using Avalonia;

namespace Vatowiec.Desktop;

/// <summary>Rozmiar i położenie okna przy otwarciu: całe okno razem z paskiem tytułu w obszarze roboczym ekranu.</summary>
public static class WindowPlacement
{
    /// <param name="workingArea">Obszar ekranu bez paska zadań, w pikselach.</param>
    /// <param name="client">Rozmiar treści okna (Width/Height), bez ramki, w jednostkach niezależnych od powiększenia.</param>
    /// <param name="frame">Rozmiar okna razem z ramką i paskiem tytułu, w tych samych jednostkach.</param>
    /// <param name="position">Lewy górny róg okna z ramką, w pikselach.</param>
    public static (Size Client, PixelPoint Position) Fit(PixelRect workingArea, double scaling, Size client, Size frame, PixelPoint position)
    {
        var border = new Size(Math.Max(0, frame.Width - client.Width), Math.Max(0, frame.Height - client.Height));
        var fitted = new Size(Math.Min(client.Width, workingArea.Width / scaling - border.Width),
            Math.Min(client.Height, workingArea.Height / scaling - border.Height));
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
