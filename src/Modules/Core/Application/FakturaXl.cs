using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-053: odczyt odpowiedzi API FakturaXL (XML) i reguły zamiany dokumentu na dokument Vatowca.
// Nazwy elementów według dokumentacji producenta „API w programie do faktur online — FakturaXL”.

// Rachunek z <nr_konta_bankowego>: numer w pierwszym wierszu, w kolejnych FakturaXL dopisuje nazwę banku i walutę
// (np. „08…14\nING Bank Śląski\nPLN”).
public sealed record FxlParty(string? Name, string? TaxId, int IdKind, string? Street, string? PostalCode, string? City, string? Country, long? ClientId,
    string? BankAccount = null, string? BankName = null, string? BankCurrency = null)
{
    public bool IsEmpty => Name is null && TaxId is null;
}

public sealed record FxlLine(int Index, string? Name, string? Code, string? Pkwiu, int? Gtu, decimal? Discount, decimal? Quantity, string? Unit,
    decimal? UnitNet, decimal? UnitGross, string? Rate, decimal? Net, decimal? Gross, bool BeforeCorrection = false);

public sealed record FxlDocument(long? Id, int Type, bool IsCost, string? Number, DateOnly? IssueDate, DateOnly? SaleDate, DateOnly? ReceivedDate,
    DateOnly? DueDate, DateOnly? PaidDate, decimal? PaidAmount, string? Currency, decimal? Rate, string? RateTable, DateOnly? RateDate,
    string? PaymentForm, string? IssuePlace, string? Notes, decimal? Net, decimal? Vat, decimal? Gross, FxlParty Seller, FxlParty Buyer,
    IReadOnlyList<FxlLine> Lines, long? CorrectedId, string? CorrectedNumber, string? CorrectionReason, string? KsefNumber, DateTimeOffset? KsefAssignedAt,
    string? Remark = null);

public sealed record FxlListItem(long Id, string? Number, int Type, bool IsCost, DateOnly? IssueDate, DateOnly? ReceivedDate, decimal? Gross, string? Currency);

public sealed record FxlListPage(IReadOnlyList<FxlListItem> Items, int Pages);

public sealed record FxlKsefItem(long Id, string? KsefNumber, string? Number, string? Kind, string? SellerName, string? SellerTaxId, DateOnly? IssueDate,
    decimal? Net, decimal? Vat, decimal? Gross, string? Currency);

public static class FakturaXlXml
{
    // Wynik operacji w <kod>; brak kodu w poprawnym odczycie listy.
    public static int? Code(XDocument xml) => Int(Value(xml.Root, "kod"));

