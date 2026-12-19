using System.Globalization;

namespace Vatowiec.SharedContracts;

public sealed record FixedAssetClass(string Symbol, string Name)
{
    public string Text => $"{Symbol} — {Name}";
}

// ADR-087 §3.2: Klasyfikacja Środków Trwałych 2016 (Dz.U. 2016 poz. 1864) i Wykaz rocznych stawek amortyzacyjnych (załącznik nr 1 do ustawy
// o PIT) — pliki programu. Stawki trafiają do zestawów reguł „Środki trwałe”, w których administrator instalacji może je zmienić.
public static class FixedAssetClasses
{
    private static string[][] Lines(string file, int columns)
    {
        using var stream = typeof(FixedAssetClasses).Assembly.GetManifestResourceStream("Vatowiec.SharedContracts.Data." + file)
            ?? throw new InvalidOperationException($"Brak pliku danych {file}.");
        using var reader = new StreamReader(stream);
        return [.. reader.ReadToEnd().Split('\n', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).Where(x => x[0] != '#').Select(x => x.Split(';', columns))];
    }

    public static readonly FixedAssetClass[] All = [.. Lines("kst-2016.txt", 2).Select(x => new FixedAssetClass(x[0], x[1]))];
    private static readonly Dictionary<string, FixedAssetClass> BySymbol = All.ToDictionary(x => x.Symbol, StringComparer.Ordinal);

    public static readonly TaxRuleRate[] StatutoryRates =
        [.. Lines("stawki-amortyzacji.txt", 3).Select(x => new TaxRuleRate(decimal.Parse(x[0], CultureInfo.GetCultureInfo("pl-PL")), x[2], Symbol: x[1]))];

    public static FixedAssetClass? Find(string? symbol) => symbol is not null && BySymbol.TryGetValue(symbol.Trim(), out var x) ? x : null;

    // Środek ma symbol rodzaju (trzy cyfry); grupa i podgrupa służą tylko stawkom.
    public static bool IsKind(string? symbol) => symbol?.Trim().Length == 3 && Find(symbol) is not null;

    public static int Group(string? symbol) => symbol is { Length: > 0 } x && char.IsAsciiDigit(x[0]) ? x[0] - '0' : -1;

    public static FixedAssetClass[] Search(string? text) => text?.Trim() is not { Length: > 0 } x ? [.. All.Where(c => c.Symbol.Length == 3)]
        : [.. All.Where(c => c.Symbol.Length == 3 && (c.Symbol.StartsWith(x, StringComparison.Ordinal) || c.Name.Contains(x, StringComparison.CurrentCultureIgnoreCase)))];

    // Stawki dla symbolu: najdokładniejsza pozycja Wykazu — rodzaj przed podgrupą, podgrupa przed grupą. Dla jednego symbolu Wykaz miewa
    // dwie pozycje o różnych nazwach — wybiera użytkownik.
    public static TaxRuleRate[] Rates(TaxRuleSet? set, string? symbol)
    {
        symbol = symbol?.Trim() ?? "";
        for (var length = symbol.Length; set is not null && length > 0; length--)
            if (set.Rates.Where(x => x.Symbol == symbol[..length]).ToArray() is { Length: > 0 } found) return found;
        return [];
    }
}

// ADR-087 §3.2: nazwane wartości zestawu „Środki trwałe”. Nazwy są kontraktem z zestawami instalacji.
public static class AssetRules
{
    public const string Form = "Assets";

    public const string LowValue = "prog_niskiej_wartosci";
    public const string Improvement = "prog_ulepszenia";
    public const string DeMinimis = "limit_jednorazowy_de_minimis";
    public const string NewAssets = "limit_jednorazowy_nowe";
    public const string NewAssetsMinimum = "nowe_wartosc_od";
    public const string NewAssetsSingleMinimum = "nowe_wartosc_pojedyncza";
    public const string ElectricCar = "samochod_elektryczny";
    public const string LowEmissionCar = "samochod_niskoemisyjny";
    public const string OtherCar = "samochod_inny";
    public const string BuildingFactor = "wspolczynnik_budynki";
    public const string MachineFactor = "wspolczynnik_maszyny";
    public const string ProgressFactor = "wspolczynnik_postep";
    public const string DecliningFactor = "wspolczynnik_degresywny";
    public const string DecliningRegionFactor = "wspolczynnik_degresywny_gmina";
    public const string SmallAsset = "indywidualna_prog_1";
    public const string MediumAsset = "indywidualna_prog_2";
    public const string SmallMonths = "indywidualna_miesiace_1";
    public const string MediumMonths = "indywidualna_miesiace_2";
    public const string LargeMonths = "indywidualna_miesiace_3";
    public const string VehicleMonths = "indywidualna_miesiace_transport";
    public const string BuildingMonths = "indywidualna_miesiace_budynki";
    public const string KioskMonths = "indywidualna_miesiace_kioski";
    public const string LicenceMonths = "licencje_miesiace";
    public const string DevelopmentMonths = "prace_rozwojowe_miesiace";
    public const string OtherIntangibleMonths = "pozostale_prawa_miesiace";
    public const string EquipmentSale = "prog_sprzedazy_wyposazenia";
    public const string LumpSumMovable = "ryczalt_sprzedaz_ruchome";
    public const string LumpSumProperty = "ryczalt_sprzedaz_nieruchomosci";

