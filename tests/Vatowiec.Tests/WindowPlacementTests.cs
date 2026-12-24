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

    private static Size Frame(Size client) => new(client.Width + BorderWidth, client.Height + BorderHeight);
}
