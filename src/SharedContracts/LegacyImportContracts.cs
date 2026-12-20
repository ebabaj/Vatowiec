namespace Vatowiec.SharedContracts;

// ADR-080 §5: tabela starego VATowca w zakresie importu. IsData — dane do przeniesienia, inaczej tylko archiwum. Required — bez niej
// nie da się odczytać firmy. DateField — pole z datą albo okresem, z którego liczymy lata. Fields — pola używane przez import.
public sealed record LegacyTable(string Name, string Label, bool IsData, bool Required = false, string? DateField = null, params string[] Fields);

// Jedyne miejsce listy plików: klient wysyła tylko te tabele, a serwer innych nie przyjmuje (tabele kadrowo-płacowe nigdy nie opuszczają komputera).
public static class LegacyTables
{
    // Cała paczka mieści się w limicie pliku bazy plików (ADR-073) i w domyślnym limicie żądania; rozpakowana treść jest ograniczona osobno.
    public const int MaxPackageBytes = 20 * 1024 * 1024;
    public const long MaxContentBytes = 200L * 1024 * 1024;
    public const string Extension = ".DBF";

    public static readonly LegacyTable[] All =
    [
        new("DK", "Kontrahenci", true, true, null, "DST_KLI", "NAZWA", "NAZWA_CD", "NAZWA_CDD", "NAZWA_SKR", "NIP", "NIPBK", "KK"),
        new("DKA", "Dawne nazwy i adresy kontrahentów", true, false, "DATAOD", "DST_KLI", "DATAOD"),
        new("KNTBNK", "Rachunki bankowe", true, false, null, "NR", "KONTO"),
        new("KD", "Księga dokumentów", true, true, "DATA", "NR_DOK", "DATA", "RD", "NDK", "DST_KLI", "OPIS_ZG", "KWOTA", "D_WYST", "D_SP", "D_OTRZ", "D_TERMIN", "WALUTA", "KURS", "ZK"),
        new("KP", "Kwoty księgi według kategorii", true, true, "RMD", "NR_DOK", "KAT_KP", "KWOTA", "RMD"),
        new("KPK", "Kategorie księgi", true, true, null, "KAT_KP", "RM", "OPIS", "KP", "RE", "KPIR"),
        new("RD", "Rodzaje dokumentów", true, true, null, "RD", "ZN", "OPIS"),
        new("RV", "Rejestr VAT", true, true, "DATA", "NR_DOK", "ZRV", "DATA", "RD", "NDK", "DST_KLI", "NETTO", "VAT", "VPRC"),
        new("RVV", "Kwoty VAT według stawek", true, true, "RMV", "NR_DOK", "ZRV", "KAT_RV", "SV", "NETTO", "VAT", "RMV"),
        new("RVP", "Pozycje dokumentów", true, false, null, "NR_DOK", "LP", "KOD_TU", "IL", "CENA", "SV", "NETTO"),
        new("RVK", "Kategorie rejestru VAT", true, true, null, "ZRV", "KAT_RV", "RM", "OPIS"),
        new("RVJ", "Oznaczenia JPK dokumentów", true, false, null, "NR_DOK", "KOD", "STAN"),
        new("ND", "Notatki do dokumentów", true, false, null, "NR", "TXT"),
        new("PD", "Rozliczenia podatku dochodowego", true, false, "ROK", "ROK", "MSC", "FD", "ZALICZKA", "ZAPLATA", "STRATAPOP"),
        new("PDR", "Lata podatkowe", true, false, "ROK", "ROK", "ZALKWRT"),
        new("PVAT", "Rozliczenia VAT", true, false, "ROK", "OKR", "ROK", "MSC", "PRZENIES"),
        new("ST", "Środki trwałe", true, false, "DATA", "NR_ST", "OPIS", "KRST", "DATA", "STAWKA", "WAR_POCZ"),
        new("STP", "Odpisy amortyzacyjne", true, false, "RM", "NR_ST", "RM", "ODPIS", "NR_DOK"),
        new("STZ", "Zmiany wartości środków", true, false, "DATA", "NR_ST", "DATA", "WARTOSC"),
        new("STG", "Grupy środków trwałych", true),
        new("STFK", "Kategorie księgi środków trwałych", true),
        new("ST_NT", "Notatki do środków trwałych", true),
        new("WYPOSAZ", "Wyposażenie", true, false, "DATA"),
        new("KTLG", "Towary i usługi", true, false, null, "KOD_TU", "NAZWA", "JM"),
        new("X_STALE", "Ustawienia starego programu", false),
        new("LOGZM", "Dziennik zmian", false),
        new("DKG", "Grupy kontrahentów", false),
        new("ODDZIAL", "Oddziały kontrahentów", false),
        new("DKK", "Osoby kontaktowe", false),
        new("DK_NT", "Notatki do kontrahentów", false)
    ];

    public static LegacyTable? Find(string? name) => All.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    // Nazwa pliku paczki → tabela z listy; null — pliku nie przyjmujemy.
    public static LegacyTable? ByFileName(string fileName) =>
        fileName.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? Find(fileName[..^Extension.Length]) : null;
}

public static class LegacyFindingKinds
{
    public const string Blocking = "Blocking";
    public const string Reminder = "Reminder";
    public const string Info = "Info";
    public static string Label(string? x) => x switch { Blocking => "wstrzymuje", Reminder => "do sprawdzenia", Info => "informacja", _ => x ?? "" };
}

public sealed record LegacyFinding(string Kind, string Subject, string Text);

// Records — rekordy do przeniesienia (bez usuniętych i wierszy sum), Skipped — usunięte w starym programie i wiersze sum.
public sealed record LegacyTableScan(string Name, string Label, bool IsData, int Records, int Skipped, int? FirstYear, int? LastYear);

// Rok w starym programie: ile dokumentów i jaka forma opodatkowania (IncomeTaxForms; null — program nie ustalił).
public sealed record LegacyYearScan(int Year, int LedgerDocuments, int VatDocuments, string? FormCode, string FormText);

public sealed record LegacyScan(string SourceName, string ContentSha256, LegacyTableScan[] Tables, LegacyYearScan[] Years, LegacyFinding[] Findings, int? BatchId = null)
{
    public bool IsBlocked => Findings.Any(x => x.Kind == LegacyFindingKinds.Blocking);
}

// Paczka: ZIP z plikami DBF z listy LegacyTables. SourceName — nazwa katalogu firmy w starym programie.
public sealed record LegacyPackageRequest(string? SourceName, string? ContentBase64);

public static class LegacyBatchStates
{
    public const string Open = "Open";
    public const string Completed = "Completed";
    public static string Label(string? x) => x switch { Open => "w trakcie", Completed => "zakończony", _ => x ?? "" };
}

// StartYear — od którego roku importujemy; null — cała historia.
public sealed record LegacyBatch(int Id, string SourceName, string State, long Size, DateTimeOffset CreatedAtUtc, string ActorName, string RowVersion, int? StartYear = null);
