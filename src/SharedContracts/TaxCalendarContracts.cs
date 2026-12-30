namespace Vatowiec.SharedContracts;

// ADR-100: kalendarz terminów podatkowych firmy.
public static class TaxDeadlineKinds
{
    public const string Social = "Social", SocialAnnual = "SocialAnnual";
    public const string IncomeTax = "IncomeTax", LumpSum = "LumpSum";
    public const string JpkVat = "JpkVat", VatPayment = "VatPayment", EuSummary = "EuSummary";
    public const string ReturnScale = "ReturnScale", ReturnLinear = "ReturnLinear", ReturnLumpSum = "ReturnLumpSum";
    public const string JpkKpir = "JpkKpir", JpkRevenue = "JpkRevenue", JpkAssets = "JpkAssets";
    public const string Inventory = "Inventory";
    public static readonly string[] All = [Social, SocialAnnual, IncomeTax, LumpSum, JpkVat, VatPayment, EuSummary, ReturnScale, ReturnLinear, ReturnLumpSum,
        JpkKpir, JpkRevenue, JpkAssets, Inventory];
}

public static class TaxDeadlineStates
{
    // Done — wynika z danych programu; Marked — zaznaczył użytkownik; Correction — ewidencja zmieniła się po wysłaniu pliku.
    public const string Open = "Open", Overdue = "Overdue", Done = "Done", Marked = "Marked", Correction = "Correction";
    public static bool IsPending(string state) => state is Open or Overdue or Correction;
    public static string Label(string? state) => state switch
    {
        Open => "Do zrobienia",
        Overdue => "Minął termin",
        Done => "Zrobione",
        Marked => "Oznaczone jako zrobione",
        Correction => "Sprawdź korektę",
        _ => state ?? ""
    };
}

// Date — ostatni dzień terminu po przesunięciu z dnia wolnego, StatutoryDate — dzień z przepisu. Period — ostatni miesiąc okresu, RRRRMM.
public sealed record TaxDeadline(string Kind, int Period, int? ContactId, DateOnly Date, DateOnly StatutoryDate, string Title, string PeriodName, string? Person,
    decimal? Amount, string State, string? Note, string Source, string? MarkedBy = null, TaxPayment? Payment = null, TaxDeadlineSms[]? Sms = null)
{
    public string Key => $"{Kind}-{Period}" + (ContactId is { } id ? $"-{id}" : "");
    public bool IsPending => TaxDeadlineStates.IsPending(State);
}

// ADR-101: przelew do urzędu; kwota jest przy terminie. Problem — czego brakuje, żeby podać rachunek (wtedy nie ma Account ani Title).
public sealed record TaxPayment(string? Account, string? Recipient, string Symbol, string Period, string? Title, string? Problem = null, string? Note = null);

// Remarks — czego brakuje w ustawieniach firmy, żeby kalendarz był pełny. SmsEnabled — firma włączyła SMS-y o podatkach (ADR-105).
public sealed record TaxCalendarResponse(DateOnly From, DateOnly To, TaxDeadline[] Deadlines, string[] Remarks, bool SmsEnabled = false);

public sealed record TaxDeadlineMarkRequest(string? Kind, int Period, int? ContactId, bool Done);

public static class TaxCalendarLimits
{
    // Reguły terminów zapisano od terminów przypadających w 2023 r. (zeznanie z ryczałtu do 30 kwietnia, roczne rozliczenie składki zdrowotnej).
    public static readonly DateOnly First = new(2023, 1, 1);
    public const int MaxDays = 800;
}