    public static readonly (string Name, string Description)[] Names =
    [
        (LowValue, "wartość, do której środek można zaliczyć wprost do kosztów albo odpisać jednorazowo"),
        (Improvement, "wydatki na ulepszenie w roku, powyżej których rośnie wartość początkowa"),
        (DeMinimis, "roczny limit odpisów jednorazowych małego podatnika i rozpoczynającego działalność (pomoc de minimis)"),
        (NewAssets, "roczny limit odpisów jednorazowych od środków fabrycznie nowych"),
        (NewAssetsMinimum, "najmniejsza wartość nowego środka albo kilku razem"),
        (NewAssetsSingleMinimum, "wartość każdego z kilku nowych środków — więcej niż"),
        (ElectricCar, "limit kosztu samochodu elektrycznego albo na wodór wpisanego do ewidencji w okresie zestawu"),
        (LowEmissionCar, "limit kosztu samochodu o emisji CO₂ poniżej 50 g/km"), (OtherCar, "limit kosztu pozostałych samochodów osobowych"),
        (BuildingFactor, "najwyższy współczynnik dla budynków i budowli (złe warunki)"), (MachineFactor, "najwyższy współczynnik dla maszyn i transportu (praca intensywna)"),
        (ProgressFactor, "najwyższy współczynnik dla grup 4–6 i 8 (szybki postęp techniczny)"),
        (DecliningFactor, "najwyższy współczynnik metody degresywnej"), (DecliningRegionFactor, "jak wyżej, w gminie zagrożonej bezrobociem"),
        (SmallAsset, "stawka indywidualna, grupy 3–6 i 8: wartość do tej kwoty — pierwszy okres"), (MediumAsset, "wartość do tej kwoty — drugi okres, powyżej — trzeci"),
        (SmallMonths, "pierwszy okres w miesiącach"), (MediumMonths, "drugi okres w miesiącach"), (LargeMonths, "trzeci okres w miesiącach"),
        (VehicleMonths, "najkrótszy okres dla środków transportu"), (BuildingMonths, "najkrótszy okres dla budynków i budowli"),
        (KioskMonths, "najkrótszy okres dla budynków z rodzajów 103 i 109"), (LicenceMonths, "najkrótszy okres dla licencji i praw autorskich"),
        (DevelopmentMonths, "najkrótszy okres dla prac rozwojowych"), (OtherIntangibleMonths, "najkrótszy okres dla pozostałych praw"),
        (EquipmentSale, "wartość wyposażenia, powyżej której sprzedaż jest przychodem firmy"),
        (LumpSumMovable, "ryczałt: stawka od sprzedaży ruchomego środka trwałego (%)"), (LumpSumProperty, "ryczałt: stawka od sprzedaży nieruchomości i praw (%)")
    ];

    // Bez tego limitu odpis jednorazowy małego podatnika jest wstrzymany; zestaw może go nie mieć (kwota zależy od kursu z października).
    public static (string Name, string Description)[] Required => [.. Names.Where(x => x.Name != DeMinimis)];

    private static TaxRuleParameter P(string name, string value, string? source) => new(name, value, Names.Single(x => x.Name == name).Description, source);

