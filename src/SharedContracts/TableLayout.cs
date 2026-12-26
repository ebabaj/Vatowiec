namespace Vatowiec.SharedContracts;

public sealed record TableLayout(string[] VisibleColumns, string[]? ColumnOrder = null,
    Dictionary<string, double>? ColumnWidths = null, int Version = 2);

public static class TableLayouts
{
    // ADR-079 §9 (uwaga właściciela 2026-12-12: kolumny „Rodzaj” nie dało się zwęzić): wąska kolumna kodu — 24.
    public const double MinimumWidth = 24;
    public const double MaximumWidth = 1200;
    // Includes the existing 8 DIP margins on both sides of the text.
    public static double DefaultWidth(string id) => id is "Name" or "ParentName" ? 266 : 166;
    // Szerokość startowa kolumny: z definicji tabeli (TableColumn.Width), a bez niej — ogólna.
    public static double DefaultWidth(TableColumn column) => column.Width ?? DefaultWidth(column.Id);
    public static bool ValidWidth(double width) => double.IsFinite(width) && width >= MinimumWidth && width <= MaximumWidth;

    public static TableLayout Effective(TableDefinition table, string[] permissions, TableLayout? own, TableLayout? installation)
    {
        var available = table.Available(permissions);
        var selected = own ?? installation;
        var allowed = available.Select(c => c.Id).ToHashSet(StringComparer.Ordinal);
        var order = Order(available, (selected?.ColumnOrder ?? []).Where(allowed.Contains));
        var widths = available.ToDictionary(c => c.Id, c => selected?.ColumnWidths?.TryGetValue(c.Id, out var width) == true && ValidWidth(width)
            ? width : DefaultWidth(c), StringComparer.Ordinal);
        // ADR-089, ADR-092: pole własne albo kolumna domyślnie widoczna, dodane po zapisaniu układu, są widoczne od razu —
        // zapisany układ ich nie zna, więc nikt ich nie ukrył.
        var added = selected?.ColumnOrder is not { } known ? [] : available.Where(c => (OwnColumns.Is(c.Id) || c.DefaultVisible) && !known.Contains(c.Id, StringComparer.Ordinal)).Select(c => c.Id);
        string[] visible = [.. TableCatalog.EffectiveColumns(table, permissions, own?.VisibleColumns, installation?.VisibleColumns).Union(added, StringComparer.Ordinal)];
        return new(visible, order, widths);
    }

    // Kolumna, której zapisany układ nie zna, staje za swoją poprzedniczką z definicji tabeli, a nie na końcu (ADR-092 §11.22).
    private static string[] Order(TableColumn[] available, IEnumerable<string> saved)
    {
        var order = saved.Distinct(StringComparer.Ordinal).ToList();
        if (order.Count == 0) return [.. available.Select(c => c.Id)];
        for (var i = 0; i < available.Length; i++)
            if (!order.Contains(available[i].Id, StringComparer.Ordinal))
                order.Insert(i == 0 ? 0 : order.IndexOf(available[i - 1].Id) + 1, available[i].Id);
        return [.. order];
    }

    public static TableLayout From(TableViewResponse view) => new(view.VisibleColumns, view.ColumnOrder, view.ColumnWidths);
    public static TableColumn[] Visible(TableViewResponse view)
    {
        var columns = view.Columns.ToDictionary(c => c.Id, StringComparer.Ordinal);
        return (view.ColumnOrder ?? view.Columns.OrderBy(c => c.Order).Select(c => c.Id).ToArray())
            .Where(id => view.VisibleColumns.Contains(id, StringComparer.Ordinal) && columns.ContainsKey(id))
            .Select(id => columns[id] with { Width = view.ColumnWidths?.GetValueOrDefault(id, DefaultWidth(columns[id])) ?? DefaultWidth(columns[id]) }).ToArray();
    }
}
