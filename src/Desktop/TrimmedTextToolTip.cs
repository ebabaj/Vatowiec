using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace Vatowiec.Desktop;

// ADR-057: dymek z pełną treścią komórki tylko wtedy, gdy tekst się nie mieści.
// Sprawdzane przy najechaniu: pomiar tego samego tekstu bez ograniczenia wysokości
// (tekst zawijany) albo szerokości (tekst w jednym wierszu).
internal static class TrimmedTextToolTip
{
    public static void Attach(TextBlock block)
    {
        block.PointerEntered += (_, _) => ToolTip.SetTip(block, IsTrimmed(block) ? block.Text : null);
    }

    public static bool IsTrimmed(TextBlock block)
    {
        if (string.IsNullOrEmpty(block.Text) || block.Bounds.Width <= 0) return false;
        var wraps = block.TextWrapping != TextWrapping.NoWrap;
        var probe = new TextBlock
        {
            Text = block.Text,
            FontFamily = block.FontFamily,
            FontSize = block.FontSize,
            FontWeight = block.FontWeight,
            FontStyle = block.FontStyle,
            TextWrapping = wraps ? TextWrapping.Wrap : TextWrapping.NoWrap
        };
        probe.Measure(new Size(wraps ? block.Bounds.Width : double.PositiveInfinity, double.PositiveInfinity));
        return wraps ? probe.DesiredSize.Height > block.Bounds.Height + 0.5 : probe.DesiredSize.Width > block.Bounds.Width + 0.5;
    }
}
