using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Definicja razem ze schematem, według którego powstaje i jest sprawdzany plik.
public sealed record JpkReadyDefinition(JpkDefinition Definition, JpkSchema Schema)
{
    public JpkLedgerBuild Build(JpkFileData data, IReadOnlyList<OwnField>? own = null) => JpkDefinitionWriter.Build(Definition, Schema, data, own);
}

// ADR-089: definicje programu dla wzorów obowiązujących od 2026 r. oraz JPK_V7(2) — w tym samym formacie co definicje instalacji. Wzory JPK_PKPIR i JPK_EWP
// sprzed 2026 r. są w kodzie (JpkLedgerWriters), bo już się nie zmienią.
public static class JpkDefinitionDefaults
{
    private static readonly Lazy<JpkReadyDefinition> KpirFile = new(() => Kpir(JpkSchema.BuiltIn("http://jpk.mf.gov.pl/wzor/2024/10/30/10302/", "JPK_PKPIR_3.xsd")));
    private static readonly Lazy<JpkReadyDefinition> RevenueFile = new(() => Revenue(JpkSchema.BuiltIn("http://jpk.mf.gov.pl/wzor/2024/10/30/10301/", "JPK_EWP_4.xsd")));
    private static readonly Lazy<JpkReadyDefinition> AssetsFile = new(() => Assets(JpkSchema.BuiltIn("http://jpk.mf.gov.pl/wzor/2024/11/26/11262/", "JPK_ST_1.xsd")));
    private static readonly Lazy<JpkReadyDefinition> MonthlyFile = new(() => Vat(JpkSchema.BuiltIn(JpkV7Schema.MonthlyNamespace, "JPK_V7M_3.xsd"), quarterly: false, JpkV7Fields.FirstPeriod, JpkDefinition.NoEnd));
    private static readonly Lazy<JpkReadyDefinition> QuarterlyFile = new(() => Vat(JpkSchema.BuiltIn(JpkV7Schema.QuarterlyNamespace, "JPK_V7K_3.xsd"), quarterly: true, JpkV7Fields.FirstPeriod, JpkDefinition.NoEnd));
    private static readonly Lazy<JpkReadyDefinition> MonthlyFile2 = new(() => Vat(JpkSchema.BuiltIn(JpkV7Schema.MonthlyNamespace2, "JPK_V7M_2.xsd"), quarterly: false, JpkV7Fields.SecondVersionPeriod, JpkV7Fields.LastSecondVersionPeriod));
    private static readonly Lazy<JpkReadyDefinition> QuarterlyFile2 = new(() => Vat(JpkSchema.BuiltIn(JpkV7Schema.QuarterlyNamespace2, "JPK_V7K_2.xsd"), quarterly: true, JpkV7Fields.SecondVersionPeriod, JpkV7Fields.LastSecondVersionPeriod));

    public static JpkReadyDefinition[] All => [KpirFile.Value, RevenueFile.Value, AssetsFile.Value, MonthlyFile.Value, QuarterlyFile.Value, MonthlyFile2.Value, QuarterlyFile2.Value];

    // Plik schematu wbudowany w program, z którego powstała definicja.
    public static string SchemaFile(string systemCode) => systemCode switch
    {
        "JPK_PKPIR (3)" => "JPK_PKPIR_3.xsd",
        "JPK_EWP (4)" => "JPK_EWP_4.xsd",
        "JPK_ST (1)" => "JPK_ST_1.xsd",
        "JPK_V7M (3)" => "JPK_V7M_3.xsd",
        "JPK_V7K (3)" => "JPK_V7K_3.xsd",
        "JPK_V7M (2)" => "JPK_V7M_2.xsd",
        "JPK_V7K (2)" => "JPK_V7K_2.xsd",
        _ => throw new ArgumentOutOfRangeException(nameof(systemCode), systemCode, "Nieznana definicja programu.")
    };

    private static JpkReadyDefinition New(JpkSchema schema, string name, int from, string[] modes, bool authData, JpkField[] fields, JpkCheck[] checks, int? yearlyFrom = null, int to = JpkDefinition.NoEnd)
    {
        var x = schema.Info;
        return new(new(x.FormCode, x.SystemCode, x.SchemaVersion, x.Variant, x.Namespace, name, from, to, modes, true, authData, fields, checks, [], YearlyFrom: yearlyFrom), schema);
    }

    private static JpkField F(string path, string value, string? condition = null) => new(path, value, Condition: condition);
    // Wymagane: brak wstrzymuje plik.
    private static JpkField B(string path, string value, string? text = null, string? condition = null) => new(path, value, JpkMissing.Block, text, condition);
    private static JpkField When(string path, string condition) => new(path, Condition: condition);
    private static JpkField Rows(string path, string source) => new(path, Source: source);

