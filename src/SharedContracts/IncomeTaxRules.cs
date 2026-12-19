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

    // ADR-085 §2 i §4: ryczałt na rok — próg najmu prywatnego (własny i całego małżeństwa), stawki do progu i od nadwyżki (od 2027 r.
    // wyższa przy najmie podmiotowi powiązanemu) i odliczana część składki zdrowotnej. Brak wpisu = brak obliczenia.
    public sealed record LumpSumYearRules(int Year, string Version, decimal RentThreshold, decimal JointRentThreshold, decimal RentRate, decimal RentHighRate,
        decimal RentRelatedHighRate, decimal HealthShare, string Source);

    public static readonly LumpSumYearRules[] LumpSumYears =
    [
        new(2026, "RYC-2026-1", 100_000, 200_000, 8.5m, 12.5m, 12.5m, 0.5m,
            "ustawa o zryczałtowanym podatku dochodowym (t.j. Dz.U. 2025 poz. 843) art. 6, 11, 12 i 21"),
        new(2027, "RYC-2027-1", 100_000, 200_000, 8.5m, 12.5m, 15m, 0.5m,
            "ustawa o zryczałtowanym podatku dochodowym (t.j. Dz.U. 2025 poz. 843, zm. Dz.U. 2026 poz. 1585) art. 6, 11, 12 i 21"),
    ];

    public static LumpSumYearRules? LumpSumYearFor(int year) => LumpSumYears.SingleOrDefault(x => x.Year == year);

    // ADR-084 §3 pkt 4: zaliczki na podatek — skala (art. 27 ust. 1), stawka liniowa (art. 30c ust. 1) i roczny limit składki
    // zdrowotnej (art. 30c ust. 2b) na rok. Brak wpisu = brak obliczenia; nie wolno brać kwot z innego roku. Version zapisuje się
    // w rozliczeniu — poprawka reguł roku to nowa wersja, a nie podmiana.
    public sealed record TaxYearRules(int Year, string Version, decimal Threshold, decimal LowRate, decimal TaxReduction, decimal HighRate,
        decimal LinearRate, decimal HealthLimit, string Source)
    {
        // Dochód, od którego na skali powstaje zaliczka i który musi przekraczać zeznanie do zaliczek uproszczonych (art. 44 ust. 3 i 6b).
        public decimal FreeIncome => TaxReduction / LowRate;

        // Podatek od podstawy w pełnych złotych, zaokrąglony do pełnych złotych (Ordynacja podatkowa art. 63 § 1).
        public decimal Tax(string form, decimal taxBase)
        {
            var tax = form switch
            {
                IncomeTaxForms.Linear => taxBase * LinearRate,
                IncomeTaxForms.Scale => taxBase <= Threshold ? taxBase * LowRate - TaxReduction
                    : Threshold * LowRate - TaxReduction + (taxBase - Threshold) * HighRate,
                _ => throw new ArgumentOutOfRangeException(nameof(form), form, "Podatek liczymy dla skali i podatku liniowego.")
            };
            return Math.Max(0, RoundZloty(tax));
        }
    }

    public static readonly TaxYearRules[] TaxYears =
    [
        new(2026, "PIT-2026-1", 120_000, 0.12m, 3_600, 0.32m, 0.19m, 14_100,
            "ustawa o PIT (t.j. Dz.U. 2026 poz. 592) art. 27 ust. 1 i art. 30c; limit składki zdrowotnej — M.P. 2025 poz. 1274"),
        // Skala bez zmian: ustawa z 5.11.2026 (druk sejmowy 3293) zawetowana, nieogłoszona — sprawdzone w API Sejmu 2026-12-19.
        new(2027, "PIT-2027-1", 120_000, 0.12m, 3_600, 0.32m, 0.19m, 15_100,
            "ustawa o PIT (t.j. Dz.U. 2026 poz. 592) art. 27 ust. 1 i art. 30c; limit składki zdrowotnej — M.P. 2026 poz. 1163"),
    ];

    public static TaxYearRules? TaxYearFor(int year) => TaxYears.SingleOrDefault(x => x.Year == year);

    // Pełne złote: końcówki poniżej 50 groszy pomija się, od 50 groszy podwyższa (Ordynacja podatkowa art. 63 § 1).
    public static decimal RoundZloty(decimal amount) => decimal.Round(amount, 0, MidpointRounding.AwayFromZero);

    // Termin zaliczki (art. 44 ust. 6): 20. dzień miesiąca po okresie; sobota i niedziela — najbliższy poniedziałek (Ordynacja
    // art. 12 § 5). Świąt program nie zna, więc może podać termin wcześniejszy, nigdy późniejszy.
    public static DateOnly AdvanceDueDate(int period)
    {
        var date = new DateOnly(period / 100, period % 100, 20).AddMonths(1);
        return date.DayOfWeek switch { DayOfWeek.Saturday => date.AddDays(2), DayOfWeek.Sunday => date.AddDays(1), _ => date };
    }
}
