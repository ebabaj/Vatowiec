namespace Vatowiec.SharedContracts;

// ADR-081 §2.4, ADR-082 §1: reguły podatku dochodowego etapów 1–2 — w kodzie, z okresem obowiązywania i źródłem.
// Reguły historycznej nie zastępuje się bieżącą (AGENTS §3 pkt 7): nowy wzór = nowy wpis z datą od.
public static class IncomeTaxRules
{
    // Pola księgi (KPiR), w których kategoria księgowa wskazuje kwotę. Numer kolumny zależy od wzoru roku.
    public const string SalesRevenue = "SalesRevenue";
    public const string OtherRevenue = "OtherRevenue";
    public const string PurchaseGoods = "PurchaseGoods";
    public const string IncidentalCosts = "IncidentalCosts";
    public const string Salaries = "Salaries";
    public const string OtherExpenses = "OtherExpenses";
    public const string FreeColumn = "FreeColumn";
    // Kolumna B+R (art. 26e ustawy o PIT) — kwota trafia tam dodatkowo do kolumny kosztu (znacznik ResearchCost kategorii).
    public const string Research = "Research";

    public static readonly string[] KpirFields = [SalesRevenue, OtherRevenue, PurchaseGoods, IncidentalCosts, Salaries, OtherExpenses, FreeColumn];
    public static readonly string[] RevenueFields = [SalesRevenue, OtherRevenue];
    public static readonly string[] CostFields = [PurchaseGoods, IncidentalCosts, Salaries, OtherExpenses];

    public static bool IsKpirField(string? field) => field is not null && KpirFields.Contains(field, StringComparer.Ordinal);
    public static bool IsCostField(string? field) => field is not null && CostFields.Contains(field, StringComparer.Ordinal);

    public static string KpirFieldLabel(string? field) => field switch
    {
        SalesRevenue => "Przychód — sprzedaż towarów i usług",
        OtherRevenue => "Przychód — pozostałe przychody",
        PurchaseGoods => "Zakup towarów handlowych i materiałów",
        IncidentalCosts => "Koszty uboczne zakupu",
        Salaries => "Wydatki — wynagrodzenia",
        OtherExpenses => "Wydatki — pozostałe wydatki",
        FreeColumn => "Kolumna wolna",
        Research => "Koszty działalności badawczo-rozwojowej",
        null => "",
        _ => field
    };

    // Wzór księgi: numery kolumn pól od daty obowiązywania rozporządzenia.
    public sealed record KpirLayout(DateOnly ValidFrom, string Source, int ColumnCount, IReadOnlyDictionary<string, int> Columns,
        int? KsefNumberColumn, int ProofNumberColumn, int? CounterpartyIdColumn, int CounterpartyNameColumn, int CounterpartyAddressColumn,
        int DescriptionColumn, int TotalRevenueColumn, int TotalExpensesColumn, int NotesColumn);

    public static readonly KpirLayout[] KpirLayouts =
    [
        // Rozporządzenie MF z 23.12.2019 r. w sprawie prowadzenia PKPiR (Dz.U. 2019 poz. 2544), załącznik nr 1, objaśnienia pkt 2–18.
        new(new DateOnly(2020, 1, 1), "Dz.U. 2019 poz. 2544", 17, new Dictionary<string, int>
        {
            [SalesRevenue] = 7, [OtherRevenue] = 8, [PurchaseGoods] = 10, [IncidentalCosts] = 11,
            [Salaries] = 12, [OtherExpenses] = 13, [FreeColumn] = 15, [Research] = 16
        }, null, 3, null, 4, 5, 6, 9, 14, 17),
        // Rozporządzenie MFiG z 6.09.2025 r. w sprawie prowadzenia PKPiR (Dz.U. 2025 poz. 1299), od 1.01.2026, objaśnienia pkt 2–18.
        new(new DateOnly(2026, 1, 1), "Dz.U. 2025 poz. 1299", 19, new Dictionary<string, int>
        {
            [SalesRevenue] = 9, [OtherRevenue] = 10, [PurchaseGoods] = 12, [IncidentalCosts] = 13,
            [Salaries] = 14, [OtherExpenses] = 15, [FreeColumn] = 17, [Research] = 18
        }, 3, 4, 5, 6, 7, 8, 11, 16, 19),
    ];

    // Wzór obowiązujący w danym roku księgi; przed 2020 r. — brak (import historii doda wzór ze źródłem, ADR-080).
    public static KpirLayout? KpirLayoutFor(int year) =>
        KpirLayouts.Where(x => x.ValidFrom.Year <= year).OrderByDescending(x => x.ValidFrom).FirstOrDefault();

    // Stawki ryczałtu od przychodów ewidencjonowanych — art. 12 ust. 1 ustawy z 20.11.1998 r. o zryczałtowanym podatku
    // dochodowym (t.j. Dz.U. 2025 poz. 843). Kolumna wzoru ewidencji przychodów od 1.01.2026 (Dz.U. 2025 poz. 1294);
    // stawka 2 % nie ma kolumny — przychody z art. 6 ust. 1d ewidencjonuje się osobno (art. 15 ust. 8).
    public sealed record LumpSumRate(decimal Rate, string Basis, int? EvidenceColumn2026);

    public static readonly LumpSumRate[] LumpSumRates =
    [
        new(17m, "art. 12 ust. 1 pkt 1 — wolne zawody", 7),
        new(15m, "art. 12 ust. 1 pkt 2 — usługi wymienione w przepisie", 8),
        new(14m, "art. 12 ust. 1 pkt 2a — m.in. opieka zdrowotna, usługi architektoniczne i inżynierskie", 9),
        new(12.5m, "art. 12 ust. 1 pkt 4 — przychody ponad 100 000 zł (m.in. najem)", 10),
        new(12m, "art. 12 ust. 1 pkt 2b — m.in. usługi informatyczne", 11),
        new(10m, "art. 12 ust. 1 pkt 3 — kupno i sprzedaż nieruchomości na własny rachunek", 12),
        new(8.5m, "art. 12 ust. 1 pkt 4 i 5 — m.in. najem do 100 000 zł, pozostała działalność usługowa", 13),
        new(5.5m, "art. 12 ust. 1 pkt 6 — działalność wytwórcza, roboty budowlane, przewóz ładunków", 14),
        new(3m, "art. 12 ust. 1 pkt 7 — handel, gastronomia (bez alkoholu powyżej 1,5 %)", 15),
        new(2m, "art. 12 ust. 1 pkt 8 — przychody z art. 6 ust. 1d (osobna ewidencja sprzedaży, art. 15 ust. 8)", null),
    ];

    public static bool IsLumpSumRate(decimal rate) => LumpSumRates.Any(x => x.Rate == rate);
}
