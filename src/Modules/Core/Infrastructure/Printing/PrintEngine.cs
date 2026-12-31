using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json.Nodes;
using System.Text.Unicode;
using Fluid;
using Fluid.Values;

namespace Vatowiec.Core.Infrastructure.Printing;

// Błąd szablonu wydruku (składnia, limit, błąd podczas tworzenia) — komunikat dla administratora instalacji.
public sealed class PrintTemplateException(string message) : Exception(message);

// Dane wydruku: model szablonu (zmienne z polskimi nazwami) i — dla wydruków dzielonych na strony — podział na strony
// liczony przez program (filtr „strony”: liczba wpisów na stronie, każdy miesiąc od nowej strony). Wydruk z kilku części
// dzielonych osobno (np. ewidencja sprzedaży i zakupu) podaje NamedPages: filtr wybiera podział po polu „strona” obiektu,
// na którym go użyto ({% assign strony = e | strony: 24 %}, e.strona = "sprzedaz").
public sealed record PrintModel(JsonObject Data, Func<PageLayout, JsonArray>? Pages = null,
    IReadOnlyDictionary<string, Func<PageLayout, JsonArray>>? NamedPages = null);

// ADR-083: szablony wydruków w języku Liquid (Fluid). Szablon widzi wyłącznie dane z PrintModel; tekst danych jest
// kodowany jako HTML; limity kroków, wielkości wyniku, kolekcji i czasu chronią serwer przed błędnym szablonem.
public static class PrintEngine
{
    public const int MaxTemplateLength = 1_000_000;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    private const string PagesKey = "Vatowiec.Pages", NamedPagesKey = "Vatowiec.NamedPages";
    internal static readonly FluidParser Parser = new();
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");
    // Separator tysięcy — zwykła spacja (twarda spacja kultury pl-PL byłaby kodowana jako &#xA0;); kwoty w szablonach
    // domyślnych są w komórkach bez łamania wierszy.
    private static readonly NumberFormatInfo Numbers = new() { NumberDecimalSeparator = ",", NumberGroupSeparator = " ", NegativeSign = "-" };
    private static readonly TextEncoder Html = HtmlEncoder.Create(UnicodeRanges.All);
    private static readonly TemplateOptions Options = new TemplateOptionsBuilder()
        .WithCultureInfo(Polish)
        .WithMaxRecursion(50)
        .WithMaxSteps(50_000_000)
        .WithMaxOutputSize(100_000_000)
        .WithMaxCollectionSize(1_000_000)
        .AddFilter("kwota", (input, _, context) => Format(input, "#,##0.00", context))
        .AddFilter("ilosc", (input, _, context) => Format(input, "#,##0.####", context))
        .AddFilter("liczba", (input, arguments, context) => Format(input, arguments.Count > 0
            ? "#,##0." + new string('0', Math.Clamp((int)arguments.At(0).ToNumberValue(context), 0, 10)) : "#,##0.##", context))
        .AddFilter("strony", Pages)
        .Build();

    private static ValueTask<FluidValue> Format(FluidValue input, string format, TemplateContext context)
    {
        if (input.IsNil() || input.Type == FluidValues.String && input.ToStringValue(context).Length == 0) return new(StringValue.Empty);
        return new(StringValue.Create(input.ToNumberValue(context).ToString(format.TrimEnd('.'), Numbers)));
    }

    // {% assign strony = ksiega | strony: 25 %} albo strony: 25, true (każdy miesiąc od nowej strony). Argumenty wysokosc, czcionka i kolumny
    // (PageLayout) dzielą wydruk także według wysokości wierszy.
    private static async ValueTask<FluidValue> Pages(FluidValue input, FilterArguments arguments, TemplateContext context)
    {
        Func<PageLayout, JsonArray>? pages = null;
        if (context.AmbientValues.TryGetValue(NamedPagesKey, out var named) && named is IReadOnlyDictionary<string, Func<PageLayout, JsonArray>> parts)
        {
            var key = (await input.GetValueAsync("strona", context)).ToStringValue(context);
            parts.TryGetValue(key, out pages);
        }
        else if (context.AmbientValues.TryGetValue(PagesKey, out var value)) pages = value as Func<PageLayout, JsonArray>;
        if (pages is null) return FluidValue.Create(new JsonArray(), context.Options);
        var rows = arguments.Count > 0 ? (int)arguments.At(0).ToNumberValue(context) : 25;
        var monthly = arguments.Count > 1 && arguments.At(1).ToBooleanValue(context);
        decimal Named(string name, decimal missing) => arguments.HasNamed(name) ? arguments[name].ToNumberValue(context) : missing;
        var layout = new PageLayout(rows, monthly, Math.Clamp(Named("wysokosc", 0), 0, 10_000), Math.Clamp(Named("czcionka", 7.5m), 1, 100),
            arguments.HasNamed("kolumny") ? PageLayout.ParseColumns(arguments["kolumny"].ToStringValue(context)) : null);
        return FluidValue.Create(pages(layout), context.Options);
    }

    // Składnia szablonu — null, gdy poprawna; inaczej opis błędu (z miejscem w szablonie).
    public static string? SyntaxError(string? content)
    {
        if (string.IsNullOrWhiteSpace(content)) return "Szablon jest pusty.";
        if (content.Length > MaxTemplateLength) return $"Szablon jest za długi (najwyżej {MaxTemplateLength:N0} znaków).";
        return Parser.TryParse(content, out _, out var error) ? null : "Błąd składni szablonu: " + error;
    }

    public static async Task<string> Render(string content, PrintModel model, CancellationToken ct)
    {
        if (SyntaxError(content) is { } syntax) throw new PrintTemplateException(syntax);
        content = PrintFooter.Conditional(content);
        Parser.TryParse(content, out var template, out _);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(Timeout);
        var context = new TemplateContext(model.Data, Options) { CancellationToken = timeout.Token };
        if (model.Pages is { } pages) context.AmbientValues[PagesKey] = pages;
        if (model.NamedPages is { } named) context.AmbientValues[NamedPagesKey] = named;
        try
        {
            return await template!.RenderAsync(context, Html);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new PrintTemplateException($"Tworzenie wydruku trwało dłużej niż {Timeout.TotalSeconds:0} s — sprawdź pętle w szablonie.");
        }
        catch (Exception error) when (error is not (OperationCanceledException or PrintTemplateException))
        {
            throw new PrintTemplateException("Błąd podczas tworzenia wydruku (komunikat silnika szablonów: " + error.Message + ").");
        }
    }
}
