using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-057 krok 3: autofiltr kolumny jak w arkuszu. Values — zaznaczone wartości w postaci
// kanonicznej (TableFilters.Canonical), Empty — „(puste)”, From/To — zakres dla dat i liczb.
public sealed record TableFilter(string Column, string[]? Values = null, bool Empty = false, string? From = null, string? To = null)
{
    public override string ToString() => $"TableFilter {Column} (wartości chronione)";
}

// Wartość kolumny z liczbą wierszy (przy pozostałych filtrach). Value == null oznacza „(puste)”.
public sealed record TableColumnValue(string? Value, int Count);
public sealed record TableColumnValuesResponse(string Column, TableColumnValue[] Values, bool More);

public sealed record ContractorColumnValuesRequest(ContractorSearchRequest Table, string Column, string? Search = null)
{
    public override string ToString() => $"ContractorColumnValuesRequest {Column} (filtry chronione)";
}

// ADR-092 §11.25: listy pokazują tylko rekordy aktywne, a nieaktywne — na życzenie. Autofiltr kolumny „Status” sam mówi, co pokazać,
// więc przy nim (i w liście wartości tej kolumny) nic nie jest ukryte.
public static class ActiveRows
{
    public const string Column = "IsActive";
    public static bool Hides(bool showInactive, TableFilter[]? filters, string? valuesOf = null) =>
        !showInactive && valuesOf != Column && filters?.Any(x => x.Column == Column) != true;
}

public static class TableFilters
{
    public const int MaxValues = 1000;
    public const int ValueListLimit = 1000;
    public const int MaxValueLength = 4000; // najdłuższe pola tekstowe tabel (uwagi, opisy)
    // Liczby w postaci kanonicznej: tylko znak i kropka dziesiętna (bez separatora tysięcy).
    public const NumberStyles NumberStyle = NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint;

    // Lista wartości ma sens dla tekstu, znaczników, dat i liczb; datę z godziną filtrujemy zakresem.
    public static bool HasValueList(TableColumn column) => column.DataType != "DateTime";
    public static bool HasRange(TableColumn column) => column.DataType is "Date" or "DateTime" or "Decimal" or "Integer";

    public static bool Valid(TableFilter[]? filters, IEnumerable<TableColumn> columns)
    {
        if (filters == null || filters.Length == 0) return true;
        var byId = columns.ToDictionary(c => c.Id, StringComparer.Ordinal);
        if (filters.Select(f => f?.Column).Distinct(StringComparer.Ordinal).Count() != filters.Length) return false;
        foreach (var filter in filters)
        {
            // Searchable = false: kolumna bez autofiltru (np. wartość liczona poza SQL, jak Lp. JPK).
            if (filter == null || !byId.TryGetValue(filter.Column, out var column) || !column.Searchable) return false;
            if (filter.Values == null && !filter.Empty && filter.From == null && filter.To == null) return false;
            if (filter.Values != null && (!HasValueList(column) || filter.Values.Length > MaxValues ||
                filter.Values.Any(v => v == null || v.Length > MaxValueLength || !ValidValue(column, v)))) return false;
            if ((filter.From != null || filter.To != null) && !HasRange(column)) return false;
            if (filter.From != null && !ValidValue(column, filter.From) || filter.To != null && !ValidValue(column, filter.To)) return false;
        }
        return true;
    }

    // ADR-079 §19: filtr „tylko ta wartość” z komórki. Pusta komórka — „(puste)”; kolumna z godziną filtruje się zakresem, więc cały dzień czasu polskiego.
    public static TableFilter For(TableColumn column, object? value)
    {
        if (value is DateTimeOffset moment) value = PolishTime.Date(moment);
        if (Canonical(value) is not { } text) return new(column.Id, Empty: true);
        return HasValueList(column) ? new(column.Id, [Normal(column, text)!]) : new(column.Id, From: text, To: text);
    }

    // Wartość filtru: 100,00 i 100 to w kolumnie liczbowej ta sama wartość.
    public static string? Normal(TableColumn column, string? canonical) =>
        column.DataType is "Decimal" or "Integer" && decimal.TryParse(canonical, NumberStyle, CultureInfo.InvariantCulture, out var number)
            ? number.ToString("0.############################", CultureInfo.InvariantCulture) : canonical;

    private static bool ValidValue(TableColumn column, string value) => column.DataType switch
    {
        "Boolean" => value is "true" or "false",
        "Date" or "DateTime" => DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _),
        "Decimal" => decimal.TryParse(value, NumberStyle, CultureInfo.InvariantCulture, out _),
        "Integer" => long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out _),
        _ => true
    };

    // Ta sama reguła co na serwerze, dla list trzymanych w całości w pamięci (np. słownik walut).
    public static bool Matches(TableFilter filter, TableColumn column, object? value)
    {
        var canonical = Canonical(value);
        if (filter.Values != null || filter.Empty)
        {
            var listed = canonical == null ? filter.Empty : filter.Values?.Any(x => string.Equals(Normal(column, x), Normal(column, canonical), StringComparison.Ordinal)) == true;
            if (!listed) return false;
        }
        if (filter.From == null && filter.To == null) return true;
        if (canonical == null) return false;
        if (column.DataType is "Decimal" or "Integer")
        {
            var number = decimal.Parse(canonical, NumberStyle, CultureInfo.InvariantCulture);
            return (filter.From == null || number >= decimal.Parse(filter.From, NumberStyle, CultureInfo.InvariantCulture)) &&
                (filter.To == null || number <= decimal.Parse(filter.To, NumberStyle, CultureInfo.InvariantCulture));
        }
        return (filter.From == null || string.CompareOrdinal(canonical, filter.From) >= 0) &&
            (filter.To == null || string.CompareOrdinal(canonical, filter.To) <= 0);
    }

    // Postać kanoniczna wartości (wspólna dla serwera i klienta); pusty tekst i null → null.
    public static string? Canonical(object? value) => value switch
    {
        null => null,
        string { Length: 0 } => null,
        string text => text,
        bool flag => flag ? "true" : "false",
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTimeOffset date => PolishTime.Date(date).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        decimal number => number.ToString(CultureInfo.InvariantCulture),
        IFormattable other => other.ToString(null, CultureInfo.InvariantCulture),
        _ => value.ToString()
    };
}

// ADR-079 §9–§10: liczba wierszy tabeli na pasku stanu — pasujących do kryteriów listy (szukanie, filtry ekranu,
// autofiltr) i wszystkich w zakresie ekranu (np. okres, rejestr, rola). Liczy serwer tam, gdzie lista przychodzi porcjami.
public sealed record TableCountResponse(int Matching, int Total);