    // --- Części wspólne ---

    private static JpkField[] Subject(bool emailRequired)
    {
        const string person = "Podmiot1/OsobaFizyczna", company = "Podmiot1/OsobaNiefizyczna", nip = "NIP firmy (kontrahent 0) musi mieć 10 cyfr.";
        JpkField[] Contact(string path) =>
        [
            emailRequired ? B($"{path}/Email", "firma.email", "Brak adresu e-mail do JPK (kontakt „Dla JPK” firmy).") : F($"{path}/Email", "firma.email"), F($"{path}/Telefon", "firma.telefon")
        ];
        return
        [
            When(person, "firma.osoba_fizyczna"), B($"{person}/NIP", "firma.nip", nip), B($"{person}/ImiePierwsze", "firma.imie", "Brak imienia w kontakcie „Właściciel” firmy."),
            B($"{person}/Nazwisko", "firma.nazwisko", "Brak nazwiska w kontakcie „Właściciel” firmy."), B($"{person}/DataUrodzenia", "firma.data_urodzenia", "Brak daty urodzenia w kontakcie „Właściciel” firmy."),
            .. Contact(person),
            When(company, "NIE(firma.osoba_fizyczna)"), B($"{company}/NIP", "firma.nip", nip), B($"{company}/PelnaNazwa", "firma.nazwa", "Brak nazwy firmy (kontrahent 0)."), .. Contact(company)
        ];
    }

    private static JpkField[] LedgerHead =>
    [
        F("Naglowek/CelZlozenia", "plik.cel"), F("Naglowek/DataWytworzeniaJPK", "plik.wytworzono"), F("Naglowek/DataOd", "okres.od"), F("Naglowek/DataDo", "okres.do"),
        B("Naglowek/KodUrzedu", "firma.urzad_dochodowy", "Brak kodu urzędu skarbowego (podatek dochodowy) — Ustawienia firmy → Podatki."), .. Subject(emailRequired: false)
    ];

    private static readonly JpkCheck OneYear = new("ROK(okres.od) <> ROK(okres.do)", "Okres pliku musi mieścić się w jednym roku.");
    private static readonly string[] LedgerModes = [JpkModes.Yearly, JpkModes.OnDemand];

    // Wskazania dowodu i kontrahenta we wpisie księgi i ewidencji przychodów.
    private static JpkField[] Entry(string row, string source, string proof, string ksef, string country, string taxId) =>
    [
        Rows(row, source), new($"{row}/{proof}", "wpis.numer_dowodu", JpkMissing.Block, "Brak numeru dowodu.", Cut: true), F($"{row}/{ksef}", "wpis.numer_ksef"),
        B($"{row}/{country}", "wpis.kraj", "Brak kraju przy numerze podatkowym kontrahenta.", "NIE(CZY.PUSTE(wpis.nip))"), F($"{row}/{taxId}", "wpis.nip")
    ];

    // --- JPK_PKPIR (3) ---

