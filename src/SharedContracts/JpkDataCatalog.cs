namespace Vatowiec.SharedContracts;

public sealed record JpkDataName(string Name, JpkValueKind Kind, string Description);

// Źródło powtarzanych wierszy. Nazwy danych wiersza mają wspólny przedrostek, np. wpis.data. Nested — źródła dostępne tylko w wierszu.
public sealed record JpkDataSource(string Code, string Label, string Area, JpkDataName[] Names, JpkDataSource[] Nested);

// Część danych, z której korzysta definicja — według niej program wie, co wczytać.
public static class JpkDataAreas
{
    public const string Common = "Common";
    public const string Kpir = "Kpir";
    public const string Revenue = "Revenue";
    public const string Assets = "Assets";
    public const string Vat = "Vat";
    public static string Label(string? x) => x switch
    {
        Common => "Firma i okres",
        Kpir => "Księga",
        Revenue => "Ewidencja przychodów",
        Assets => "Środki trwałe",
        Vat => "Ewidencja VAT",
        _ => x ?? ""
    };
}

// ADR-089 §5: nazwy danych w definicjach plików JPK. To kontrakt z definicjami instalacji: nowe nazwy się dodaje, istniejących nie zmienia.
public static class JpkDataCatalog
{
    private static JpkDataName N(string name, string text) => new(name, JpkValueKind.Number, text);
    private static JpkDataName T(string name, string text) => new(name, JpkValueKind.Text, text);
    private static JpkDataName D(string name, string text) => new(name, JpkValueKind.Date, text);
    private static JpkDataName C(string name, string text) => new(name, JpkValueKind.Condition, text);

    public static readonly JpkDataName[] Common =
    [
        N("plik.cel", "cel złożenia: 0 — na żądanie, 1 — pierwszy raz, 2 — korekta"), T("plik.wytworzono", "data i godzina wytworzenia pliku"), T("plik.system", "nazwa i wersja programu"),
        C("plik.na_zadanie", "plik na żądanie urzędu"), C("plik.zgoda_na_brak", "użytkownik zgodził się na słowo „brak” we wpisach bez kontrahenta"),
        D("okres.od", "pierwszy dzień okresu"), D("okres.do", "ostatni dzień okresu"), N("okres.rok", "rok końca okresu"), N("okres.miesiac", "miesiąc końca okresu"),
        N("okres.kwartal", "kwartał końca okresu"),
        T("firma.nip", "NIP firmy"), T("firma.nazwa", "nazwa firmy"), C("firma.osoba_fizyczna", "firma osoby fizycznej"), T("firma.imie", "pierwsze imię właściciela"),
        T("firma.nazwisko", "nazwisko właściciela"), D("firma.data_urodzenia", "data urodzenia właściciela"), T("firma.email", "e-mail z kontaktu „Dla JPK”"),
        T("firma.telefon", "telefon z kontaktu „Dla JPK”"), T("firma.urzad_vat", "kod urzędu skarbowego dla VAT"), T("firma.urzad_dochodowy", "kod urzędu skarbowego dla podatku dochodowego"),
        T("firma.kraj", "adres rejestrowy: kod kraju"), T("firma.wojewodztwo", "adres rejestrowy: województwo"), T("firma.ulica", "adres rejestrowy: ulica"), T("firma.nr_domu", "adres rejestrowy: numer domu"),
        T("firma.nr_lokalu", "adres rejestrowy: numer lokalu"), T("firma.miejscowosc", "adres rejestrowy: miejscowość"), T("firma.kod_pocztowy", "adres rejestrowy: kod pocztowy"),
        C("podatek.ryczalt", "firma na ryczałcie na koniec okresu"), C("podatek.metoda_kasowa", "kasowy PIT (z danych pliku)")
    ];

    public static readonly JpkDataName[] Kpir =
    [
        N("rok.przychod", "przychód od początku roku do końca okresu"), N("rok.spis_poczatkowy", "spis z natury na początek roku"), N("rok.spis_koncowy", "spis z natury na koniec okresu"),
        N("rok.zakup_towarow", "zakup towarów i materiałów"), N("rok.koszty_uboczne", "koszty uboczne zakupu"), N("rok.wydatki", "wynagrodzenia i pozostałe wydatki"),
        N("rok.wynagrodzenia_w_naturze", "wynagrodzenia w naturze ujęte też w innych kolumnach"), N("rok.koszty", "koszty uzyskania przychodu razem"), N("rok.dochod", "dochód roku według objaśnień do wzoru księgi")
    ];

