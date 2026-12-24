using System.Globalization;
using Vatowiec.Desktop.Services;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-094: tabela z ekranu jako arkusz — te same kolumny, kolejność, wiersze i wartości, które widzi użytkownik.
public static class TableSheets
{
    public const string Folder = "Arkusze";

    // totals — wartości wiersza „Razem” według kolumn (null — tabela nie ma sumy); totalsLabel — opis w pierwszej kolumnie bez sumy.
    public static byte[] Build(string name, IReadOnlyList<TableColumn> columns, IReadOnlyList<object> rows, IReadOnlyDictionary<string, decimal>? totals = null, string totalsLabel = "Razem")
    {
        object?[]? sum = null;
        if (totals is { Count: > 0 })
        {
            sum = [.. columns.Select(c => totals.TryGetValue(c.Id, out var amount) ? (object?)amount : null)];
            var label = Array.IndexOf(sum, null);
            if (label >= 0) sum[label] = totalsLabel;
        }
        return SpreadsheetFile.Build(name, [.. columns.Select(c => new SheetColumn(c.Label, c.Format, c.Width ?? 120))],
            [.. rows.Select(row => columns.Select(c => Value(TableCells.Cell(row, c.Id), c)).ToArray())], sum);
    }

    // Suma widocznych wierszy — tylko dla tabel, w których każdy wiersz wchodzi do sumy (księga, ewidencja przychodów).
    public static Dictionary<string, decimal> Sum(IEnumerable<TableColumn> columns, IReadOnlyList<object> rows) =>
        columns.Where(c => c.DataType == "Decimal").ToDictionary(c => c.Id, c => rows.Sum(row => TableCells.Cell(row, c.Id) is decimal amount ? amount : 0m));

    // Liczby i daty zostają liczbami i datami (godzina jak na ekranie); reszta — tekst dokładnie taki, jak w komórce tabeli.
    public static object? Value(object? value, TableColumn column) => value switch
    {
        null or string or DateOnly or decimal or double or float => value,
        int or long or short or byte when column.Format is null or "0" => value,
        DateTimeOffset time when column.Format?.Contains("UTC", StringComparison.Ordinal) != true => time.ToLocalTime().DateTime,
        _ => TableCells.Format(value, column)
    };

    // Zawsze nowy plik — wcześniejszy mógł już zostać poprawiony przez użytkownika.
    public static async Task<string> Save(string directory, string name, byte[] content, DateTime now)
    {
        Directory.CreateDirectory(directory);
        var start = PrintFiles.NamePart(name) + "_" + now.ToString("yyyy-MM-dd_HHmmss", CultureInfo.InvariantCulture);
        for (var i = 1; ; i++)
        {
            var path = Path.Combine(directory, start + (i == 1 ? "" : "_" + i) + ".xlsx");
            if (File.Exists(path)) continue;
            await using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write);
            await file.WriteAsync(content);
            return path;
        }
    }
}