    private static TaxRuleParameter[] Parameters(string? deMinimis, string? rate, string electric, string lowEmission, string other, string cars) =>
    [
        P(LowValue, "10 000", "art. 22d ust. 1, art. 22f ust. 3"), P(Improvement, "10 000", "art. 22g ust. 17"),
        .. deMinimis is null ? [] : new[] { P(DeMinimis, deMinimis, "art. 22k ust. 7 i 12; " + rate) },
        P(NewAssets, "100 000", "art. 22k ust. 14"), P(NewAssetsMinimum, "10 000", "art. 22k ust. 15"), P(NewAssetsSingleMinimum, "3 500", "art. 22k ust. 15 pkt 2"),
        P(ElectricCar, electric, cars), P(LowEmissionCar, lowEmission, cars), P(OtherCar, other, cars),
        P(BuildingFactor, "1,4", "art. 22i ust. 2 pkt 1 (warunki pogorszone — 1,2)"), P(MachineFactor, "1,4", "art. 22i ust. 2 pkt 2"), P(ProgressFactor, "2", "art. 22i ust. 2 pkt 3"),
        P(DecliningFactor, "2", "art. 22k ust. 1"), P(DecliningRegionFactor, "3", "art. 22k ust. 2"),
        P(SmallAsset, "25 000", "art. 22j ust. 1 pkt 1"), P(MediumAsset, "50 000", "art. 22j ust. 1 pkt 1"),
        P(SmallMonths, "24", "art. 22j ust. 1 pkt 1 lit. a"), P(MediumMonths, "36", "art. 22j ust. 1 pkt 1 lit. b"), P(LargeMonths, "60", "art. 22j ust. 1 pkt 1 lit. c"),
        P(VehicleMonths, "30", "art. 22j ust. 1 pkt 2"), P(BuildingMonths, "120", "art. 22j ust. 1 pkt 3 i 4"), P(KioskMonths, "36", "art. 22j ust. 1 pkt 3 lit. a i b"),
        P(LicenceMonths, "24", "art. 22m ust. 1 pkt 1 i 2"), P(DevelopmentMonths, "12", "art. 22m ust. 1 pkt 3"), P(OtherIntangibleMonths, "60", "art. 22m ust. 1 pkt 4"),
        P(EquipmentSale, "1 500", "art. 14 ust. 2 pkt 1 lit. b"),
        P(LumpSumMovable, "3", "ustawa o ryczałcie art. 12 ust. 1 pkt 7 lit. f"), P(LumpSumProperty, "10", "ustawa o ryczałcie art. 12 ust. 10")
    ];

    private static TaxRuleSet Set(int from, int to, string version, string source, TaxRuleParameter[] parameters, TaxRuleRate[] rates, string? notes = null) =>
        new(Form, from * 100 + 1, to * 100 + 12, from == to ? $"Środki trwałe {from}" : $"Środki trwałe {from}–{to}", version, source, rates, parameters, [], [], [], Notes: notes);

    private const string OldCars = "art. 23 ust. 1 pkt 4 w brzmieniu sprzed 1.01.2026; Dz.U. 2021 poz. 2269 art. 30 i 41 pkt 4";
    private const string Cars = "art. 23 ust. 1 pkt 4";

    public static readonly TaxRuleSet[] Defaults =
    [
        Set(2019, 2025, "ST-2019-1", "ustawa o PIT art. 22a–22n i 23; limity samochodów wpisanych do ewidencji przed 1.01.2026 — Dz.U. 2021 poz. 2269 art. 30",
            Parameters(null, null, "225 000", "150 000", "150 000", OldCars), [],
            "Zestaw służy samochodom wpisanym do ewidencji w latach 2019–2025. Wykazu stawek i limitu de minimis z tych lat nie ma — stawkę podaje się na karcie."),
        Set(2026, 2026, "ST-2026-1", "ustawa o PIT (t.j. Dz.U. 2026 poz. 592) art. 22a–22n i 23, załącznik nr 1",
            Parameters("213 000", "kurs NBP z 1.10.2025: 4,2586", "225 000", "150 000", "100 000", Cars), FixedAssetClasses.StatutoryRates),
        Set(2027, 2027, "ST-2027-1", "ustawa o PIT (t.j. Dz.U. 2026 poz. 592, zm. Dz.U. 2026 poz. 1585) art. 22a–22n i 23, załącznik nr 1",
            Parameters("219 000", "kurs NBP z 1.10.2026: 4,3770", "225 000", "150 000", "100 000", Cars), FixedAssetClasses.StatutoryRates,
            "Od 2027 r. stawkę za dany rok można zmienić najpóźniej do terminu złożenia zeznania za ten rok (art. 22i ust. 9).")
    ];
}