    public static readonly JpkDataName[] Vat =
    [
        C("ewidencja.jest", "plik zawiera ewidencję"), N("ewidencja.podatek_nalezny", "podatek należny z wierszy sprzedaży bez faktur do paragonów"), N("ewidencja.podatek_naliczony", "podatek naliczony z wierszy zakupu"),
        C("deklaracja.jest", "plik zawiera deklarację"),
        .. JpkVatNames.Amounts.Select(x => N("deklaracja." + x.ToLowerInvariant(), $"pole {x} deklaracji, w pełnych złotych")),
        .. JpkVatNames.Flags.Select(x => C("deklaracja." + x.ToLowerInvariant(), $"zaznaczenie {x} deklaracji")),
        T("deklaracja.p_61", "rodzaj przyszłego zobowiązania (P_61)"), T("deklaracja.p_ordzu", "uzasadnienie korekty")
    ];

    private static JpkDataName[] Entry(params JpkDataName[] rest) =>
    [
        N("wpis.lp", "Lp. w pliku"), D("wpis.data", "data zdarzenia albo przychodu"), T("wpis.numer_dowodu", "numer dowodu"), T("wpis.numer_ksef", "numer KSeF"),
        T("wpis.kraj", "kraj numeru podatkowego kontrahenta"), T("wpis.nip", "numer podatkowy kontrahenta w postaci wymaganej w pliku"), T("wpis.kontrahent", "nazwa kontrahenta"), T("wpis.adres", "adres kontrahenta"),
        C("wpis.bez_kontrahenta", "wpis bez nazwy, adresu i numeru kontrahenta"), T("wpis.uwagi", "uwagi"), .. rest
    ];

    private static JpkDataName[] VatRow(string second, string secondText, IEnumerable<string> flags, IEnumerable<string> amounts, string margin, params JpkDataName[] rest) =>
    [
        N("wiersz.lp", "Lp. w pliku"), T("wiersz.kraj", "kraj numeru podatkowego"), T("wiersz.nip", "numer podatkowy kontrahenta"), T("wiersz.kontrahent", "nazwa kontrahenta"),
        T("wiersz.numer_dowodu", "numer dowodu"), D("wiersz.data_wystawienia", "data wystawienia"), D(second, secondText), T("wiersz.numer_ksef", "numer KSeF"),
        C("wiersz.off", "oznaczenie OFF"), C("wiersz.bfk", "oznaczenie BFK"), C("wiersz.di", "oznaczenie DI"), T("wiersz.typ_dokumentu", "rodzaj dowodu, np. RO, WEW, FP, MK, VAT_RR"),
        .. flags.Select(x => C("wiersz." + x.ToLowerInvariant(), $"oznaczenie {x}")), .. amounts.Where(x => x != margin).Select(x => N("wiersz." + x.ToLowerInvariant(), $"kwota pola {x}")),
        N("wiersz.marza", "wartość brutto dostaw albo nabyć w procedurze marży"), .. rest
    ];

