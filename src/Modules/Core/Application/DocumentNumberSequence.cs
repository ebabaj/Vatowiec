using System.Globalization;
using System.Text.RegularExpressions;

namespace Vatowiec.Core.Application;

public sealed record IssuedNumber(string Number, DateOnly Date);

// ADR-092 §11.22: kolejny numer własnego dokumentu sprzedaży według dotychczasowych numerów tego rodzaju. Numer ma jeden licznik, a pozostałe
// liczby to rok i miesiąc wystawienia. Gdy układu nie da się ustalić jednoznacznie, wyniku nie ma — numer wpisuje użytkownik.
public static partial class DocumentNumberSequence
{
    private enum Role { Counter, Year, Month }
    private sealed record Parsed(int[] Values, string[] Texts, DateOnly Date);

    [GeneratedRegex("[0-9]+")]
    private static partial Regex Digits();

    public static string? Next(IReadOnlyCollection<IssuedNumber> issued, DateOnly date)
    {
        var numbers = issued.Where(x => x.Date.Year == date.Year).ToArray();
        if (numbers.Length == 0) numbers = [.. issued.Where(x => x.Date.Year == date.Year - 1)];
        if (numbers.Length == 0 || numbers.Select(x => Digits().Replace(x.Number.Trim(), "#")).Distinct().Count() != 1) return null;
        var rows = new List<Parsed>();
        foreach (var x in numbers)
        {
            string[] texts = [.. Digits().Matches(x.Number).Select(m => m.Value)];
            if (texts.Length == 0 || texts.Any(t => t.Length > 9)) return null;
            rows.Add(new([.. texts.Select(t => int.Parse(t, CultureInfo.InvariantCulture))], texts, x.Date));
        }
        var layouts = Layouts(rows[0].Values.Length).Where(l => Fits(l, rows)).ToArray();
        // „1/2027” ze stycznia: jedynka pasuje też do miesiąca, ale liczba równa rokowi we wszystkich numerach jest rokiem, a nie licznikiem.
        if (layouts.Length > 1) layouts = [.. layouts.Where(l => l.Contains(Role.Year) || !rows.All(x => IsYear(x, Array.IndexOf(l, Role.Counter))))];
        return layouts is [var layout] && Counter(layout, rows, date) is { } counter ? Format(numbers[0].Number.Trim(), layout, rows, counter, date) : null;
    }

    // Każda liczba ma swoją rolę: dokładnie jeden licznik, najwyżej jeden rok i jeden miesiąc.
    private static IEnumerable<Role[]> Layouts(int count)
    {
        if (count > 3) yield break;
        for (var code = 0; code < Math.Pow(3, count); code++)
        {
            var layout = new Role[count];
            for (int i = 0, rest = code; i < count; i++, rest /= 3) layout[i] = (Role)(rest % 3);
            if (layout.Count(x => x == Role.Counter) == 1 && layout.Count(x => x == Role.Year) <= 1 && layout.Count(x => x == Role.Month) <= 1) yield return layout;
        }
    }

    private static bool Fits(Role[] layout, List<Parsed> rows) =>
        rows.All(x => layout.Select((role, i) => role switch
        {
            Role.Year => IsYear(x, i),
            Role.Month => x.Texts[i].Length <= 2 && x.Values[i] == x.Date.Month,
            _ => true
        }).All(ok => ok)) &&
        rows.GroupBy(x => (Month: layout.Contains(Role.Month) ? x.Date.Month : 0, Counter: Count(layout, x))).All(g => g.Count() == 1);

    private static bool IsYear(Parsed row, int place) =>
        row.Texts[place].Length == 4 && row.Values[place] == row.Date.Year || row.Texts[place].Length == 2 && row.Values[place] == row.Date.Year % 100;

    private static int Count(Role[] layout, Parsed row) => row.Values[Array.IndexOf(layout, Role.Counter)];

    private static int? Counter(Role[] layout, List<Parsed> rows, DateOnly date)
    {
        var sameYear = rows[0].Date.Year == date.Year;
        var top = rows.Max(x => Count(layout, x));
        if (!layout.Contains(Role.Month)) return sameYear || !layout.Contains(Role.Year) ? top + 1 : 1;
        var months = rows.GroupBy(x => x.Date.Month).OrderBy(g => g.Key).Select(g => (Month: g.Key, Min: g.Min(x => Count(layout, x)), Max: g.Max(x => Count(layout, x)))).ToArray();
        if (sameYear && months.FirstOrDefault(x => x.Month == date.Month) is { Month: > 0 } current)
            // Licznik ciągły w całym roku rośnie od największego numeru, a nie od największego w tym miesiącu.
            return months.Any(x => x.Month != date.Month && x.Max >= current.Min) || months.Length == 1 ? current.Max + 1 : top + 1;
        // Pierwszy dokument miesiąca: czy licznik zaczyna się od nowa, mówią dopiero co najmniej dwa wcześniejsze miesiące.
        if (months.Length < 2) return null;
        var pairs = months.Zip(months.Skip(1)).ToArray();
        if (pairs.All(x => x.Second.Min <= x.First.Max)) return 1;
        return sameYear && pairs.All(x => x.Second.Min > x.First.Max) ? top + 1 : null;
    }

    private static string? Format(string sample, Role[] layout, List<Parsed> rows, int counter, DateOnly date)
    {
        var parts = new string[layout.Length];
        for (var i = 0; i < layout.Length; i++)
        {
            var texts = rows.Select(x => x.Texts[i]).ToArray();
            // Zera na początku tylko wtedy, gdy dotychczasowe numery je mają.
            var padded = texts.Where(t => t.Length > 1 && t[0] == '0').Select(t => t.Length).Distinct().ToArray();
            if (padded.Length > 1) return null;
            var width = padded is [var one] ? one : 1;
            if (layout[i] == Role.Month && date.Month < 10 && padded.Length == 0 && texts.All(t => t.Length == 2)) return null;
            parts[i] = layout[i] switch
            {
                Role.Year => texts[0].Length == 4 ? date.Year.ToString("0000", CultureInfo.InvariantCulture) : (date.Year % 100).ToString("00", CultureInfo.InvariantCulture),
                Role.Month => date.Month.ToString(new string('0', width), CultureInfo.InvariantCulture),
                _ => counter.ToString(new string('0', width), CultureInfo.InvariantCulture)
            };
        }
        var place = 0;
        return Digits().Replace(sample, _ => parts[place++]);
    }
}