    private static JpkReadyDefinition Kpir(JpkSchema schema)
    {
        const string row = "PKPIRWiersz/";
        return New(schema, JpkLedgerKinds.Label(JpkLedgerKinds.Kpir), 202601, LedgerModes, true,
        [
            .. LedgerHead, F("Podmiot1/Kasowy_PIT", "podatek.metoda_kasowa"),
            F("PKPIRInfo/P_1", "rok.spis_poczatkowy"), F("PKPIRInfo/P_2", "rok.spis_koncowy"), F("PKPIRInfo/P_3", "rok.koszty"), F("PKPIRInfo/P_4", "rok.dochod"),
            Rows("PKPIRSpis", "spisy"), F("PKPIRSpis/P_5A", "spis.data"), F("PKPIRSpis/P_5B", "spis.wartosc"),
            .. Entry("PKPIRWiersz", "ksiega", "K_3A", "K_3B", "K_4A", "K_4B"),
            F(row + "K_1", "wpis.lp"), B(row + "K_2", "wpis.data", "Brak daty zdarzenia."),
            new(row + "K_5A", "wpis.kontrahent", JpkMissing.Constant, JpkLedgerXml.Placeholder, Cut: true), new(row + "K_5B", "wpis.adres", JpkMissing.Constant, JpkLedgerXml.Placeholder, Cut: true),
            new(row + "K_6", "wpis.opis", JpkMissing.Block, "Brak opisu zdarzenia.", Cut: true),
            F(row + "K_7", "wpis.przychod_sprzedaz"), F(row + "K_8", "wpis.przychod_pozostaly"), F(row + "K_9", "wpis.przychod"), F(row + "K_10", "wpis.zakup_towarow"), F(row + "K_11", "wpis.koszty_uboczne"),
            F(row + "K_12", "wpis.wynagrodzenia"), F(row + "K_13", "wpis.pozostale_wydatki"), F(row + "K_14", "wpis.wydatki"), F(row + "K_15", "wpis.wolna_kwota"),
            new(row + "K_16A", "wpis.badania_opis", JpkMissing.Block, "Koszt badań i rozwoju nie ma opisu.", "NIE(CZY.PUSTE(wpis.badania_kwota))", Cut: true), F(row + "K_16B", "wpis.badania_kwota"),
            new(row + "K_17", "wpis.uwagi", Cut: true),
            F("PKPIRCtrl/LiczbaWierszy", "LICZBA(ksiega)"), F("PKPIRCtrl/SumaPrzychodow", "SUMA(ksiega; wpis.przychod)")
        ],
        [
            OneYear,
            new("LICZBA(ksiega) = 0", "W tym okresie księga nie ma żadnego wpisu. Wzór MF wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć — co zrobić, ustal z urzędem skarbowym."),
            new("ORAZ(NIE(wpis.bez_kontrahenta); CZY.PUSTE(wpis.kontrahent); CZY.PUSTE(wpis.adres))", "Brak nazwy i adresu kontrahenta — wzór MF wymaga obu.", Source: "ksiega"),
            new("ORAZ(CZY.PUSTE(wpis.kontrahent); NIE(CZY.PUSTE(wpis.adres)))", "Brak nazwy kontrahenta — wzór MF wymaga nazwy i adresu.", Source: "ksiega"),
            new("ORAZ(CZY.PUSTE(wpis.adres); NIE(CZY.PUSTE(wpis.kontrahent)))", "Brak adresu kontrahenta — wzór MF wymaga nazwy i adresu.", Source: "ksiega"),
            new("ORAZ(NIE(plik.zgoda_na_brak); LICZBA(ksiega; wpis.bez_kontrahenta) > 0)", "Wpisy bez kontrahenta: {LICZBA(ksiega; wpis.bez_kontrahenta)} (np. raport fiskalny, lista płac, odpisy). "
                + $"Wzór MF wymaga tu tekstu — potwierdź, że w pliku ma być słowo „{JpkLedgerXml.Placeholder}”."),
            new("LICZBA(ksiega; NIE(CZY.PUSTE(wpis.wolny_tekst))) > 0", "Wpisy z tekstem w kolumnie „Wolna”: {LICZBA(ksiega; NIE(CZY.PUSTE(wpis.wolny_tekst)))}. Wzór MF przyjmuje w niej tylko kwotę, więc tekst do pliku nie trafi.", false)
        ], JpkLedgerKinds.FirstAnnualYear);
    }

    // --- JPK_EWP (4) ---

    private static JpkReadyDefinition Revenue(JpkSchema schema)
    {
        const string row = "EWPWiersz/";
        return New(schema, JpkLedgerKinds.Label(JpkLedgerKinds.Revenue), 202601, LedgerModes, true,
        [
            .. LedgerHead, F("Podmiot1/Kasowy_PIT", "podatek.metoda_kasowa"),
            .. Entry("EWPWiersz", "przychody", "K_4", "K_5", "K_6", "K_7"),
            F(row + "K_1", "wpis.lp"), B(row + "K_2", "wpis.data_wpisu", "Brak daty wpisu."), B(row + "K_3", "wpis.data", "Brak daty uzyskania przychodu."),
            F(row + "K_8", "wpis.kwota"), F(row + "K_9", "TEKST(wpis.stawka)"), new(row + "K_10", "wpis.uwagi", Cut: true),
            F("EWPCtrl/LiczbaWierszy", "LICZBA(przychody)"), F("EWPCtrl/SumaPrzychodow", "SUMA(przychody; wpis.kwota)")
        ],
        [
            OneYear,
            new("LICZBA(przychody) = 0", "W tym okresie ewidencja przychodów nie ma żadnego wpisu. Wzór MF wymaga co najmniej jednego wiersza, więc takiego pliku nie da się złożyć — co zrobić, ustal z urzędem skarbowym.")
        ], JpkLedgerKinds.FirstAnnualYear);
    }

    // --- JPK_ST (1) ---