    public static XDocument Load(string xml)
    {
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 50_000_000 });
        return XDocument.Load(reader);
    }

    public static FxlDocument Document(XDocument xml, long? id)
    {
        var d = xml.Root!;
        // Korekta ma pozycje w <faktura_pozycje_bylo> (stan przed korektą) i <faktura_pozycje_powinno_byc> (stan po), pary
        // w tej samej kolejności (dokumentacja FakturaXL) — numer pozycji wspólny dla pary, jak NrWierszaFa w FA(3).
        IEnumerable<FxlLine> Block(string name, bool before, int first) => d.Elements(name).Where(x => x.Element("opis") is null || x.Element("nazwa") is not null)
            .Select((x, i) => new FxlLine(first + i, Value(x, "nazwa"), Value(x, "kod_produktu"), Value(x, "pkwiu"), Int(Value(x, "symbol_gtu")) is { } g and > 0 ? g : null,
                Dec(Value(x, "rabat")), Dec(Value(x, "ilosc")), Value(x, "jm"), Dec(Value(x, "netto")), Dec(Value(x, "brutto")), Value(x, "vat"),
                Dec(Value(x, "wartosc_netto")), Dec(Value(x, "wartosc_brutto")), before));
        var regular = Block("faktura_pozycje", false, 1).ToList();
        var lines = regular.Concat(Block("faktura_pozycje_bylo", true, regular.Count + 1)).Concat(Block("faktura_pozycje_powinno_byc", false, regular.Count + 1))
            .OrderBy(x => x.Index).ThenBy(x => !x.BeforeCorrection).ToList();
        var (ksefAt, remark) = Assignment(Value(d.Element("ksef"), "data_nadania_numeru"));
        return new FxlDocument(id ?? Long(Value(d, "dokument_id")) ?? Long(Value(d, "id")), Int(Value(d, "typ_faktury")) ?? 0, Value(d, "rodzaj_faktury_koszty") == "2",
            Value(d, "numer_faktury"), Date(Value(d, "data_wystawienia")), Date(Value(d, "data_sprzedazy")), Date(Value(d, "data_wplywu")),
            Date(Value(d, "termin_platnosci_data")), Date(Value(d, "data_oplacenia")), Dec(Value(d, "kwota_oplacona")), Value(d, "waluta")?.ToUpperInvariant(),
            Dec(Value(d, "kurs")), Value(d, "nr_tabeli_nbp"), Date(Value(d, "data_kursu")), Value(d, "rodzaj_platnosci"), Value(d, "miejsce_wystawienia"),
            Value(d, "uwagi"), Dec(Value(d, "wartosc_netto")), Dec(Value(d, "wartosc_vat")), Dec(Value(d, "wartosc_brutto")),
            Party(d.Element("sprzedawca")), Party(d.Element("nabywca")), lines, Long(Value(d, "id_faktury_korygowanej")),
            Value(d, "numer_faktury_korygowanej"), Value(d, "przyczyna_korekty"), Value(d.Element("ksef"), "numer_ksef"),
            ksefAt, remark);
    }

    // Data nadania numeru KSeF. Znacznik z Z albo przesunięciem — tak, jak podano. FakturaXL podaje ją bez strefy
    // (np. „2026-11-04 15:03:44”) — decyzja właściciela 2026-12-13: to czas polski (data zgodna z datą w numerze KSeF
    // we wszystkich sprawdzonych dokumentach). Godzina podwójna albo nieistniejąca przy zmianie czasu i tekst nieczytelny
    // nie zatrzymują pobierania: dokument zapisuje się bez tej daty, z uwagą do uzupełnienia (nie zgadujemy chwili).
    private static (DateTimeOffset? At, string? Remark) Assignment(string? value)
    {
        if (value is null) return (null, null);
        if (KsefSync.TryTimestamp(value, out var time)) return (time, null);
        if (DateTime.TryParseExact(value, ["yyyy-MM-dd HH:mm:ss.FFFFFFF", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF", "yyyy-MM-dd HH:mm", "yyyy-MM-dd'T'HH:mm"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var local))
            return PolishTime.IsAmbiguous(local)
                ? (null, $"Data nadania numeru KSeF „{value}” wypada w godzinie zmiany czasu i nie jest jednoznaczna — nie zapisano jej; uzupełnij w dokumencie.")
                : (PolishTime.FromLocal(local), null);
        return (null, $"Nieczytelna data nadania numeru KSeF „{value}” — nie zapisano jej; uzupełnij w dokumencie.");
    }

    public static FxlListPage List(XDocument xml)
    {
        var items = xml.Root!.Elements("dokument").Select(x => Long(Value(x, "id")) is { } id
            ? new FxlListItem(id, Value(x, "numer_faktury"), Int(Value(x, "typ_faktury")) ?? 0, Value(x, "rodzaj_faktury_koszty") == "2",
                Date(Value(x, "data_wystawienia")), Date(Value(x, "data_wplywu")), Dec(Value(x, "wartosc_brutto")), Value(x, "waluta_str"))
            : null).OfType<FxlListItem>().ToList();
        return new(items, Int(Value(xml.Root!.Element("paginacja"), "wszystkie_strony")) ?? 1);
    }

    public static (IReadOnlyList<FxlKsefItem> Items, int Pages) KsefList(XDocument xml) =>
        ([.. xml.Root!.Elements("dokument").Select(x => Long(Value(x, "id")) is { } id
            ? new FxlKsefItem(id, Value(x, "numer_ksef"), Value(x, "numer_faktury"), Value(x, "rodzaj_faktury"), Value(x, "sprzedawca_nazwa"),
                Value(x, "sprzedawca_nip"), Date(Value(x, "data_wystawienia")), Dec(Value(x, "wartosc_netto")), Dec(Value(x, "wartosc_vat")),
                Dec(Value(x, "wartosc_brutto")), Value(x, "waluta_str"))
            : null).OfType<FxlKsefItem>()], Int(Value(xml.Root!.Element("paginacja"), "wszystkie_strony")) ?? 1);

    private static FxlParty Party(XElement? x)
    {
        if (x is null) return new(null, null, 0, null, null, null, null, null);
        var account = (x.Element("nr_konta_bankowego")?.Value ?? "").Split('\n').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
        string? currency = account.Skip(1).FirstOrDefault(s => s.Length == 3 && s.All(char.IsAsciiLetterUpper));
        return new(Value(x, "nazwa"), Value(x, "nip"), Int(Value(x, "rodzaj_identyfikatora")) ?? 0, Value(x, "ulica_i_numer"), Value(x, "kod_pocztowy"),
            Value(x, "miejscowosc"), (Value(x, "kraj_id") ?? Value(x, "kraj"))?.ToUpperInvariant(), Long(Value(x, "klient_id")),
            account.FirstOrDefault(), account.Skip(1).FirstOrDefault(s => s != currency), currency);
    }

    private static string? Value(XElement? parent, string name) => parent?.Element(name)?.Value.Trim() is { Length: > 0 } v ? v : null;
    private static int? Int(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static long? Long(string? text) => long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static decimal? Dec(string? text) => decimal.TryParse(text?.Replace(',', '.'), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static DateOnly? Date(string? text) => text is { Length: >= 10 } && DateOnly.TryParseExact(text[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var v) && v.Year > 1900 ? v : null;
}

// Reguły zamiany (ADR-053 pkt 4 i 5).
public static class FakturaXlMapping
{
    public const int Receipt = 14, ReceiptCorrection = 36;
    // Decyzja 4: typy pobierane; paragony tylko na żądanie użytkownika.
    private static readonly HashSet<int> Accounting = [0, 2, 3, 4, 5, 6, 8, 11, 12, 15, 16, 17, 19, 21, 22, 23, 24, 25, 26, 27, 28, 29];

    public static bool IsWanted(int type, bool includeReceipts) => Accounting.Contains(type) || includeReceipts && type is Receipt or ReceiptCorrection;

    public static bool IsCorrection(FxlDocument doc) =>
        doc.Type is 4 or ReceiptCorrection || doc.CorrectedId is not null || doc.CorrectedNumber is not null || doc.Lines.Any(x => x.BeforeCorrection);

    public static string KindSymbol(FxlDocument doc) => (doc.Type, doc.IsCost) switch
    {
        (4, false) => "FKS",
        (4, true) => "FKZ",
        (11, false) => "FZS",
        (11, true) => "FZZ",
        (3, false) => "FRS",
        (3, true) => "FRZ",
        (16, _) => "FRR",
        (21, _) => "DW",
        (6, false) => "RS",
        (6, true) => "RZ",
        (8 or 17 or 19 or 15, false) => "NKO",
        (8 or 17 or 19 or 15, true) => "NKR",
        (Receipt or ReceiptCorrection, _) => "RF",
        (27, true) => "SAD",
        (_, false) => "FS",
        (_, true) => "FZ"
    };

    // Kontrahent: sekcja, której NIP nie jest NIP-em firmy. FakturaXL zapisuje kontrahenta w <nabywca>
    // także w kosztach (przykład faktury VAT RR w dokumentacji), więc bez NIP firmy — <nabywca>.
    public static FxlParty Counterparty(FxlDocument doc, string? companyNip)
    {
        string? Digits(string? s) => s is null ? null : new string(s.Where(char.IsAsciiDigit).ToArray()) is { Length: > 0 } d ? d : null;
        var own = Digits(companyNip);
        if (own is not null && Digits(doc.Buyer.TaxId) == own && !doc.Seller.IsEmpty) return doc.Seller;
        return doc.Buyer;
    }

    // Rachunek do zapłaty — rachunek sprzedawcy: w kosztach kontrahenta, w przychodach firmy (druga sekcja).
    public static FxlParty PaymentParty(FxlDocument doc, string? companyNip)
    {
        var counterparty = Counterparty(doc, companyNip);
        return doc.IsCost ? counterparty : ReferenceEquals(counterparty, doc.Buyer) ? doc.Seller : doc.Buyer;
    }

    // Klucz kontrahenta jak w ADR-051: rodzaj identyfikatora 0 NIP, 1 VAT UE, 2 inny numer podatkowy.
    public static (string Country, string? TaxId, string? VatEuId)? Contractor(FxlParty party)
    {
        var raw = new string((party.TaxId ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '.')).ToArray()).ToUpperInvariant();
        if (raw.Length == 0) return null;
        var country = party.Country is { Length: 2 } c ? c : "PL";
        if (party.IdKind == 1 || (raw.Length > 2 && char.IsAsciiLetter(raw[0]) && char.IsAsciiLetter(raw[1]) && TaxSchemeSeed.VatEuPrefixes.Contains(raw[..2]) && raw[..2] != "PL" && country != "PL"))
        {
            var prefix = raw.Length > 2 && TaxSchemeSeed.VatEuPrefixes.Contains(raw[..2]) ? raw[..2] : country == "GR" ? "EL" : country;
            return (prefix == "EL" ? "GR" : prefix, null, raw.StartsWith(prefix, StringComparison.Ordinal) ? raw : prefix + raw);
        }
        if (party.IdKind == 2 || country != "PL") return (country, raw, null);
        return ("PL", raw.StartsWith("PL", StringComparison.Ordinal) ? raw[2..] : raw, null);
    }

    // Stawka pozycji: liczba albo zw/np/oo (pierwszy wyraz, np. „0 WDT”, „np I”).
    public static string? RateCode(string? rate) => rate?.Trim().Split(' ')[0].ToUpperInvariant() switch
    {
        null or "" => null,
        var r => r
    };

    // Kategoria VAT dokumentu z typu FakturaXL.
    public static string Category(FxlDocument doc, string? rate) => doc.Type switch
    {
        22 => "WDT",
        23 => "EX",
        24 or 25 => "EU_SERV",
        26 => "WNT",
        27 => "IM",
        28 or 29 => "IM_SERV",
        12 => "RC",
        _ when rate == "OO" => "RC",
        _ when rate == "NP" => "OUTSIDE",
        _ => "KR"
    };

    // Stopka VAT z pozycji według stawek: netto i VAT (brutto − netto); kwoty w walucie dokumentu. Korekta — różnica
    // „powinno być” minus „było” (jak P_13 faktury korygującej w FA(3)); korekta do zera daje stopkę na minus.
    public static IReadOnlyList<(string Category, string? Rate, decimal Net, decimal Vat)> Summary(FxlDocument doc) =>
        [.. doc.Lines.Where(x => x.Net is not null || x.Gross is not null).GroupBy(x => RateCode(x.Rate))
            .Select(g => (Category(doc, g.Key), g.Key, g.Sum(x => Sign(x) * (x.Net ?? 0m)), g.Sum(x => Sign(x) * ((x.Gross ?? x.Net ?? 0m) - (x.Net ?? 0m)))))
            .Where(x => x.Item3 != 0 || x.Item4 != 0)];

    private static decimal Sign(FxlLine line) => line.BeforeCorrection ? -1m : 1m;

    public static string Normalize(string? number) => (number ?? "").Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
}