    public static readonly JpkDataSource[] Sources =
    [
        new("ksiega", "Wpisy księgi", JpkDataAreas.Kpir, Entry(
            T("wpis.opis", "opis zdarzenia"), N("wpis.przychod_sprzedaz", "sprzedaż towarów i usług"), N("wpis.przychod_pozostaly", "pozostałe przychody"), N("wpis.przychod", "razem przychód"),
            N("wpis.zakup_towarow", "zakup towarów i materiałów"), N("wpis.koszty_uboczne", "koszty uboczne zakupu"), N("wpis.wynagrodzenia", "wynagrodzenia"), N("wpis.pozostale_wydatki", "pozostałe wydatki"),
            N("wpis.wydatki", "razem wydatki"), N("wpis.wolna_kwota", "kwota w kolumnie „Wolna”"), T("wpis.wolny_tekst", "tekst w kolumnie „Wolna”"), T("wpis.badania_opis", "opis kosztu badań i rozwoju"),
            N("wpis.badania_kwota", "koszt badań i rozwoju")), []),
        new("spisy", "Spisy z natury w ciągu okresu", JpkDataAreas.Kpir, [D("spis.data", "data spisu"), N("spis.wartosc", "wartość spisu")], []),
        new("przychody", "Wpisy ewidencji przychodów (osobny wiersz na każdą stawkę)", JpkDataAreas.Revenue, Entry(
            D("wpis.data_wpisu", "data wpisu"), N("wpis.kwota", "kwota przychodu"), N("wpis.stawka", "stawka ryczałtu w procentach, np. 8,5")), []),
        new("srodki", "Środki trwałe i wartości niematerialne", JpkDataAreas.Assets,
        [
            N("srodek.lp", "Lp. w pliku"), T("srodek.numer", "numer inwentarzowy"), C("srodek.niematerialny", "wartość niematerialna i prawna"), T("srodek.nazwa", "nazwa"), T("srodek.symbol", "symbol KŚT"),
            D("srodek.data_nabycia", "data nabycia"), D("srodek.data_przyjecia", "data przyjęcia do używania"), T("srodek.numer_przyjecia", "numer dokumentu przyjęcia"),
            T("srodek.rodzaj_nabycia", "rodzaj dokumentu nabycia: S, D, N, W, F albo I"), T("srodek.dokument_nabycia", "numer dokumentu nabycia"),
            T("srodek.metoda", "metoda: L — liniowa, D — degresywna, J — jednorazowa, I — inna, X — brak amortyzacji"), N("srodek.stawka", "stawka podstawowa w procentach"),
            N("srodek.stawka_po_korekcie", "stawka po korekcie, gdy inna niż podstawowa"), N("srodek.wartosc_poczatkowa", "wartość początkowa"), N("srodek.wartosc_zaktualizowana", "wartość początkowa po zmianach"),
            N("srodek.zmiana_wartosci", "zmiana wartości początkowej"), N("srodek.odpisy_roku", "odpisy roku"), N("srodek.odpisy", "odpisy od początku"), N("srodek.odpisy_zaktualizowane", "odpisy od początku, gdy były korygowane"),
            C("srodek.wykreslony", "środek wykreślony do końca okresu"), D("srodek.data_wykreslenia", "data wykreślenia"), T("srodek.przyczyna_wykreslenia", "przyczyna: S, X, K, D, N albo I"),
            T("srodek.dokument_wykreslenia", "numer dokumentu wykreślenia"), C("srodek.reklasyfikacja", "reklasyfikacja")
        ], [new("faktury_sprzedazy", "Faktury sprzedaży środka w KSeF", JpkDataAreas.Assets, [T("faktura.numer_ksef", "numer KSeF faktury sprzedaży")], [])]),
        new("sprzedaz_vat", "Ewidencja sprzedaży VAT", JpkDataAreas.Vat, VatRow("wiersz.data_sprzedazy", "data sprzedaży, gdy inna niż wystawienia", [.. JpkV7Fields.Gtu, .. JpkV7Fields.SaleProcedures],
            JpkV7Fields.SaleAmounts, JpkV7Fields.SaleMargin, C("wiersz.korekta_podstawy", "ulga na złe długi (KorektaPodstawyOpodt)"), D("wiersz.termin_platnosci", "termin płatności przy uldze"),
            D("wiersz.data_zaplaty", "data zapłaty przy uldze")), []),
        new("zakup_vat", "Ewidencja zakupu VAT", JpkDataAreas.Vat, VatRow("wiersz.data_wplywu", "data wpływu, gdy inna niż wystawienia", [JpkV7Fields.Import], JpkV7Fields.PurchaseAmounts, JpkV7Fields.PurchaseMargin), [])
    ];

    public static IEnumerable<(string Area, JpkDataName Name)> Globals =>
        Common.Select(x => (JpkDataAreas.Common, x)).Concat(Kpir.Select(x => (JpkDataAreas.Kpir, x))).Concat(Vat.Select(x => (JpkDataAreas.Vat, x)));

    // Nazwa pola własnego w formule: pole.x (plik), wpis.pole.x, srodek.pole.x, kontrahent.pole.x.
    public static string OwnName(OwnField field) => field.Place switch
    {
        OwnFieldPlaces.File => "pole.",
        OwnFieldPlaces.Asset => "srodek.pole.",
        OwnFieldPlaces.Contractor => "kontrahent.pole.",
        OwnFieldPlaces.Kpir or OwnFieldPlaces.Revenue => "wpis.pole.",
        // Miejsca spoza plików JPK (ADR-089 §12): własny początek nazwy, żeby pole nie zostało wzięte za pole wpisu.
        _ => field.Place + ".pole."
    } + field.Name;

    public static bool IsIn(OwnField field, string? source) => field.Place switch
    {
        OwnFieldPlaces.File => source is null,
        OwnFieldPlaces.Kpir => source == "ksiega",
        OwnFieldPlaces.Revenue => source == "przychody",
        OwnFieldPlaces.Asset => source == "srodki",
        OwnFieldPlaces.Contractor => source is "ksiega" or "przychody" or "sprzedaz_vat" or "zakup_vat",
        _ => false
    };
}

// Pola deklaracji VAT-7/VAT-7K (obu wzorów JPK_V7; P_57 tylko w (2), P_360 tylko w (3)). Kwoty i zaznaczenia mają w pliku inny rodzaj wartości.
public static class JpkVatNames
{
    public static readonly string[] Flags = ["P_540", "P_55", "P_56", "P_560", "P_57", "P_58", "P_59", "P_63", "P_64", "P_65", "P_66", "P_660", "P_67"];
    public static readonly string[] Amounts =
    [
        .. Enumerable.Range(10, 27).Select(x => $"P_{x}"), "P_360", .. Enumerable.Range(37, 18).Select(x => $"P_{x}"), "P_60", "P_62", "P_68", "P_69"
    ];
}
