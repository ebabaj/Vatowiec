namespace Vatowiec.SharedContracts;

// ADR-086 §2: reguły startowe programu 2018–2027 — w tym samym formacie, w którym użytkownik zakłada własne. Sprawdzone w Dzienniku Ustaw
// (api.sejm.gov.pl) 2026-12-19. Reguły okresu historycznego nie zastępuje się bieżącą; poprawka to nowa wersja (Version).
public static class TaxRuleDefaults
{
    // Składkę zdrowotną do 2021 r. odejmowało się od podatku do 7,75% podstawy składki, a składka wynosiła 9% tej podstawy.
    private const string HealthFromTax = "zdrowotna * 7,75 / 9";
    private const string LumpSumLaw = "ustawa o zryczałtowanym podatku dochodowym";
    private const string PitLaw = "ustawa o PIT";

    private static readonly TaxRuleStep Loss = new("Strata z lat ubiegłych", TaxRuleActions.Deduct, "strata", Column: TaxRuleColumns.Loss);
    private static readonly TaxRuleStep Social = new("Składki społeczne", TaxRuleActions.Deduct, "spoleczne", Column: TaxRuleColumns.Social);
    private static readonly TaxRuleStep Other = new("Inne odliczenia", TaxRuleActions.Deduct, "inne_odliczenia");
    private static readonly TaxRuleStep Unpaid = new("Niezapłacone faktury", TaxRuleActions.Unpaid, Scope: TaxRuleScopes.Business);
    private static readonly TaxRuleStep HealthTax = new("Składka zdrowotna", TaxRuleActions.Deduct, HealthFromTax, TaxRulePlaces.Tax, Column: TaxRuleColumns.Health);

    // --- Ryczałt ---

    private static readonly TaxRuleRate[] LumpSum2018 =
    [
        new(20, "art. 12 ust. 1 pkt 1 — wolne zawody"),
        new(17, "art. 12 ust. 1 pkt 2 — usługi wymienione w przepisie"),
        new(12.5m, "art. 12 ust. 1 pkt 3 lit. a — najem, nadwyżka ponad 100 000 zł"),
        new(10, "art. 12 ust. 10 — odpłatne zbycie składników majątku"),
        new(8.5m, "art. 12 ust. 1 pkt 3 — najem do 100 000 zł i pozostała działalność usługowa"),
        new(5.5m, "art. 12 ust. 1 pkt 4 — działalność wytwórcza, roboty budowlane, przewóz ładunków"),
        new(3, "art. 12 ust. 1 pkt 5 — handel, gastronomia (bez alkoholu powyżej 1,5%)"),
        new(2, "art. 12 ust. 1 pkt 6 — przychody z art. 6 ust. 1d (osobna ewidencja sprzedaży)", Evidence: false)
    ];

    private static readonly TaxRuleRate[] LumpSum2021 =
    [
        new(17, "art. 12 ust. 1 pkt 1 — wolne zawody"),
        new(15, "art. 12 ust. 1 pkt 2 — usługi wymienione w przepisie"),
        new(12.5m, "art. 12 ust. 1 pkt 4 — przychody ponad 100 000 zł (m.in. najem)"),
        new(10, "art. 12 ust. 1 pkt 3 — kupno i sprzedaż nieruchomości na własny rachunek"),
        new(8.5m, "art. 12 ust. 1 pkt 4 i 5 — m.in. najem do 100 000 zł, pozostała działalność usługowa"),
        new(5.5m, "art. 12 ust. 1 pkt 6 — działalność wytwórcza, roboty budowlane, przewóz ładunków"),
        new(3, "art. 12 ust. 1 pkt 7 — handel, gastronomia (bez alkoholu powyżej 1,5%)"),
        new(2, "art. 12 ust. 1 pkt 8 — przychody z art. 6 ust. 1d (osobna ewidencja sprzedaży)", Evidence: false)
    ];

    private static readonly TaxRuleRate[] LumpSum2022 =
    [
        .. LumpSum2021[..2],
        new(14, "art. 12 ust. 1 pkt 2a — m.in. opieka zdrowotna, usługi architektoniczne i inżynierskie"),
        LumpSum2021[2],
        new(12, "art. 12 ust. 1 pkt 2b — m.in. usługi informatyczne"),
        .. LumpSum2021[3..]
    ];

