using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vatowiec.Core.Application;

public sealed record NumberedDocument(string Number, DateOnly Date, string KindSymbol);

// Miejsce numeru w serii: okres zerowania i kolejny numer; Index i Length — położenie kolejnego numeru w tekście.
public sealed record NumberPlace(int Period, int Counter, int Index, int Length);

// ADR-049 pkt 3.2a: numer ewidencyjny ze wzoru serii. Znaczniki: {NR}, {NR:n} (zera do n
// cyfr), {RRRR}, {RR}, {MM}, {SYMBOL}. Pusty wzór oznacza sam kolejny numer.
public static partial class DocumentNumbering
{
    public static int PeriodKey(string? resetPeriod, DateOnly date) => resetPeriod switch
    {
        "Year" => date.Year,
        "Month" => date.Year * 100 + date.Month,
        _ => 0
    };

    public static string Format(string? pattern, int number, DateOnly date, string kindSymbol)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return number.ToString(CultureInfo.InvariantCulture);
        return Token().Replace(pattern, match => match.Groups["name"].Value switch
        {
            "NR" when match.Groups["width"].Success =>
                number.ToString(CultureInfo.InvariantCulture).PadLeft(Math.Min(int.Parse(match.Groups["width"].Value, CultureInfo.InvariantCulture), 18), '0'),
            "NR" => number.ToString(CultureInfo.InvariantCulture),
            "RRRR" => date.Year.ToString("0000", CultureInfo.InvariantCulture),
            "RR" => (date.Year % 100).ToString("00", CultureInfo.InvariantCulture),
            "MM" => date.Month.ToString("00", CultureInfo.InvariantCulture),
            "SYMBOL" => kindSymbol,
            _ => match.Value
        });
    }

    // Data dokumentu, według której seria numeruje i zeruje licznik; null — dokument jej nie ma.
    public static DateOnly? DateOf(string? dateSource, DateOnly? issue, DateOnly? received, DateOnly? sale) => dateSource switch
    {
        "ReceivedDate" => received,
        "SaleDate" => sale,
        _ => issue
    };

    // ADR-092 §11.23: następny numer dokumentu. Licznik wynika z dokumentów, które już mają numer według wzoru, więc numeracja założona w środku roku
    // ciągnie się dalej, numer wpisany ręcznie liczy się tak samo, a usunięcie ostatniego dokumentu nie zostawia luki.
    public static string Next(string? pattern, string? resetPeriod, IEnumerable<NumberedDocument> issued, DateOnly date, string kindSymbol)
    {
        var period = PeriodKey(resetPeriod, date);
        var last = issued.Select(x => Read(pattern, resetPeriod, x)).Where(x => x?.Period == period).Select(x => x!.Counter).DefaultIfEmpty().Max();
        return Format(pattern, last + 1, date, kindSymbol);
    }

    /// <summary>Brakujące numery (§11.24): luki między najniższym i najwyższym użytym. Usunięty najniższy też jest luką, a numery sprzed początku serii — nie.</summary>
    public static int[] Missing(IReadOnlyCollection<int> used, IReadOnlyCollection<int> released)
    {
        if (used.Count == 0) return [];
        var (next, last, taken) = (used.Min(), used.Max(), used.ToHashSet());
        while (next > 1 && released.Contains(next - 1)) next--;
        var missing = new List<int>();
        for (; next < last && missing.Count < MaxMissing; next++) if (!taken.Contains(next)) missing.Add(next);
        return [.. missing];
    }
    // Pomyłka w numerze (np. 20260015) nie może wypisać milionów „brakujących” numerów.
    public const int MaxMissing = 200;

    // Wzór musi mieć licznik i nie może mieć nieznanego znacznika — inaczej wszystkie dokumenty dostałyby ten sam albo błędny numer.
    public static string? PatternProblem(string? pattern)
    {
        if (string.IsNullOrWhiteSpace(pattern)) return null;
        if (!Token().Matches(pattern).Any(x => x.Groups["name"].Value == "NR")) return "Wzór musi zawierać {NR}, na przykład {NR}/{RRRR}.";
        return Token().Replace(pattern, "").IndexOfAny(['{', '}']) < 0 ? null : "Znaczniki wzoru: {NR}, {NR:3} (z zerami, tu do trzech cyfr), {RRRR}, {RR}, {MM}, {SYMBOL}.";
    }

    /// <summary>Miejsce dokumentu w serii odczytane z jego numeru; null — numer nie jest według wzoru. Rok i miesiąc zapisane w numerze mają
    /// pierwszeństwo przed datą dokumentu: 5/12/2026 zostaje numerem z grudnia także wtedy, gdy datę poprawiono na listopad.</summary>
    public static NumberPlace? Read(string? pattern, string? resetPeriod, NumberedDocument document)
    {
        var text = string.IsNullOrWhiteSpace(pattern) ? "{NR}" : pattern;
        var expected = new StringBuilder("^");
        var at = 0;
        var seen = new HashSet<string>();
        foreach (Match token in Token().Matches(text))
        {
            expected.Append(Regex.Escape(text[at..token.Index]));
            var name = token.Groups["name"].Value;
            // Znacznik powtórzony we wzorze ma w numerze tę samą wartość.
            expected.Append(name == "SYMBOL" ? Regex.Escape(document.KindSymbol) : seen.Add(name)
                ? name switch { "NR" => "(?<NR>[0-9]{1,8})", "RRRR" => "(?<RRRR>[0-9]{4})", "RR" => "(?<RR>[0-9]{2})", _ => "(?<MM>0[1-9]|1[0-2])" } : $"\\k<{name}>");
            at = token.Index + token.Length;
        }
        expected.Append(Regex.Escape(text[at..])).Append('$');
        var trimmed = document.Number.Trim();
        if (Regex.Match(trimmed, expected.ToString(), RegexOptions.CultureInvariant | RegexOptions.IgnoreCase) is not { Success: true } found) return null;
        int? Part(string name) => found.Groups[name] is { Success: true } part ? int.Parse(part.Value, CultureInfo.InvariantCulture) : null;
        var (year, month) = (Part("RRRR") ?? (Part("RR") is { } shortYear ? 2000 + shortYear : document.Date.Year), Part("MM") ?? document.Date.Month);
        if (year is < 1 or > 9999) return null;
        var counter = found.Groups["NR"];
        return new(PeriodKey(resetPeriod, new DateOnly(year, month, 1)), Part("NR")!.Value, counter.Index, counter.Length);
    }

    /// <summary>Ten sam numer z innym kolejnym numerem (z zerami według wzoru).</summary>
    public static string With(string? pattern, string number, NumberPlace place, int counter)
    {
        var token = Token().Matches(pattern ?? "").FirstOrDefault(x => x.Groups["name"].Value == "NR")?.Value;
        var text = number.Trim();
        return text[..place.Index] + Format(token, counter, default, "") + text[(place.Index + place.Length)..];
    }

    [GeneratedRegex(@"\{(?<name>NR|RRRR|RR|MM|SYMBOL)(:(?<width>\d{1,2}))?\}", RegexOptions.CultureInvariant)]
    private static partial Regex Token();
}
