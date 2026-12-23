using System.Globalization;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop;

// ADR-079: wspólny mechanizm edycji komórek. Rodzaj edytora wynika z typu kolumny katalogu (TableColumn.DataType);
// model widoku może go zawęzić dla konkretnej kolumny (słownik, wyszukiwanie odwołania) przez TableCells.CellEditor.
public static class CellEditorKinds
{
    public const string Text = "Text";
    public const string Integer = "Integer";
    public const string Decimal = "Decimal";
    public const string Date = "Date";
    public const string Boolean = "Boolean";
    // Pozycja słownika: wyłącznie wartość z listy — dowolnego tekstu nie zapisujemy jako identyfikatora pozycji.
    public const string Choice = "Choice";
    // Miesiąc RRRRMM (np. miesiąc ewidencji VAT): wpisany jako 2026-11, 11.2026 albo 202611.
    public const string Month = "Month";
    // Odwołanie do innego rekordu (np. kontrahent) — wyszukiwanie, zapisuje się tylko wybrana pozycja.
    public const string Lookup = "Lookup";
}

// Pozycja listy edytora: Value — wartość zapisywana (kod, identyfikator), Label — tekst widoczny w komórce.
public sealed record CellChoice(string? Value, string Label)
{
    public override string ToString() => Label;
}

// Selected — zapisana wartość pozycji (np. Id), gdy komórka pokazuje tylko jej nazwę.
public sealed record CellEditorSpec(string Kind, IReadOnlyList<CellChoice>? Choices = null,
    Func<string, CancellationToken, Task<IReadOnlyList<CellChoice>>>? Search = null, string? Selected = null)
{
    public static CellEditorSpec For(TableColumn column) => column.Choices is { } list ? new(CellEditorKinds.Choice, [new(null, "(brak)"), .. list.Select(x => new CellChoice(x, x))]) : new(column.DataType switch
    {
        "Boolean" => CellEditorKinds.Boolean,
        "Date" => CellEditorKinds.Date,
        "Decimal" => CellEditorKinds.Decimal,
        "Integer" => CellEditorKinds.Integer,
        _ => CellEditorKinds.Text
    });
}

// Wartości wpisane w komórkę: zamiana na postać kanoniczną (jak TableFilters.Canonical — daty yyyy-MM-dd, liczby
// z kropką) i komunikat błędu walidacji. Liczby — UserNumbers (stabilizacja 3), bez osobnych reguł.
public static class CellValues
{
    private static readonly string[] DateFormats = ["dd.MM.yyyy", "d.M.yyyy", "dd.MM.yy", "d.M.yy", "yyyy-MM-dd", "ddMMyyyy", "dd-MM-yyyy", "dd/MM/yyyy"];

    public static bool TryDate(string text, out DateOnly date) =>
        DateOnly.TryParseExact(text.Trim(), DateFormats, CultureInfo.GetCultureInfo("pl-PL"), DateTimeStyles.None, out date);

    public static bool TryMonth(string text, out int month)
    {
        month = 0;
        var parts = text.Trim().Split('-', '.', '/', ' ');
        var digits = parts.Length == 2 ? parts[0].Length == 4 ? parts[0] + parts[1].PadLeft(2, '0') : parts[1] + parts[0].PadLeft(2, '0') : text.Trim();
        return digits.Length == 6 && int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out month) && TablePeriods.ValidMonth(month);
    }

    // null — wartość pusta (wyczyszczenie pola). Error != null — wartość nie nadaje się do zapisu.
    public static (string? Value, string? Error) Normalize(string kind, string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        var trimmed = text.Trim();
        switch (kind)
        {
            case CellEditorKinds.Date:
                return TryDate(trimmed, out var date)
                    ? (date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), null)
                    : (trimmed, "Nieprawidłowa data. Wpisz datę w postaci dd.mm.rrrr (np. 05.12.2026).");
            case CellEditorKinds.Decimal:
                return UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(trimmed), out var number)
                    ? (number.ToString(CultureInfo.InvariantCulture), null)
                    : (trimmed, "Nieprawidłowa liczba. Wpisz liczbę z przecinkiem albo kropką dziesiętną (np. 1234,56).");
            case CellEditorKinds.Integer:
                return UserNumbers.TryDecimal(UserNumbers.WithoutDigitSpaces(trimmed), out var whole) && whole == decimal.Truncate(whole)
                    ? (whole.ToString("0", CultureInfo.InvariantCulture), null)
                    : (trimmed, "Nieprawidłowa liczba całkowita.");
            case CellEditorKinds.Month:
                return TryMonth(trimmed, out var month)
                    ? (month.ToString(CultureInfo.InvariantCulture), null)
                    : (trimmed, "Nieprawidłowy miesiąc. Wpisz rok i miesiąc (np. 2026-11 albo 11.2026).");
            case CellEditorKinds.Boolean:
                return trimmed is "true" or "false" ? (trimmed, null) : (trimmed, "Wybierz Tak albo Nie.");
            default:
                return (trimmed, null);
        }
    }

    // Tekst do pola edytora z wartości kanonicznej (data z bazy pokazuje się jak w komórce: dd.MM.yyyy).
    public static string EditText(string kind, string? canonical)
    {
        if (canonical == null) return "";
        if (kind == CellEditorKinds.Date && DateOnly.TryParseExact(canonical, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            return date.ToString("dd.MM.yyyy", CultureInfo.InvariantCulture);
        if (kind == CellEditorKinds.Decimal && decimal.TryParse(canonical, TableFilters.NumberStyle, CultureInfo.InvariantCulture, out var number))
            return number.ToString(CultureInfo.GetCultureInfo("pl-PL"));
        if (kind == CellEditorKinds.Month && TryMonth(canonical, out var month)) return month.ToString("0000-00", CultureInfo.InvariantCulture);
        return canonical;
    }
}