    private static TaxRuleParameter[] Rent(string joint, string related = "12,5%") =>
    [
        new(TaxRuleNames.RentThreshold, "100 000", "Najem prywatny według niższej stawki — do tej kwoty w roku", "art. 12 ust. 1"),
        new(TaxRuleNames.JointRentThreshold, joint, "Ta sama granica, gdy najem całego małżeństwa rozlicza jedna osoba", "art. 12 ust. 13"),
        new(TaxRuleNames.RentRate, "8,5%", "Najem prywatny do granicy"),
        new(TaxRuleNames.RentHighRate, "12,5%", "Najem prywatny od nadwyżki"),
        new(TaxRuleNames.RentRelatedHighRate, related, "Najem od nadwyżki, gdy najemcą jest podmiot powiązany")
    ];

    private static readonly TaxRuleStep[] Before2020 = [Loss, Social, Other, HealthTax];
    private static readonly TaxRuleStep[] Before2022 = [Loss, Social, Other, Unpaid, HealthTax];
    private static readonly TaxRuleStep[] HalfHealth =
    [
        Loss, Social, Other,
        new("Składka zdrowotna", TaxRuleActions.Deduct, "zdrowotna * czesc_zdrowotnej", Scope: TaxRuleScopes.Business, Column: TaxRuleColumns.Health), Unpaid
    ];
    private static readonly TaxRuleParameter HealthShare = new("czesc_zdrowotnej", "50%", "Odliczana część zapłaconej składki zdrowotnej", "art. 11 ust. 1a");

    // Limity przychodów na następny rok — tylko informacja w widoku „Cała firma” (ADR-084 §11.9). Sprawdzone w tekstach jednolitych 2027-01-01; dla lat przed 2025 ich nie podajemy.
    private static readonly TaxRuleParameter BooksLimit = new(TaxRuleNames.BooksLimit, "2 500 000", "Przychody roku w euro, od których w następnym roku prowadzi się księgi rachunkowe",
        "ustawa o rachunkowości (t.j. Dz.U. 2026 poz. 522) art. 2 ust. 1 pkt 2; ustawa o PIT art. 24a ust. 4");
    private static readonly TaxRuleParameter[] LumpSumLimits =
    [
        new(TaxRuleNames.LumpSumLimit, "2 000 000", "Przychody roku w euro, po których przekroczeniu w następnym roku nie ma ryczałtu", "art. 6 ust. 4"), BooksLimit
    ];

    private static readonly TaxRuleExample[] LumpSumExamples =
    [
        new("Dwie stawki i składki", 1, "przychod_8_5 = 100 000; przychod_5_5 = 50 000; spoleczne = 15 000; zdrowotna = 6 000", 9_900, "ADR-085 §4.3 A"),
        new("Najem prywatny ponad próg", 12, "przychod_najem = 130 000", 12_250, "ADR-085 §4.3 B"),
        new("Działalność i najem", 1, "przychod_3 = 60 000; przychod_najem = 40 000; spoleczne = 10 000; zdrowotna = 4 000", 4_620, "ADR-085 §4.3 C")
    ];

    private static TaxRuleSet LumpSum(int from, int to, string version, string source, TaxRuleRate[] rates, TaxRuleParameter[] parameters, TaxRuleStep[] steps,
        string last, string? notes = null, TaxRuleExample[]? examples = null) =>
        new(IncomeTaxForms.LumpSum, from, to, Title("Ryczałt", from, to), version, source, rates, parameters, steps, [], examples ?? [], LastPaymentDate: last, Notes: notes);

    private static string Title(string form, int from, int to) =>
        from % 100 == 1 && to % 100 == 12 ? $"{form} {from / 100}" : $"{form} {ClosedPeriodAreas.Month(from)}–{ClosedPeriodAreas.Month(to)}";

    // --- Skala i podatek liniowy ---

    private static TaxRuleParameter[] Advances(string free, string deduction, params TaxRuleParameter[] more) =>
    [
        .. more,
        new(TaxRuleNames.FreeIncome, free, "Dochód z zeznania musi być większy, żeby wpłacać zaliczki uproszczone", "art. 44 ust. 6b"),
        new(TaxRuleNames.SkipPayment, "1 000", "Do tej kwoty zaliczki można nie wpłacać", "art. 44 ust. 15"),
        new(TaxRuleNames.SimplifiedAdvance, "podatek_z_zeznania / 12", "Miesięczna zaliczka uproszczona", "art. 44 ust. 6b i 6h"),
        new(TaxRuleNames.SimplifiedDeduction, deduction, "Odliczenie składki zdrowotnej od zaliczki uproszczonej", "art. 44 ust. 6i i 6j")
    ];

