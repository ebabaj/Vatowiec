using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Threading;

namespace Vatowiec.Desktop;

// ADR-068: pływający napis (Latarnia KSeF na pasku stanu). Tekst przesuwa się w lewo w pętli; najechanie myszą
// zatrzymuje ruch, żeby dało się go przeczytać. Bez tekstu i poza oknem zegar nie działa.
public sealed class MarqueeText : Control
{
    public static readonly StyledProperty<string?> TextProperty = AvaloniaProperty.Register<MarqueeText, string?>(nameof(Text));
    public static readonly StyledProperty<IBrush?> ForegroundProperty = AvaloniaProperty.Register<MarqueeText, IBrush?>(nameof(Foreground), Brushes.Black);
    public static readonly StyledProperty<double> FontSizeProperty = AvaloniaProperty.Register<MarqueeText, double>(nameof(FontSize), 14);
    public static readonly StyledProperty<double> SpeedProperty = AvaloniaProperty.Register<MarqueeText, double>(nameof(Speed), 50);

    private const double Gap = 80;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(30) };
    private DateTime lastTick = DateTime.UtcNow;
    private double offset;
    private FormattedText? formatted;

    static MarqueeText()
    {
        AffectsMeasure<MarqueeText>(TextProperty, FontSizeProperty);
        AffectsRender<MarqueeText>(ForegroundProperty);
    }

    public MarqueeText()
    {
        ClipToBounds = true;
        timer.Tick += (_, _) => Step();
    }

    public string? Text { get => GetValue(TextProperty); set => SetValue(TextProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }
    public double FontSize { get => GetValue(FontSizeProperty); set => SetValue(FontSizeProperty, value); }
    // Prędkość w pikselach na sekundę.
    public double Speed { get => GetValue(SpeedProperty); set => SetValue(SpeedProperty, value); }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == TextProperty || change.Property == FontSizeProperty || change.Property == ForegroundProperty)
        {
            formatted = null;
            if (change.Property == TextProperty) offset = 0;
            UpdateTimer();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e) { base.OnAttachedToVisualTree(e); UpdateTimer(); }
    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e) { timer.Stop(); base.OnDetachedFromVisualTree(e); }
    protected override void OnPointerEntered(Avalonia.Input.PointerEventArgs e) { base.OnPointerEntered(e); timer.Stop(); }
    protected override void OnPointerExited(Avalonia.Input.PointerEventArgs e) { base.OnPointerExited(e); UpdateTimer(); }

    private void UpdateTimer()
    {
        if (string.IsNullOrEmpty(Text) || VisualRoot is null || IsPointerOver) { timer.Stop(); return; }
        lastTick = DateTime.UtcNow;
        timer.Start();
    }

    private FormattedText Formatted() => formatted ??= new FormattedText(Text ?? "", CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface(FontFamily.Default, FontStyle.Normal, FontWeight.SemiBold), FontSize, Foreground ?? Brushes.Black);

    private void Step()
    {
        var now = DateTime.UtcNow;
        var elapsed = (now - lastTick).TotalSeconds;
        lastTick = now;
        var width = Formatted().Width + Gap;
        offset = (offset + Speed * Math.Clamp(elapsed, 0, 0.2)) % width;
        InvalidateVisual();
    }

    protected override Size MeasureOverride(Size availableSize) => new(0, Formatted().Height);

    public override void Render(DrawingContext context)
    {
        if (string.IsNullOrEmpty(Text)) return;
        var text = Formatted();
        var width = text.Width + Gap;
        var y = Math.Max(0, (Bounds.Height - text.Height) / 2);
        // Start z prawej krawędzi, potem kolejne kopie co szerokość tekstu z odstępem — ciągła pętla.
        for (var x = Bounds.Width - offset - width * Math.Ceiling((Bounds.Width - offset) / width); x < Bounds.Width; x += width)
            if (x + text.Width > 0) context.DrawText(text, new Point(x, y));
    }
}
