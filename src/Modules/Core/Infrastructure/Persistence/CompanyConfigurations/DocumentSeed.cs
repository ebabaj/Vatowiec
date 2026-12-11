namespace Vatowiec.Core.Infrastructure.Persistence.CompanyConfigurations;

// Dane startowe słowników dokumentów (ADR-049). Słowniki są edytowalne przez użytkownika;
// to tylko stan początkowy nowej i migrowanej bazy firmy. Opisy GTU i procedur pochodzą
// ze schematu FA(3) http://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd.
internal static class DocumentSeed
{
    private static readonly DateTimeOffset At = DateTimeOffset.UnixEpoch;

    private static object Kind(int id, string symbol, string name, string direction, string? invoiceKind, int? correctionKindId) =>
        new
        {
            Id = id,
            Symbol = symbol,
            Name = name,
            Direction = direction,
            InvoiceKind = invoiceKind,
            CorrectionKindId = correctionKindId,
            IsActive = true,
            CreatedAtUtc = At,
            UpdatedAtUtc = At
        };

    // Identyfikatory jak w arkuszu właściciela; dokument pierwotny wskazuje rodzaj korekty.
    public static object[] Kinds() =>
    [
        Kind(1, "FS", "Faktura sprzedaży", "Sale", "VAT", 2),
        Kind(2, "FKS", "Korekta faktury sprzedaży", "Sale", "KOR", null),
        Kind(3, "FZS", "Faktura zaliczkowa sprzedaży", "Sale", "ZAL", 4),
        Kind(4, "FKZS", "Korekta faktury zaliczkowej sprzedaży", "Sale", "KOR_ZAL", null),
        Kind(5, "FRS", "Faktura rozliczeniowa sprzedaży", "Sale", "ROZ", 6),
        Kind(6, "FKRS", "Korekta faktury rozliczeniowej sprzedaży", "Sale", "KOR_ROZ", null),
        Kind(7, "FUS", "Faktura uproszczona sprzedaży", "Sale", "UPR", null),
        Kind(8, "FZ", "Faktura zakupu", "Purchase", "VAT", 9),
        Kind(9, "FKZ", "Korekta faktury zakupu", "Purchase", "KOR", null),
        Kind(10, "FZZ", "Faktura zaliczkowa zakupu", "Purchase", "ZAL", 11),
        Kind(11, "FKZZ", "Korekta faktury zaliczkowej zakupu", "Purchase", "KOR_ZAL", null),
        Kind(12, "FRZ", "Faktura rozliczeniowa zakupu", "Purchase", "ROZ", 13),
        Kind(13, "FKRZ", "Korekta faktury rozliczeniowej zakupu", "Purchase", "KOR_ROZ", null),
        Kind(14, "FUZ", "Faktura uproszczona zakupu", "Purchase", "UPR", null),
        Kind(15, "RS", "Rachunek sprzedaży", "Sale", null, null),
        Kind(16, "RZ", "Rachunek zakupu", "Purchase", null, null),
        Kind(17, "RF", "Raport fiskalny", "Sale", null, null),
        Kind(18, "DW", "Dowód wewnętrzny", "Internal", null, null),
        Kind(19, "NKO", "Nota obciążeniowa wystawiona", "Sale", null, null),
        Kind(20, "NKR", "Nota obciążeniowa otrzymana", "Purchase", null, null),
        Kind(21, "WB", "Wyciąg bankowy", "Internal", null, null),
        Kind(22, "LP", "Lista płac", "Internal", null, null),
        Kind(23, "POL", "Polisa ubezpieczeniowa", "Purchase", null, null),
        Kind(24, "PK", "Polecenie księgowania", "Internal", null, null),
        Kind(25, "SAD", "Dokument celny", "Purchase", null, null),
        Kind(26, "FRR", "Faktura VAT RR", "Purchase", null, 27),
        Kind(27, "FKRR", "Korekta faktury VAT RR", "Purchase", null, null),
        Kind(28, "ZS", "Zamówienie sprzedaży", "Sale", null, null),
        Kind(29, "ZZ", "Zamówienie zakupu", "Purchase", null, null),
    ];

    private static object Role(int id, string code, string name, string faElement, byte? faRoleCode) =>
        new { Id = id, Code = code, Name = name, FaElement = faElement, FaRoleCode = faRoleCode, IsActive = true, CreatedAtUtc = At, UpdatedAtUtc = At };