    private static TaxRuleParameter Reduction(string value) => new("kwota_zmniejszajaca", value, "Kwota zmniejszająca podatek w roku", "art. 27");

    // Do 2021 r. zaliczki na skali pomniejszała kwota zmniejszająca tylko do końca pierwszego progu (art. 27 ust. 1b).
    private static TaxRuleRate[] Scale(decimal low, decimal threshold, bool always) =>
    [
        new(low, "pierwszy próg", 0, "kwota_zmniejszajaca"), new(32, "nadwyżka ponad próg", threshold, always ? "kwota_zmniejszajaca" : null)
    ];

    private static readonly TaxRuleRate[] Linear = [new(19, "art. 30c ust. 1")];

    private static TaxRuleParameter HealthLimit(string value, string source) => new("limit_zdrowotnej", value, "Roczny limit składki zdrowotnej odliczanej od dochodu i ujętej w kosztach", source);

    private static readonly TaxRuleStep HealthIncome = new("Składka zdrowotna", TaxRuleActions.Deduct, "zdrowotna", Limit: "MAX(0; limit_zdrowotnej - zdrowotna_w_kosztach)",
        Column: TaxRuleColumns.Health);

    private const string LinearSimplified = "MIN(zdrowotna; MAX(0; limit_zdrowotnej - zdrowotna_w_kosztach)) * 19%";

    private static TaxRuleSet Pit(string form, int from, int to, string version, string source, TaxRuleRate[] rates, TaxRuleParameter[] parameters, TaxRuleStep[] steps,
        TaxRuleExample[]? examples = null, string? notes = null) =>
        new(form, from, to, Title(form == IncomeTaxForms.Scale ? "Skala" : "Podatek liniowy", from, to), version, source, rates, parameters, steps, [], examples ?? [], Notes: notes);

