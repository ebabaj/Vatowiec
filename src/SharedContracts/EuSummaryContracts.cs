namespace Vatowiec.SharedContracts;

// ADR-096: informacja podsumowująca VAT-UE i korekta VAT-UEK (RAPORTY → „VAT-UE”).
public static class EuSummaryForms
{
    public const string Summary = "VAT-UE", Correction = "VAT-UEK";
    public const string Variant = "5";
    public static readonly string[] All = [Summary, Correction];
    public static bool IsKnown(string? form) => form is Summary or Correction;

    // Wzór (5): schemat przyjmuje lata od 2021. Od 1 lipca 2028 r. z przepisów znika część F (Dz.U. 2026 poz. 1509), więc
    // za późniejsze miesiące potrzebny będzie nowy wzór.
    public const int FirstPeriod = 202101, LastPeriod = 202806;
    public static bool Covers(int period) => TablePeriods.ValidMonth(period) && period is >= FirstPeriod and <= LastPeriod;

    // Wysyłka plików e-Deklaracji na stronie Ministerstwa Finansów (ADR-096 §3 pkt 6).
    public const string UploadPage = "https://klient-eformularz.mf.gov.pl/declaration-client/upload";
}

public static class EuSummaryParts
{
    public const string Supply = "Supply", Acquisition = "Acquisition", Service = "Service";
    public static readonly string[] All = [Supply, Acquisition, Service];

    public static string Label(string? part) => part switch
    {
        Supply => "C — dostawa towarów",
        Acquisition => "D — nabycie towarów",
        Service => "E — usługi",
        _ => part ?? ""
    };
}

public static class EuSummaryStates
{
    // Zero — kwota w pełnych złotych to 0; Removed — pozycja jest w złożonej informacji, a w ewidencji już jej nie ma.
    public const string InFile = "InFile", Excluded = "Excluded", Problem = "Problem", Zero = "Zero", Removed = "Removed";

    public static string Label(string? state) => state switch
    {
        InFile => "w pliku",
        Excluded => "nie wykazano",
        Problem => "do poprawy",
        Zero => "kwota zero",
        Removed => "już nie ma w ewidencji",
        _ => state ?? ""
    };
}

// Period — miesiąc RRRRMM. Fingerprint — odcisk pliku pokazanego w podglądzie; plik o innej treści nie powstanie.
public sealed record EuSummaryRequest(int Period, bool InstructionsAccepted = false, bool ReplaceUnsent = false, Guid? OperationId = null,
    string? ComputerName = null, string? Fingerprint = null);

// Dokument w jednej części informacji. Amount — kwota w złotych z ewidencji VAT miesiąca. IsIncluded/Reason — decyzja użytkownika (null — brak).
public sealed record EuSummaryDocument(int DocumentId, string Part, string? Number, DateOnly? IssueDate, decimal Amount, string State, string? Problem,
    bool? IsIncluded, string? Reason, string? DecisionVersion);

// Wiersz kontrahenta. Exact — suma kwot wykazywanych dokumentów co do grosza, Amount — kwota w pliku (pełne złote), Filed — kwota złożona wcześniej.
public sealed record EuSummaryRow(string Key, string Part, string? CountryCode, string? Number, bool IsTriangular, int? ContractorId, string? Name,
    decimal Exact, long? Amount, long? Filed, string State, string? Problem, EuSummaryDocument[] Documents);

// Porównanie z deklaracją: Declared — pole z JPK_VAT, Reported — suma wierszy pliku.
public sealed record EuSummaryComparison(string Field, string Label, long Declared, long Reported, string? Explanation)
{
    public long Difference => Declared - Reported;
}

// Form: null — nie ma czego składać. FiledNumbers — złożone informacje i korekty tego miesiąca, z których wynika „było”.
public sealed record EuSummaryPreviewResponse(int Period, string? Form, int? CorrectsDeclarationId, string[] FiledNumbers, EuSummaryRow[] Rows,
    EuSummaryComparison[] Comparison, int Positions, int UnsentDeclarations, string[] Errors, string[] Warnings, string? Fingerprint);

public sealed record EuSummaryGenerateResponse(DeclarationResponse Declaration, string FileName, string ContentBase64, string[] Warnings);

// Decyzja przy dokumencie: IsIncluded false — nie wykazuj (wymaga powodu), true — wykaż, null — usuń decyzję.
// Seen — wersja decyzji widziana na ekranie (null — decyzji nie było).
public sealed record EuSummaryDecision(int DocumentId, string Part, bool? IsIncluded, string? Reason, string? Seen);
public sealed record EuSummaryDecisionRequest(EuSummaryDecision[] Items)
{
    public const int Max = 500, ReasonLength = 500;
}
