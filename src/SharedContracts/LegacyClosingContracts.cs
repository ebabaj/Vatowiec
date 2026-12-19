namespace Vatowiec.SharedContracts;

// ADR-080 §4.8, §9 pkt 7: miesiące starego programu do zamknięcia. Program proponuje tylko zgodne i bez uwag; pozostałe użytkownik zamyka z wyjaśnieniem.
public static class LegacyClosingStates
{
    public const string Proposed = "Proposed";
    public const string Differs = "Differs";  // różnica albo uwaga — zamknięcie wymaga wyjaśnienia
    public const string Current = "Current";  // miesiąc jeszcze trwa
    public const string Closed = "Closed";
    public static readonly string[] All = [Proposed, Differs, Current, Closed];
    public static string Label(string? x) => x switch { Proposed => "do zamknięcia", Differs => "wymaga wyjaśnienia", Current => "miesiąc trwa", Closed => "zamknięty", _ => x ?? "" };
}

// Area — ClosedPeriodAreas. Difference — różnice kwot „Vatowiec minus stary program”, Remark — uwagi uzgodnienia, Notes — wyjaśnienie zapisane przy zamknięciu.
public sealed record LegacyClosingRow(string Area, int Period, string State, string? Difference, string? Remark, string? Notes, string? ActorName)
{
    public bool CanClose => State is LegacyClosingStates.Proposed or LegacyClosingStates.Differs;
}

// Praca, która została w kroku importu (pozycje gotowe, czekające i do decyzji).
public sealed record LegacyOpenWork(string Step, int Count);

public sealed record LegacyClosingView(LegacyClosingRow[] Rows, LegacyOpenWork[] OpenWork, bool IsCompleted, string PlanToken);

public sealed record LegacyClosingMonth(string Area, int Period);

// Notes — wyjaśnienie, wymagane, gdy wśród miesięcy jest „wymaga wyjaśnienia”.
public sealed record LegacyClosingRequest(string? PlanToken, LegacyClosingMonth[]? Months, string? Notes = null)
{
    public const int MaxNotes = 400;
}

// Completed — zakończenie importu firmy albo jego wznowienie.
public sealed record LegacyCompletion(string? PlanToken, bool Completed);