    // Skala i liniowy do 2021 r.: składka zdrowotna od podatku w obu formach.
    private static TaxRuleSet[] Old(int from, int to, string version, string source, decimal low, string reduction, bool unpaid)
    {
        TaxRuleStep[] steps = unpaid ? [Loss, Social, Other, Unpaid with { Scope = TaxRuleScopes.All }, HealthTax] : [Loss, Social, Other, HealthTax];
        var parameters = Advances($"kwota_zmniejszajaca / {low.ToString("0.##", System.Globalization.CultureInfo.GetCultureInfo("pl-PL"))}%", HealthFromTax, Reduction(reduction));
        return [Pit(IncomeTaxForms.Scale, from, to, version, source + " art. 27 ust. 1 i 1b, art. 27b i 44", Scale(low, 85_528, false), parameters, steps),
            Pit(IncomeTaxForms.Linear, from, to, version, source + " art. 27b, 30c i 44", Linear, parameters, steps)];
    }

    private static TaxRuleSet[] Current(int year, string version, string law, string limit, string notice) =>
    [
        Pit(IncomeTaxForms.Scale, year * 100 + 1, year * 100 + 12, version, $"{PitLaw} ({law}) art. 27 ust. 1 i art. 44", Scale(12, 120_000, true),
            [.. Advances("kwota_zmniejszajaca / 12%", "0", Reduction("3 600")), .. Limits(year)], ScaleSteps, ScaleExamples),
        Pit(IncomeTaxForms.Linear, year * 100 + 1, year * 100 + 12, version, $"{PitLaw} ({law}) art. 30c i 44; limit składki zdrowotnej — {notice}", Linear,
            [.. Advances("30 000", LinearSimplified, HealthLimit(limit, notice)), .. Limits(year)], LinearSteps)
    ];

    private static TaxRuleParameter[] Limits(int year) => year >= 2025 ? [BooksLimit] : [];

    private static readonly TaxRuleStep[] ScaleSteps = [Loss, Social, Other, Unpaid with { Scope = TaxRuleScopes.All }];
    private static readonly TaxRuleStep[] LinearSteps = [Loss, Social, HealthIncome, Other, Unpaid with { Scope = TaxRuleScopes.All }];

    private static readonly TaxRuleExample[] ScaleExamples =
    [
        new("Skala w drugim progu", 3, "przychod = 130 000; spoleczne = 4 500", 12_560, "ADR-084 §8 A"), new("Skala w pierwszym progu", 2, "przychod = 45 000; spoleczne = 3 000", 1_440, "ADR-084 §8 A")
    ];

    public static readonly TaxRuleSet[] All =
    [
        .. new[] { (2018, "31.01", "t.j. Dz.U. 2017 poz. 2157"), (2019, "29.02", "t.j. Dz.U. 2019 poz. 43") }.Select(x => LumpSum(x.Item1 * 100 + 1, x.Item1 * 100 + 12, $"RYC-{x.Item1}-1",
            $"{LumpSumLaw} ({x.Item3}) art. 11, 12, 13 i 21; ustawa o PIT art. 27b ust. 2", LumpSum2018, Rent("100 000"), Before2020, x.Item2)),
        LumpSum(202001, 202012, "RYC-2020-1", $"{LumpSumLaw} (t.j. Dz.U. 2020 poz. 1905) art. 11, 12, 13 i 21; ustawa o PIT art. 27b ust. 2", LumpSum2018, Rent("100 000"), Before2022, "29.02"),
        LumpSum(202101, 202112, "RYC-2021-1", $"{LumpSumLaw} (t.j. Dz.U. 2021 poz. 1993, zm. Dz.U. 2020 poz. 2123) art. 11, 12, 13 i 21; ustawa o PIT art. 27b ust. 2", LumpSum2021, Rent("100 000"), Before2022, "29.02"),
        LumpSum(202201, 202205, "RYC-2022-1", $"{LumpSumLaw} (zm. Dz.U. 2021 poz. 2105 — uchylony art. 13)", LumpSum2022, Rent("100 000"), [Loss, Social, Other, Unpaid], "20.01",
            "Od stycznia do maja 2022 r. składki zdrowotnej nie odliczało się wcale."),
        LumpSum(202206, 202212, "RYC-2022-06-1", $"{LumpSumLaw} (zm. Dz.U. 2022 poz. 1265 art. 5, 18 ust. 1 i 25 ust. 5)", LumpSum2022, [HealthShare, .. Rent("100 000")], HalfHealth, "20.01",
            "Od rozliczenia za czerwiec albo II kwartał 2022 r. odlicza się połowę składki zdrowotnej zapłaconej od stycznia. Termin 20 stycznia za grudzień wszedł w życie 1.01.2023."),
        LumpSum(202301, 202312, "RYC-2023-1", $"{LumpSumLaw} (zm. Dz.U. 2022 poz. 1265 i Dz.U. 2023 poz. 1059 art. 8 i 29 ust. 2)", LumpSum2022, [HealthShare, .. Rent("200 000")], HalfHealth, "20.01",
            "Granica 200 000 zł dla małżonków weszła w życie 1.07.2023 i dotyczy przychodów od 1.01.2023."),
        LumpSum(202401, 202412, "RYC-2024-1", $"{LumpSumLaw} (t.j. Dz.U. 2024 poz. 776) art. 6, 11, 12 i 21", LumpSum2022, [HealthShare, .. Rent("200 000")], HalfHealth, "20.01"),
        LumpSum(202501, 202512, "RYC-2025-1", $"{LumpSumLaw} (t.j. Dz.U. 2025 poz. 843) art. 6, 11, 12 i 21", LumpSum2022, [HealthShare, .. Rent("200 000"), .. LumpSumLimits], HalfHealth, "20.01"),
        LumpSum(202601, 202612, "RYC-2026-1", $"{LumpSumLaw} (t.j. Dz.U. 2025 poz. 843) art. 6, 11, 12 i 21", LumpSum2022, [HealthShare, .. Rent("200 000"), .. LumpSumLimits], HalfHealth, "20.01", examples: LumpSumExamples),
        LumpSum(202701, 202712, "RYC-2027-1", $"{LumpSumLaw} (t.j. Dz.U. 2025 poz. 843, zm. Dz.U. 2026 poz. 1585) art. 6, 11, 12 i 21", LumpSum2022,
            [HealthShare, .. Rent("200 000", "15%"), .. LumpSumLimits], HalfHealth, "20.01", "Od 2027 r. nadwyżka najmu od podmiotu powiązanego jest opodatkowana stawką 15%.", LumpSumExamples),

        .. Old(201801, 201812, "PIT-2018-1", $"{PitLaw} (t.j. Dz.U. 2018 poz. 1509)", 18, "556,02", false),
        .. Old(201901, 201909, "PIT-2019-1", $"{PitLaw} (t.j. Dz.U. 2018 poz. 1509)", 18, "556,02", false),
        // Od października 2019 r. zaliczki liczyło się od początku roku stawką 17,75% (Dz.U. 2019 poz. 1835 art. 5 i art. 6 ust. 3).
        .. Old(201910, 201912, "PIT-2019-10-1", $"{PitLaw} (zm. Dz.U. 2019 poz. 1835, art. 5 i 6 ust. 3)", 17.75m, "548,30", false),
        .. Old(202001, 202012, "PIT-2020-1", $"{PitLaw} (zm. Dz.U. 2019 poz. 1835)", 17, "525,12", true),
        .. Old(202101, 202112, "PIT-2021-1", $"{PitLaw} (t.j. Dz.U. 2021 poz. 1128)", 17, "525,12", true),
        Pit(IncomeTaxForms.Scale, 202201, 202205, "PIT-2022-1", $"{PitLaw} (zm. Dz.U. 2021 poz. 2105) art. 27 ust. 1 i art. 44", Scale(17, 120_000, true),
            Advances("kwota_zmniejszajaca / 17%", "0", Reduction("5 100")), ScaleSteps, notes: "Bez ulgi dla klasy średniej: od czerwca 2022 r. przestała istnieć z mocą od 1 stycznia (Dz.U. 2022 poz. 1265 art. 18 ust. 2)."),
        Pit(IncomeTaxForms.Linear, 202201, 202205, "PIT-2022-1", $"{PitLaw} (zm. Dz.U. 2021 poz. 2105) art. 30c i 44", Linear, Advances("30 000", "0"), ScaleSteps),
        Pit(IncomeTaxForms.Scale, 202206, 202212, "PIT-2022-06-1", $"{PitLaw} (zm. Dz.U. 2022 poz. 1265, art. 18 i 25 ust. 2–3)", Scale(12, 120_000, true),
            [.. Advances("kwota_zmniejszajaca / 12%", "0", Reduction("3 600")).Where(x => x.Name != TaxRuleNames.SimplifiedAdvance),
                new(TaxRuleNames.SimplifiedAdvance, "MAX(0; JEŻELI(dochod_z_zeznania <= 120 000; dochod_z_zeznania * 17% - 5 100; 15 300 + (dochod_z_zeznania - 120 000) * 32%)) / 12 * JEŻELI(miesiac >= 7; 70,6%; 1)",
                    "Zaliczka uproszczona według dawnej skali, od lipca mniejsza o 29,4%", "Dz.U. 2022 poz. 1265 art. 25 ust. 3")], ScaleSteps),
        Pit(IncomeTaxForms.Linear, 202206, 202212, "PIT-2022-06-1", $"{PitLaw} (zm. Dz.U. 2022 poz. 1265, art. 18 i 25 ust. 2)", Linear,
            Advances("30 000", $"JEŻELI(miesiac >= 7; {LinearSimplified}; 0)", HealthLimit("8 700", "art. 30c ust. 2 pkt 2")), LinearSteps,
            notes: "Od rozliczenia za czerwiec albo II kwartał 2022 r. odlicza się składkę zdrowotną zapłaconą od stycznia. Zaliczki uproszczone: odliczenia składek ze stycznia–czerwca (art. 25 ust. 4) program nie rozkłada na miesiące."),
        .. Current(2023, "PIT-2023-1", "t.j. Dz.U. 2022 poz. 2647", "10 200", "M.P. 2022 poz. 1238"),
        .. Current(2024, "PIT-2024-1", "t.j. Dz.U. 2022 poz. 2647 ze zm.", "11 600", "M.P. 2023 poz. 1456"),
        .. Current(2025, "PIT-2025-1", "t.j. Dz.U. 2025 poz. 163", "12 900", "M.P. 2024 poz. 1084"),
        .. Current(2026, "PIT-2026-1", "t.j. Dz.U. 2026 poz. 592", "14 100", "M.P. 2025 poz. 1274"),
        // Skala bez zmian: ustawa z 5.11.2026 (druk sejmowy 3293) zawetowana, nieogłoszona — sprawdzone w API Sejmu 2026-12-19.
        .. Current(2027, "PIT-2027-1", "t.j. Dz.U. 2026 poz. 592", "15 100", "M.P. 2026 poz. 1163"),

        // ADR-087: limity i stawki środków trwałych.
        .. AssetRules.Defaults
    ];
}