    public static object[] PartyRoles() =>
    [
        Role(1, "Seller", "Sprzedawca", "Podmiot1", null),
        Role(2, "Buyer", "Nabywca", "Podmiot2", null),
        Role(3, "Factor", "Faktor", "Podmiot3", 1),
        Role(4, "Recipient", "Odbiorca", "Podmiot3", 2),
        Role(5, "OriginalEntity", "Podmiot pierwotny", "Podmiot3", 3),
        Role(6, "AdditionalBuyer", "Dodatkowy nabywca", "Podmiot3", 4),
        Role(7, "InvoiceIssuer", "Wystawca faktury", "Podmiot3", 5),
        Role(8, "Payer", "Dokonujący płatności", "Podmiot3", 6),
        Role(9, "JstIssuer", "JST – wystawca", "Podmiot3", 7),
        Role(10, "JstRecipient", "JST – odbiorca", "Podmiot3", 8),
        Role(11, "VatGroupIssuer", "Członek GV – wystawca", "Podmiot3", 9),
        Role(12, "VatGroupRecipient", "Członek GV – odbiorca", "Podmiot3", 10),
        Role(13, "Employee", "Pracownik", "Podmiot3", 11),
        Role(14, "EnforcementAuthority", "Organ egzekucyjny", "PodmiotUpowazniony", 1),
        Role(15, "Bailiff", "Komornik", "PodmiotUpowazniony", 2),
        Role(16, "TaxRepresentative", "Przedstawiciel podatkowy", "PodmiotUpowazniony", 3),
        Role(17, "OriginalSeller", "Sprzedawca przed korektą", "Podmiot1K", null),
        Role(18, "OriginalBuyer", "Nabywca przed korektą", "Podmiot2K", null),
    ];

    private static object Coded(int id, string code, string name) =>
        new { Id = id, Code = code, Name = name, IsActive = true, CreatedAtUtc = At, UpdatedAtUtc = At };

    public static object[] RelationKinds() =>
    [
        Coded(1, "COR", "Korekta dokumentu"),
        Coded(2, "ADV", "Rozliczenie zaliczki"),
        Coded(3, "PAY", "Dokument zapłaty"),
        Coded(4, "ORD", "Zamówienie lub umowa"),
    ];

    public static object[] ExchangeRateKinds() =>
    [
        Coded(1, "ADVANCE", "Kurs dla faktury zaliczkowej"),
        Coded(2, "BEFORE_CORRECTION", "Kurs przed korektą"),
        Coded(3, "ADVANCE_PAYMENT", "Kurs zapłaty przed fakturą zaliczkową"),
        Coded(4, "LINE", "Kurs dla pozycji"),
        Coded(5, "DOCUMENT", "Kurs dla całego dokumentu"),
    ];

    private static object Description(int id, string code, string name, string faField) =>
        new { Id = id, Code = code, Name = name, FaField = faField, IsActive = true, CreatedAtUtc = At, UpdatedAtUtc = At };

    public static object[] DescriptionKinds() =>
    [
        Description(1, "DESC", "Dodatkowy opis", "DodatkowyOpis"),
        Description(2, "WZ", "Numer WZ", "WZ"),
        Description(3, "ORDER", "Numer zamówienia", "WarunkiTransakcji/Zamowienia"),
        Description(4, "CONTRACT", "Numer umowy", "WarunkiTransakcji/Umowy"),
        Description(5, "BATCH", "Numer partii towaru", "WarunkiTransakcji/NrPartiiTowaru"),
        Description(6, "INCOTERMS", "Warunki dostawy", "WarunkiTransakcji/WarunkiDostawy"),
        Description(7, "FOOTER", "Informacja w stopce", "Stopka/Informacje"),
        Description(8, "EXRATE", "Kurs umowny", "WarunkiTransakcji/KursUmowny"),
        Description(9, "CURRENCY", "Waluta umowna", "WarunkiTransakcji/WalutaUmowna"),
        Description(10, "TRANSPORT", "Informacje o transporcie", "WarunkiTransakcji/Transport"),
        Description(11, "NST", "Nowe środki transportu", "Adnotacje/NoweSrodkiTransportu"),
        Description(12, "CASH", "Metoda kasowa", "Adnotacje/P_16"),
        Description(13, "SELFBILL", "Samofakturowanie", "Adnotacje/P_17"),
        Description(14, "SPLITPAY", "Mechanizm podzielonej płatności", "Adnotacje/P_18A"),
        Description(15, "TRIANGULAR", "Procedura uproszczona – drugi podatnik", "Adnotacje/P_23"),
        Description(16, "NST_42_5", "Obowiązek z art. 42 ust. 5", "Adnotacje/NoweSrodkiTransportu/P_42_5"),
        Description(17, "EXEMPT_ACT", "Podstawa zwolnienia – przepis ustawy", "Adnotacje/Zwolnienie/P_19A"),
        Description(18, "EXEMPT_DIR", "Podstawa zwolnienia – przepis dyrektywy", "Adnotacje/Zwolnienie/P_19B"),
        Description(19, "EXEMPT_OTHER", "Podstawa zwolnienia – inna", "Adnotacje/Zwolnienie/P_19C"),
        Description(20, "FP", "Faktura do paragonu (art. 109 ust. 3d)", "FP"),
        Description(21, "TP", "Powiązania między nabywcą a dostawcą", "TP"),
        Description(22, "EXCISE_REFUND", "Zwrot akcyzy", "ZwrotAkcyzy"),
        Description(23, "INTERMEDIARY", "Podmiot pośredniczący", "WarunkiTransakcji/PodmiotPosredniczacy"),
        Description(24, "REGISTRY", "Numery w rejestrach", "Stopka/Rejestry"),
        Description(25, "SKONTO", "Skonto", "Platnosc/Skonto"),
        Description(26, "PAYLINK", "Link do płatności", "Platnosc/LinkDoPlatnosci"),
        Description(27, "IPKSEF", "Identyfikator płatności KSeF", "Platnosc/IPKSeF"),
    ];

