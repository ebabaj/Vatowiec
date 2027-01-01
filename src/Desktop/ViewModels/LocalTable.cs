using System.Globalization;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.ViewModels;

// ADR-057 krok 6b: listy wczytywane w całości (użytkownicy instalacji, importy JPK) — sortowanie i autofiltr
// w pamięci według tych samych reguł co serwer: TableFilters.Matches/Canonical, puste na końcu.
// Data z godziną filtruje się po dniu czasu polskiego, tak jak na serwerze.
public static class LocalTable
{
    public static T[] Apply<T>(IEnumerable<T> rows, TableDefinition table, TableSort[] sort, TableFilter[] filters, Func<T, string, object?> value) =>
        MainViewModel.SortLocally(Matching(rows, table, filters, value), sort, value);

    public static IEnumerable<T> Matching<T>(IEnumerable<T> rows, TableDefinition table, TableFilter[] filters, Func<T, string, object?> value)
    {
        var known = filters.Select(f => (Filter: f, Column: table.Columns.FirstOrDefault(c => c.Id == f.Column)!)).Where(x => x.Column is not null).ToArray();
        return known.Length == 0 ? rows : rows.Where(row => known.All(x => TableFilters.Matches(x.Filter, x.Column, FilterValue(value(row, x.Column.Id)))));
    }

    public static TableColumnValuesResponse Values<T>(IEnumerable<T> rows, TableDefinition table, string columnId, TableFilter[] others,
        string? search, Func<T, string, object?> value)
    {
        var column = table.Columns.FirstOrDefault(c => c.Id == columnId);
        var numeric = column?.DataType is "Integer" or "Decimal";
        var values = Matching(rows, table, others, value).Select(row => TableFilters.Canonical(FilterValue(value(row, columnId)))).Select(v => column is null ? v : TableFilters.Normal(column, v))
            .Where(v => string.IsNullOrWhiteSpace(search) || v != null && v.Contains(search.Trim(), StringComparison.CurrentCultureIgnoreCase))
            .GroupBy(v => v).Select(g => new TableColumnValue(g.Key, g.Count())).OrderBy(v => v.Value == null)
            .ThenBy(v => numeric && v.Value != null ? decimal.Parse(v.Value, TableFilters.NumberStyle, CultureInfo.InvariantCulture) : 0m)
            .ThenBy(v => v.Value, StringComparer.CurrentCulture).ToArray();
        return new(columnId, values, false);
    }

    private static object? FilterValue(object? value) => value is DateTimeOffset date ? PolishTime.Date(date) : value;
}
