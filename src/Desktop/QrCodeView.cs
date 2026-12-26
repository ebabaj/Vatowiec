using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Net.Codecrete.QrCodeGenerator;

namespace Vatowiec.Desktop;

// ADR-101: kod QR rysowany wprost na ekranie — ciemne pola na jasnym tle z ramką 4 pól, której wymaga czytnik.
public sealed class QrCodeView : Control
{
    private const int Border = 4;
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<QrCodeView, string?>(nameof(Text));
    public static readonly StyledProperty<IBrush?> DarkProperty = AvaloniaProperty.Register<QrCodeView, IBrush?>(nameof(Dark));
    public static readonly StyledProperty<IBrush?> LightProperty = AvaloniaProperty.Register<QrCodeView, IBrush?>(nameof(Light));

    static QrCodeView() => AffectsRender<QrCodeView>(TextProperty, DarkProperty, LightProperty);

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public IBrush? Dark { get => GetValue(DarkProperty); set => SetValue(DarkProperty, value); }
    public IBrush? Light { get => GetValue(LightProperty); set => SetValue(LightProperty, value); }

    // Standard ZBP wymaga UTF-8. EncodeText wybiera dla polskich liter inne kodowanie i dodaje znacznik ECI, którego część czytników nie zna.
    public static QrCode Encode(string text) => QrCode.EncodeBinary(System.Text.Encoding.UTF8.GetBytes(text), QrCode.Ecc.Low, omitEci: true);

    public override void Render(DrawingContext context)
    {
        if (string.IsNullOrEmpty(Text) || Dark is null || Light is null) return;
        var code = Encode(Text);
        // Pole kodu ma całą liczbę pikseli ekranu, żeby krawędzie były ostre.
        var scale = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var cells = code.Size + 2 * Border;
        var cell = Math.Max(1, Math.Floor(Math.Min(Bounds.Width, Bounds.Height) * scale / cells)) / scale;
        context.FillRectangle(Light, new Rect(0, 0, cell * cells, cell * cells));
        for (var y = 0; y < code.Size; y++)
            for (var x = 0; x < code.Size; x++)
                if (code.GetModule(x, y)) context.FillRectangle(Dark, new Rect((x + Border) * cell, (y + Border) * cell, cell, cell));
    }
}
