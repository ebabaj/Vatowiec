namespace Vatowiec.SharedContracts;

// ADR-057 krok 2: sortowanie tabeli po stronie serwera. Kolumny to identyfikatory z TableCatalog.
public sealed record TableSort(string Column, bool Descending = false);

public static class TableSorts
{
    public const int MaxColumns = 3;

    // Kliknięcie nagłówka: rosnąco → malejąco → bez sortowania. Bez Shift sortuje tylko po tej
    // kolumnie; z Shift dodaje ją jako kolejny poziom (najwyżej MaxColumns) albo zmienia jej kierunek.
    public static TableSort[] Toggle(TableSort[]? current, string column, bool add)
    {
        current ??= [];
        var index = Array.FindIndex(current, s => s.Column == column);
        if (!add)
        {
            if (current.Length == 1 && index == 0) return current[0].Descending ? [] : [current[0] with { Descending = true }];
            return [new(column)];
        }
        if (index < 0) return current.Length >= MaxColumns ? current : [.. current, new(column)];
        if (!current[index].Descending) return current.Select((s, i) => i == index ? s with { Descending = true } : s).ToArray();
        return current.Where((_, i) => i != index).ToArray();
    }

    public static bool Valid(TableSort[]? sort, IEnumerable<string> columns)
    {
        if (sort == null || sort.Length == 0) return true;
        var allowed = columns.ToHashSet(StringComparer.Ordinal);
        return sort.Length <= MaxColumns && sort.All(s => s != null && allowed.Contains(s.Column)) &&
            sort.Select(s => s.Column).Distinct(StringComparer.Ordinal).Count() == sort.Length;
    }

    // Postać do adresu GET: "EffectiveDate:desc,CurrencyCode".
    public static string? Format(TableSort[]? sort) => sort is { Length: > 0 }
        ? string.Join(",", sort.Select(s => s.Column + (s.Descending ? ":desc" : "")))
        : null;

    public static TableSort[]? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return [];
        if (text.Length > 200) return null;
        var result = new List<TableSort>();
        foreach (var part in text.Split(','))
        {
            var pieces = part.Split(':');
            if (pieces.Length > 2 || pieces[0].Length == 0 || !pieces[0].All(char.IsAsciiLetterOrDigit)) return null;
            if (pieces.Length == 2 && pieces[1] is not ("asc" or "desc")) return null;
            result.Add(new(pieces[0], pieces.Length == 2 && pieces[1] == "desc"));
        }
        return result.ToArray();
    }
}