    private static object Rate(int id, string code, decimal? rate, string name) =>
        new { Id = id, Code = code, Rate = rate, Name = name, IsActive = true, CreatedAtUtc = At, UpdatedAtUtc = At };

    // Stawkę 3% z arkusza usunięto (decyzja z 2026-11-28); 4% to ryczałt dla taksówek.
    public static object[] VatRates() =>
    [
        Rate(1, "23", 23m, "23%"),
        Rate(2, "22", 22m, "22%"),
        Rate(3, "8", 8m, "8%"),
        Rate(4, "7", 7m, "7%"),
        Rate(5, "5", 5m, "5%"),
        Rate(6, "4", 4m, "4% (ryczałt dla taksówek)"),
        Rate(7, "0", 0m, "0%"),
        Rate(8, "ZW", null, "Zwolniony"),
        Rate(9, "NP", null, "Nie podlega"),
        Rate(10, "OO", null, "Odwrotne obciążenie"),
    ];

    private static object Category(int id, string code, string name, bool requiresVatEu = false) =>
        new { Id = id, Code = code, Name = name, RequiresVatEu = requiresVatEu, IsActive = true, CreatedAtUtc = At, UpdatedAtUtc = At };

    public static object[] VatCategories() =>
    [
        Category(1, "KR", "Transakcja krajowa"),
        Category(2, "WDT", "Wewnątrzwspólnotowa dostawa towarów", true),
        Category(3, "WNT", "Wewnątrzwspólnotowe nabycie towarów"),
        Category(4, "EX", "Eksport towarów"),
        Category(5, "IM", "Import towarów"),
        Category(6, "EU_SERV", "Świadczenie usług – art. 100 ust. 1 pkt 4", true),
        Category(7, "IM_SERV", "Import usług"),
        Category(8, "OUTSIDE", "Dostawa lub świadczenie usług poza terytorium kraju – pozostałe"),
        Category(9, "OSS", "Procedura unijna OSS"),
        Category(10, "TAXI", "Ryczałt dla taksówek osobowych"),
        Category(11, "RC", "Krajowe odwrotne obciążenie"),
        Category(12, "MARGIN_TOUR", "Procedura marży – usługi turystyki"),
        Category(13, "MARGIN_USED", "Procedura marży – towary używane"),
        Category(14, "MARGIN_ART", "Procedura marży – dzieła sztuki"),
        Category(15, "MARGIN_ANTIQ", "Procedura marży – przedmioty kolekcjonerskie i antyki"),
    ];

    private static object Map(int id, int category, int? rate, string net, string? vat, string? vatPln, string? lineCode, string? annotation = null) =>
        new
        {
            Id = id,
            VatCategoryId = category,
            VatRateId = rate,
            SchemaVersion = "FA(3)",
            NetField = net,
            VatField = vat,
            VatPlnField = vatPln,
            LineRateCode = lineCode,
            AnnotationField = annotation,
            CreatedAtUtc = At,
            UpdatedAtUtc = At
        };

