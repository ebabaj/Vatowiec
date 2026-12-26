using System.Globalization;

namespace Vatowiec.SharedContracts;

// ADR-103: zeznania roczne PIT-28, PIT-36 i PIT-36L (RAPORTY → „Zeznania roczne”).
public static class TaxReturnForms
{
    public const string LumpSum = "PIT-28", Scale = "PIT-36", Linear = "PIT-36L";
    public static readonly string[] All = [LumpSum, Scale, Linear];
    public static bool IsKnown(string? form) => form is LumpSum or Scale or Linear;

    // Wzory (28), (32) i (21) dotyczą 2026 r.: limity ulg i składki zdrowotnej są wpisane w schematy MF, więc następny rok wymaga nowych wzorów.
    public const int FirstYear = 2026, LastYear = 2026;
    public static bool Covers(int year) => year is >= FirstYear and <= LastYear;

    public static string? FormOf(string? incomeTaxForm) => incomeTaxForm switch
    {
        IncomeTaxForms.LumpSum => LumpSum,
        IncomeTaxForms.Scale => Scale,
        IncomeTaxForms.Linear => Linear,
        _ => null
    };

    public static string Label(string? form) => form switch
    {
        LumpSum => "PIT-28 — ryczałt",
        Scale => "PIT-36 — skala podatkowa",
        Linear => "PIT-36L — podatek liniowy",
        _ => form ?? ""
    };

    // Zeznanie w tabeli deklaracji: okres to grudzień roku.
    public static int Period(int year) => year * 100 + 12;

    // Pliki e-Deklaracji wysyła się na stronie Ministerstwa Finansów, nie przez bramkę JPK.
    public const string UploadPage = EuSummaryForms.UploadPage;
}

// Pliki e-Deklaracji: wysyła się je na stronie Ministerstwa Finansów, a bramka JPK ich nie zna — VAT-UE (ADR-096) i zeznania roczne (ADR-103).
public static class EDeclarationForms
{
    public static readonly string[] All = [.. EuSummaryForms.All, .. TaxReturnForms.All];
    public static bool IsKnown(string? form) => EuSummaryForms.IsKnown(form) || TaxReturnForms.IsKnown(form);
}

// Skąd jest wartość pozycji. Wyliczonej i nieobsługiwanej użytkownik nie zmienia.
public static class TaxReturnSources
{
    public const string Empty = "Empty", Book = "Book", Suggested = "Suggested", Computed = "Computed", Entered = "Entered", Unsupported = "Unsupported";

    public static string Label(string? source) => source switch
    {
        Book => "z programu",
        Suggested => "propozycja",
        Computed => "wyliczone",
        Entered => "wpisane",
        Unsupported => "poza programem",
        _ => ""
    };
}

// Pozycja zeznania. Value — zapis jak w pliku (kropka dziesiętna, data RRRR-MM-DD); ProgramValue — wartość z programu, gdy użytkownik wpisał inną.
// Position — numer urzędowy z formularza, Hint — urzędowy opis z ograniczeniami.
public sealed record TaxReturnRow(string Key, string Position, string Part, string Name, string? Value, string Source, string? ProgramValue, bool IsEditable, bool IsMissing,
    string? Note, JpkFieldType Type, int? Decimals, int? MaxLength, JpkSchemaValue[]? Values, string? Hint, string? RowVersion)
{
    public bool IsYesOnly => Values is [{ Value: "1" }];
}

public sealed record TaxReturnRequest(int Year, string? Form = null, int? ContactId = null, bool IsCorrection = false, bool InstructionsAccepted = false,
    bool ReplaceUnsent = false, Guid? OperationId = null, string? ComputerName = null, string? Fingerprint = null);

// Form i ContactId — ustalone przez serwer, gdy ekran ich nie podał. ToPay/Overpaid — wynik zeznania. FiledNumbers — złożone zeznania tego podatnika za ten rok.
// HidesPesel — w zeznaniu są numery PESEL, których użytkownik bez prawa nie widzi.
public sealed record TaxReturnResponse(int Year, string? Form, IncomeTaxOwner[] Owners, int? ContactId, TaxReturnRow[] Rows, string[] Errors, string[] Warnings,
    decimal? Tax, decimal? ToPay, decimal? Overpaid, string[] FiledNumbers, int? CorrectsDeclarationId, bool IsCorrection, int UnsentDeclarations, bool HidesPesel, string? Fingerprint);

// Value puste — usunięcie wpisu, wraca wartość z programu. Seen — wersja wpisu widziana na ekranie (null — wpisu nie było).
public sealed record TaxReturnFieldRequest(int Year, string Form, int ContactId, string Key, string? Value, string? Seen)
{
    public const int MaxLength = 4000;
}

public sealed record TaxReturnGenerateResponse(DeclarationResponse Declaration, string FileName, string ContentBase64, string[] Warnings);

// Zapis wartości: na ekranie po polsku (przecinek, dd.MM.rrrr), w pliku i bazie — jak w schemacie MF.
public static class TaxReturnText
{
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static string? Show(string? value, JpkFieldType type, int? decimals = null) => value is null ? null : type switch
    {
        JpkFieldType.Number when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) => x.ToString(decimals is > 2 ? "#,##0.######" : "#,##0.00", Polish),
        JpkFieldType.Integer when decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var x) => x.ToString(Math.Abs(x) >= 10_000 ? "#,##0" : "0", Polish),
        JpkFieldType.Date when DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var x) => x.ToString("dd.MM.yyyy", Polish),
        _ => value
    };
}