    private static JpkReadyDefinition Assets(JpkSchema schema)
    {
        // Wykaz przy ryczałcie (F) i ewidencja przy księdze (G) różnią się numerami i kilkoma polami.
        static JpkField[] Common(string path, char x, int rate, int value, int end) =>
        [
            Rows(path, "srodki"), F($"{path}/{x}_1", "srodek.lp"), B($"{path}/{x}_2", "srodek.data_nabycia", "Brak daty nabycia.", "NIE(srodek.niematerialny)"),
            B($"{path}/{x}_3", "srodek.data_nabycia", "Brak daty nabycia wartości niematerialnej.", "srodek.niematerialny"), B($"{path}/{x}_4", "srodek.data_przyjecia", "Brak daty przyjęcia do używania."),
            new($"{path}/{x}_5", "srodek.numer_przyjecia", Cut: true), B($"{path}/{x}_6", "srodek.rodzaj_nabycia", "Brak rodzaju dokumentu nabycia."),
            new($"{path}/{x}_7", "srodek.nazwa", JpkMissing.Block, "Brak nazwy.", Cut: true), new($"{path}/{x}_8", "srodek.symbol", Cut: true),
            B($"{path}/{x}_{rate}", "TEKST(srodek.stawka)", "Brak stawki amortyzacyjnej — uzupełnij zasady odpisów albo symbol KŚT."), F($"{path}/{x}_{value}", "srodek.wartosc_poczatkowa"),
            F($"{path}/{x}_{value + 1}", "srodek.wartosc_zaktualizowana"), F($"{path}/{x}_{end}", "srodek.data_wykreslenia"), F($"{path}/{x}_{end + 1}", "srodek.przyczyna_wykreslenia"),
            new($"{path}/{x}_{end + 2}", "srodek.dokument_wykreslenia", JpkMissing.Block, "Brak numeru dokumentu wykreślenia z ewidencji — uzupełnij zdarzenie.", "srodek.wykreslony", Cut: true),
            new($"{path}/KSeF/{x}_{end + 3}", "faktura.numer_ksef", Source: "faktury_sprzedazy"), F($"{path}/{x}_{end + 4}", "JEŻELI(srodek.reklasyfikacja; 1; 2)")
        ];
        return New(schema, JpkLedgerKinds.Label(JpkLedgerKinds.Assets), 202601, LedgerModes, false,
        [
            .. LedgerHead, F("Podmiot1/ZnacznikST", "JEŻELI(podatek.ryczalt; \"1\"; \"2\")"),
            When("EWP", "podatek.ryczalt"), .. Common("EWP/Wiersz", 'F', 9, 10, 12),
            When("PKPIR", "NIE(podatek.ryczalt)"), .. Common("PKPIR/Wiersz", 'G', 10, 12, 18),
            F("PKPIR/Wiersz/G_9", "srodek.metoda"), F("PKPIR/Wiersz/G_11", "TEKST(srodek.stawka_po_korekcie)"), F("PKPIR/Wiersz/G_14", "srodek.odpisy_roku"), F("PKPIR/Wiersz/G_15", "srodek.odpisy"),
            F("PKPIR/Wiersz/G_16", "srodek.odpisy_zaktualizowane"), F("PKPIR/Wiersz/G_17", "srodek.zmiana_wartosci")
        ],
        [
            OneYear,
            new("ORAZ(NIE(srodek.niematerialny); CZY.PUSTE(srodek.symbol))", "Brak symbolu KŚT.", false, "srodki"),
            // Numer dokumentu przyjęcia można pominąć tylko przy środkach wpisanych przed 2026 r. (Dz.U. 2025 poz. 1311 § 5, poz. 1294 § 10).
            new("ORAZ(CZY.PUSTE(srodek.numer_przyjecia); ROK(srodek.data_przyjecia) >= 2026)", "Brak numeru dokumentu przyjęcia do używania — pole wymagane dla składników wpisanych od 2026 r.", Source: "srodki"),
            new("ORAZ(CZY.PUSTE(srodek.numer_przyjecia); NIE(ROK(srodek.data_przyjecia) >= 2026))", "Brak numeru dokumentu przyjęcia do używania (składnik sprzed 2026 r. — można pominąć).", false, "srodki")
        ], JpkLedgerKinds.FirstAnnualAssetsYear);
    }

    // --- JPK_V7M i JPK_V7K: wzór (3) od lutego 2026 i wzór (2) za okresy 01.2022–01.2026 ---