    // Kategorie: 1 KR, 2 WDT, 4 EX, 6 EU_SERV, 8 OUTSIDE, 9 OSS, 10 TAXI, 11 RC, 12–15 marża.
    // Stawki: 1 23, 2 22, 3 8, 4 7, 5 5, 6 4, 7 0, 8 ZW, 9 NP, 10 OO.
    public static object[] VatFaMappings() =>
    [
        Map(1, 1, 1, "P_13_1", "P_14_1", "P_14_1W", "23"),
        Map(2, 1, 2, "P_13_1", "P_14_1", "P_14_1W", "22"),
        Map(3, 1, 3, "P_13_2", "P_14_2", "P_14_2W", "8"),
        Map(4, 1, 4, "P_13_2", "P_14_2", "P_14_2W", "7"),
        Map(5, 1, 5, "P_13_3", "P_14_3", "P_14_3W", "5"),
        Map(6, 1, 7, "P_13_6_1", null, null, "0 KR"),
        Map(7, 2, 7, "P_13_6_2", null, null, "0 WDT"),
        Map(8, 4, 7, "P_13_6_3", null, null, "0 EX"),
        Map(9, 1, 8, "P_13_7", null, null, "zw", "P_19"),
        Map(10, 8, 9, "P_13_8", null, null, "np I"),
        Map(11, 6, 9, "P_13_9", null, null, "np II", "P_18"),
        Map(12, 11, 10, "P_13_10", null, null, "oo", "P_18"),
        Map(13, 10, 6, "P_13_4", "P_14_4", "P_14_4W", "4"),
        Map(14, 9, null, "P_13_5", "P_14_5", null, null),
        Map(15, 12, null, "P_13_11", null, null, null, "P_PMarzy_2"),
        Map(16, 13, null, "P_13_11", null, null, null, "P_PMarzy_3_1"),
        Map(17, 14, null, "P_13_11", null, null, null, "P_PMarzy_3_2"),
        Map(18, 15, null, "P_13_11", null, null, null, "P_PMarzy_3_3"),
    ];

    private static object Register(int id, string code, string name, string kind, decimal? deduction) =>
        new
        {
            Id = id,
            Code = code,
            Name = name,
            Kind = kind,
            DeductionPercent = deduction,
            FixedAssets = false,
            ApplyProportion = false,
            ReduceNetAmount = true,
            MarginPurchases = false,
            IsActive = true,
            CreatedAtUtc = At,
            UpdatedAtUtc = At
        };

    // ADR-069 §4: cztery rejestry startowe (decyzja właściciela 2026-12-08).
    public static object[] VatRegisters() =>
    [
        Register(1, "SPRZEDAZ", "Sprzedaż", "Sale", null),
        Register(2, "ZAKUP", "Zakup", "Purchase", 100m),
        Register(3, "SAMOCHOD", "Samochód", "Purchase", 50m),
        Register(4, "BEZ_ODLICZENIA", "Bez prawa do odliczenia", "Purchase", 0m),
    ];

    private const string Regulation = " rozporządzenia w sprawie szczegółowego zakresu danych zawartych w deklaracjach podatkowych i w ewidencji w zakresie podatku od towarów i usług";

    public static object[] GtuCodes() =>
    [
        Coded(1, "GTU_01", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. a" + Regulation),
        Coded(2, "GTU_02", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. b" + Regulation),
        Coded(3, "GTU_03", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. c" + Regulation),
        Coded(4, "GTU_04", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. d" + Regulation),
        Coded(5, "GTU_05", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. e" + Regulation),
        Coded(6, "GTU_06", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. f" + Regulation),
        Coded(7, "GTU_07", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. g" + Regulation),
        Coded(8, "GTU_08", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. h" + Regulation),
        Coded(9, "GTU_09", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. i" + Regulation),
        Coded(10, "GTU_10", "Dostawa towarów, o których mowa w § 10 ust. 3 pkt 1 lit. j" + Regulation),
        Coded(11, "GTU_11", "Świadczenie usług, o których mowa w § 10 ust. 3 pkt 2 lit. a" + Regulation),
        Coded(12, "GTU_12", "Świadczenie usług, o których mowa w § 10 ust. 3 pkt 2 lit. b" + Regulation),
        Coded(13, "GTU_13", "Świadczenie usług, o których mowa w § 10 ust. 3 pkt 2 lit. c" + Regulation),
    ];

    public static object[] ProcedureCodes() =>
    [
        Coded(1, "WSTO_EE", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 2a" + Regulation),
        Coded(2, "IED", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 2b" + Regulation),
        Coded(3, "TT_D", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 5" + Regulation),
        Coded(4, "I_42", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 8" + Regulation),
        Coded(5, "I_63", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 9" + Regulation),
        Coded(6, "B_SPV", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 10" + Regulation),
        Coded(7, "B_SPV_DOSTAWA", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 11" + Regulation),
        Coded(8, "B_MPV_PROWIZJA", "Oznaczenie dotyczące procedury, o której mowa w § 10 ust. 4 pkt 12" + Regulation),
    ];
}
