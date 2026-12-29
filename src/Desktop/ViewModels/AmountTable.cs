namespace Vatowiec.Desktop.ViewModels;

/// <summary>Kolumna zestawienia sum: po jednej kwocie na wiersz. Kwota „razem” jest wyróżniona. Name — pełna nazwa, gdy nagłówek jest skrócony.</summary>
public sealed record AmountColumn(string Label, string? Hint, decimal[] Values, bool IsTotal = false, string? Name = null);

/// <summary>Zestawienie sum pod tabelą (AmountSummary): opisy wierszy, grupy kolumn, które zawsze stoją obok siebie, i dymek opisów — co sumy obejmują.</summary>
public sealed record AmountTable(string[] Rows, AmountColumn[][] Groups, string? Hint = null);