    // Wzory różnią się tylko polami, które wskazuje JpkV7Fields: oznaczenia KSeF, K_360, P_360 i P_57.
    private static JpkReadyDefinition Vat(JpkSchema schema, bool quarterly, int from, int to)
    {
        static JpkField[] Ksef(string path) => [F($"{path}/NrKSeF", "wiersz.numer_ksef"), F($"{path}/OFF", "wiersz.off"), F($"{path}/BFK", "wiersz.bfk"), F($"{path}/DI", "wiersz.di")];
        IEnumerable<string> Known(IEnumerable<string> fields) => fields.Where(x => JpkV7Fields.MissingField(x, from) is null);
        static string Name(string field) => field.ToLowerInvariant();
        JpkField[] Row(string path, string source, string lp, string number, string name, string proof, string issued, string second, string secondValue) =>
        [
            Rows(path, source), F($"{path}/{lp}", "wiersz.lp"), F($"{path}/KodKrajuNadaniaTIN", "wiersz.kraj"), new($"{path}/{number}", "wiersz.nip", JpkMissing.Constant, "BRAK"),
            new($"{path}/{name}", "wiersz.kontrahent", JpkMissing.Constant, "BRAK"), B($"{path}/{proof}", "wiersz.numer_dowodu", "Brak numeru dowodu."), F($"{path}/{issued}", "wiersz.data_wystawienia"),
            F($"{path}/{second}", secondValue), .. JpkV7Fields.HasKsefMarkers(from) ? Ksef(path) : []
        ];
        const string head = "Deklaracja/Naglowek", positions = "Deklaracja/PozycjeSzczegolowe", sale = "Ewidencja/SprzedazWiersz", purchase = "Ewidencja/ZakupWiersz";
        return New(schema, quarterly ? "JPK_VAT z deklaracją kwartalną" : "JPK_VAT z deklaracją miesięczną", from, [JpkModes.Monthly], true,
        [
            F("Naglowek/DataWytworzeniaJPK", "plik.wytworzono"), F("Naglowek/NazwaSystemu", "plik.system"), F("Naglowek/CelZlozenia", "plik.cel"),
            B("Naglowek/KodUrzedu", "firma.urzad_vat", "Brak kodu urzędu skarbowego (VAT) w parametrach firmy."), F("Naglowek/Rok", "okres.rok"), F("Naglowek/Miesiac", "okres.miesiac"),
            .. Subject(emailRequired: true),
            When("Deklaracja", "deklaracja.jest"), .. quarterly ? new[] { F($"{head}/Kwartal", "okres.kwartal") } : [],
            .. Known(JpkV7DeclarationCalculator.Order).Select(x => F($"{positions}/{x}", "deklaracja." + Name(x))), F("Deklaracja/Pouczenia", "1"),
            When("Ewidencja", "ewidencja.jest"),
            .. Row(sale, "sprzedaz_vat", "LpSprzedazy", "NrKontrahenta", "NazwaKontrahenta", "DowodSprzedazy", "DataWystawienia", "DataSprzedazy", "wiersz.data_sprzedazy"),
            F($"{sale}/TypDokumentu", "wiersz.typ_dokumentu"), .. JpkV7Fields.Gtu.Concat(JpkV7Fields.SaleProcedures).Select(x => F($"{sale}/{x}", "wiersz." + Name(x))),
            F($"{sale}/{JpkV7Fields.BasisCorrection}", "wiersz.korekta_podstawy"), F($"{sale}/TerminPlatnosci", "wiersz.termin_platnosci"), F($"{sale}/DataZaplaty", "wiersz.data_zaplaty"),
            .. Known(JpkV7Fields.SaleAmounts).Select(x => F($"{sale}/{x}", x == JpkV7Fields.SaleMargin ? "wiersz.marza" : "wiersz." + Name(x))),
            F("Ewidencja/SprzedazCtrl/LiczbaWierszySprzedazy", "LICZBA(sprzedaz_vat)"), F("Ewidencja/SprzedazCtrl/PodatekNalezny", "ewidencja.podatek_nalezny"),
            .. Row(purchase, "zakup_vat", "LpZakupu", "NrDostawcy", "NazwaDostawcy", "DowodZakupu", "DataZakupu", "DataWplywu", "wiersz.data_wplywu"),
            F($"{purchase}/DokumentZakupu", "wiersz.typ_dokumentu"), F($"{purchase}/{JpkV7Fields.Import}", "wiersz.imp"),
            .. JpkV7Fields.PurchaseAmounts.Select(x => F($"{purchase}/{x}", x == JpkV7Fields.PurchaseMargin ? "wiersz.marza" : "wiersz." + Name(x))),
            F("Ewidencja/ZakupCtrl/LiczbaWierszyZakupow", "LICZBA(zakup_vat)"), F("Ewidencja/ZakupCtrl/PodatekNaliczony", "ewidencja.podatek_naliczony")
        ], [], to: to);
    }
}
