using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-111 §7: podział wydruku na strony, które mieszczą się na kartce. Szablon podaje w filtrze „strony” miejsce na wiersze (wysokosc, mm),
// wielkość pisma tabeli (czcionka, pt) i szerokości kolumn z długimi tekstami (kolumny, mm), a program szacuje wysokość każdego wiersza
// i zaczyna nową stronę, zanim zabraknie miejsca. Bez wysokości liczy się tylko liczba wierszy, jak w szablonach sprzed tej zmiany.
public sealed record PageLayout(int Rows, bool Monthly = false, decimal Height = 0, decimal Font = 7.5m, PageColumn[]? Columns = null)
{
    // Interlinia tabel w szablonach (CSS line-height: 1.25) oraz odstępy i ramka wiersza (padding 1px + linia 1px).
    private const decimal LineHeight = 1.25m, PointMm = 0.352778m, RowFrameMm = 0.8m;

    public decimal RowHeight(JsonObject row)
    {
        var lines = Columns is { Length: > 0 } columns ? columns.Max(x => x.Lines(row, Font)) : 1;
        return Lines(Math.Max(1, lines));
    }

    public decimal Lines(int count) => count * Font * LineHeight * PointMm + RowFrameMm;

    // „nr_dowodu+nr_ksef:6=42; kontrahent_nazwa=50” — kolumna o szerokości w mm; „+” oddziela teksty zaczynane od nowej linii,
    // a „:6” to mniejsze pismo danego tekstu w punktach.
    public static PageColumn[] ParseColumns(string? text)
    {
        var columns = new List<PageColumn>();
        foreach (var item in (text ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var sides = item.Split('=', StringSplitOptions.TrimEntries);
            if (sides.Length != 2 || !Number(sides[1], out var width)) throw Invalid(item);
            var parts = new List<(string, decimal?)>();
            foreach (var part in sides[0].Split('+', StringSplitOptions.TrimEntries))
            {
                var field = part.Split(':', StringSplitOptions.TrimEntries);
                decimal font = 0;
                if (field.Length > 2 || field[0].Length == 0 || field.Length == 2 && !Number(field[1], out font)) throw Invalid(item);
                parts.Add((field[0], field.Length == 2 ? font : null));
            }
            columns.Add(new(width, [.. parts]));
        }
        return [.. columns];
    }

    private static bool Number(string text, out decimal value) =>
        decimal.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value) && value is > 0 and < 1000;

    private static PrintTemplateException Invalid(string item) =>
        new($"Podział na strony: nie rozumiem opisu kolumny „{item}”. Wpisz np. „nr_dowodu+nr_ksef:6=42” (pola, szerokość w mm).");
}

public sealed record PageColumn(decimal Width, (string Field, decimal? Font)[] Parts)
{
    // Odstępy i ramka komórki (padding 2px z obu stron + linia 1px) oraz zapas na różnice rysowania pisma.
    private const decimal FrameMm = 1.35m, Reserve = 0.97m, PointMm = 0.352778m;

    public int Lines(JsonObject row, decimal font) => Parts.Sum(x => row[x.Field] is { } value
        ? TextLines(value.ToString(), (Width - FrameMm) * Reserve / ((x.Font ?? font) * PointMm)) : 0);

    // Liczba linii tekstu w szerokości podanej w wielokrotności wielkości pisma. Łamanie jak w przeglądarce: po odstępie i łączniku,
    // a słowo dłuższe od linii — w dowolnym miejscu.
    public static int TextLines(string text, decimal width)
    {
        var limit = Math.Max(1000, (int)(width * 1000));
        var lines = 0;
        foreach (var paragraph in text.Split('\n'))
        {
            if (string.IsNullOrWhiteSpace(paragraph)) continue;
            lines++;
            var used = 0;
            foreach (var word in Words(paragraph))
            {
                var size = Size(word.TrimEnd());
                if (used > 0 && used + size > limit) { lines++; used = 0; }
                foreach (var letter in word)
                {
                    var advance = Advance(letter);
                    if (used + advance > limit && !char.IsWhiteSpace(letter)) { lines++; used = 0; }
                    used += advance;
                }
            }
        }
        return lines;
    }

    private static IEnumerable<string> Words(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length; i++)
            if ((text[i] == ' ' || text[i] == '-') && i + 1 < text.Length && text[i + 1] != ' ')
            {
                yield return text[start..(i + 1)];
                start = i + 1;
            }
        if (start < text.Length) yield return text[start..];
    }

    private static int Size(string text) => text.Sum(Advance);

    // Szerokości znaków Segoe UI (32–126) w tysięcznych wielkości pisma; litery z ogonkami jak bez nich.
    private static readonly short[] Widths =
    [
        274, 284, 392, 591, 539, 818, 800, 230, 302, 302, 417, 684, 217, 400, 217, 390, 539, 539, 539, 539, 539, 539, 539, 539, 539, 539, 217, 217, 684, 684, 684, 448,
        955, 645, 573, 619, 701, 506, 488, 686, 710, 266, 357, 580, 471, 898, 748, 754, 560, 754, 598, 531, 524, 687, 621, 934, 590, 553, 570, 302, 379, 302, 684, 415,
        268, 509, 588, 462, 589, 523, 313, 589, 566, 242, 242, 497, 242, 861, 566, 586, 588, 589, 348, 424, 339, 566, 479, 723, 459, 484, 452, 302, 239, 302, 684
    ];

    private static int Advance(char letter)
    {
        if (letter is >= ' ' and <= '~') return Widths[letter - ' '];
        if (letter == 'ł') return Widths['l' - ' '];
        if (letter == 'Ł') return Widths['L' - ' '];
        if (char.IsWhiteSpace(letter)) return Widths[0];
        var plain = letter.ToString().IsNormalized(NormalizationForm.FormD) || char.IsSurrogate(letter) ? letter : letter.ToString().Normalize(NormalizationForm.FormD)[0];
        return plain is >= ' ' and <= '~' ? Widths[plain - ' '] : 1000;
    }
}

// Miejsce na bieżącej stronie: przed dodaniem wpisu program pyta, czy zmieści się razem z podsumowaniem, które musi stać pod nim.
public sealed class PageSpace(PageLayout layout)
{
    private readonly int limit = layout.Rows is < 1 or > 100_000 ? 100_000 : layout.Rows;
    private int rows;
    private decimal used;

    public bool Fits(JsonObject row, int summaryRows = 0) =>
        rows < limit && (used == 0 || layout.Height <= 0 || used + layout.RowHeight(row) + summaryRows * layout.Lines(1) <= layout.Height);

    public bool FitsSummary(int summaryRows) => used == 0 || layout.Height <= 0 || used + summaryRows * layout.Lines(1) <= layout.Height;

    public void Add(JsonObject row) { rows++; used += layout.RowHeight(row); }
    public void AddSummary(int summaryRows) => used += summaryRows * layout.Lines(1);
    public void NewPage() { rows = 0; used = 0; }

    // Wolne miejsce w mm (zmienna strona.wolne_miejsce); null — szablon nie podał wysokości.
    public decimal? Left => layout.Height <= 0 ? null : Math.Max(0, Math.Round(layout.Height - used, 1));
}
