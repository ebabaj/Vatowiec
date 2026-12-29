using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// ADR-055: odczyt faktury ustrukturyzowanej FA(3) z KSeF (oficjalny schemat MF
// http://crd.gov.pl/wzor/2025/06/25/13775/schemat.xsd) na potrzeby „Dodaj do dokumentów”.
// Elementy czytamy po nazwie lokalnej w przestrzeni nazw dokumentu (FA(2) ma te same nazwy pól).
public sealed record KsefFaLine(int Index, string? Name, string? Code, string? Gtin, string? Pkwiu, string? Cn, string? Pkob, string? Unit,
    decimal? Quantity, decimal? UnitNet, decimal? UnitGross, decimal? Discount, decimal? Net, decimal? Gross, decimal? Vat, string? Rate,
    decimal? OssRate, bool Annex15, decimal? Excise, string? Gtu, DateOnly? Date, string? Uid, bool BeforeCorrection, decimal? ExchangeRate = null);

// Termin płatności: data albo opis („14 dni od otrzymania faktury”) — każda rata osobno.
public sealed record KsefFaDue(DateOnly? Date, int? Count = null, string? Unit = null, string? Event = null);
// Forma płatności: kod 1–7 (FormaPlatnosci) albo inna forma (PlatnoscInna) z opisem wystawcy (OpisPlatnosci).
public sealed record KsefFaPaymentForm(string? Code, string? Description = null);
public sealed record KsefFaPartialPayment(DateOnly? Date, decimal? Amount, KsefFaPaymentForm? Form);
// Faktura zaliczkowa rozliczana fakturą końcową (FakturaZaliczkowa): numer KSeF albo — wystawiona poza KSeF — sam numer. Daty i kwoty FA(3) nie podaje.
public sealed record KsefFaAdvance(string? Number, string? KsefNumber);
public sealed record KsefFaCorrected(string? Number, string? KsefNumber, DateOnly? IssueDate);
// Dane wspólne korekty: przyczyna, typ skutku w ewidencji VAT (TypKorekty 1–3), okres, poprawny numer i kwota przed korektą.
public sealed record KsefFaCorrection(IReadOnlyList<KsefFaCorrected> Invoices, string? Reason = null, byte? Effect = null, string? Period = null,
    string? NumberFixed = null, decimal? TotalBefore = null, decimal? RateBefore = null);

public sealed record KsefFaInvoice(string Kind, string? Number, DateOnly? IssueDate, string? IssuePlace, DateOnly? SaleDate,
    DateOnly? PeriodFrom, DateOnly? PeriodTo, string? Currency, decimal? Total, FxlParty Seller, FxlParty Buyer,
    IReadOnlyList<KsefFaLine> Lines, IReadOnlyDictionary<string, decimal> Amounts, IReadOnlySet<string> Annotations,
    IReadOnlyList<KsefFaDue> Due, IReadOnlyList<KsefFaPartialPayment> PartialPayments, KsefFaPaymentForm? PaymentForm, bool Paid, DateOnly? PaidDate, string? BankAccount,
    KsefFaCorrection Correction, decimal? AdvanceRate,
    IReadOnlyList<(string Key, string Value)> Descriptions, string? Footer)
{
    public IReadOnlyList<KsefFaAdvance> Advances { get; init; } = [];
}

public static class KsefFa
{
    public static readonly string[] Kinds = ["VAT", "KOR", "ZAL", "ROZ", "UPR", "KOR_ZAL", "KOR_ROZ"];

    // Rodzaj faktury FA(3) → symbol rodzaju dokumentu Vatowca (słownik doc.DocumentKinds).
    public static string KindSymbol(string kind, bool cost) => (kind, cost) switch
    {
        ("KOR", false) => "FKS",
        ("KOR", true) => "FKZ",
        ("ZAL", false) => "FZS",
        ("ZAL", true) => "FZZ",
        ("KOR_ZAL", false) => "FKZS",
        ("KOR_ZAL", true) => "FKZZ",
        ("ROZ", false) => "FRS",
        ("ROZ", true) => "FRZ",
        ("KOR_ROZ", false) => "FKRS",
        ("KOR_ROZ", true) => "FKRZ",
        ("UPR", false) => "FUS",
        ("UPR", true) => "FUZ",
        (_, false) => "FS",
        _ => "FZ"
    };

    public static KsefFaInvoice Parse(byte[] content)
    {
        XDocument document;
        using (var stream = new MemoryStream(content))
        using (var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }))
            document = XDocument.Load(reader);
        var root = document.Root ?? throw new XmlException("Pusta faktura.");
        if (root.Name.LocalName != "Faktura") throw new XmlException("To nie jest faktura FA.");
        var ns = root.Name.Namespace;
        XElement? E(XElement? parent, string name) => parent?.Element(ns + name);
        string? T(XElement? parent, string name) => E(parent, name)?.Value.Trim() is { Length: > 0 } v ? v : null;
        decimal? D(XElement? parent, string name) => decimal.TryParse(T(parent, name), NumberStyles.Number, CultureInfo.InvariantCulture, out var d) ? d : null;
        DateOnly? Date(XElement? parent, string name) => DateOnly.TryParseExact(T(parent, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

        var fa = E(root, "Fa") ?? throw new XmlException("Faktura nie ma sekcji Fa.");
        var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var element in fa.Elements().Where(x => Regex.IsMatch(x.Name.LocalName, "^P_1[345](_[0-9A-Z]+)*W?$")))
            if (decimal.TryParse(element.Value.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var value)) amounts[element.Name.LocalName] = value;
        var annotations = E(fa, "Adnotacje")?.Descendants().Where(x => !x.HasElements && x.Value.Trim() == "1").Select(x => x.Name.LocalName).ToHashSet(StringComparer.Ordinal)
            ?? [];
        var lines = fa.Elements(ns + "FaWiersz").Select((x, i) => new KsefFaLine(
            int.TryParse(T(x, "NrWierszaFa"), out var nr) ? nr : i + 1, T(x, "P_7"), T(x, "Indeks"), T(x, "GTIN"), T(x, "PKWiU"), T(x, "CN"), T(x, "PKOB"),
            T(x, "P_8A"), D(x, "P_8B"), D(x, "P_9A"), D(x, "P_9B"), D(x, "P_10"), D(x, "P_11"), D(x, "P_11A"), D(x, "P_11Vat"), T(x, "P_12"),
            D(x, "P_12_XII"), T(x, "P_12_Zal_15") == "1", D(x, "KwotaAkcyzy"), T(x, "GTU"), Date(x, "P_6A"), T(x, "UU_ID"), T(x, "StanPrzed") == "1", D(x, "KursWaluty"))).ToList();
        var payment = E(fa, "Platnosc");
        var correction = new KsefFaCorrection([.. fa.Elements(ns + "DaneFaKorygowanej").Select(x => new KsefFaCorrected(T(x, "NrFaKorygowanej"), T(x, "NrKSeFFaKorygowanej"), Date(x, "DataWystFaKorygowanej")))],
            T(fa, "PrzyczynaKorekty"), byte.TryParse(T(fa, "TypKorekty"), out var effect) && effect is >= 1 and <= 3 ? effect : null, T(fa, "OkresFaKorygowanej"), T(fa, "NrFaKorygowany"),
            D(fa, "P_15ZK"), D(fa, "KursWalutyZK"));
        KsefFaDue Due(XElement x) => new(Date(x, "Termin"), int.TryParse(T(E(x, "TerminOpis"), "Ilosc"), NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : null,
            T(E(x, "TerminOpis"), "Jednostka"), T(E(x, "TerminOpis"), "ZdarzeniePoczatkowe"));
        KsefFaPaymentForm? Form(XElement? x) => T(x, "FormaPlatnosci") is { } code ? new(code)
            : T(x, "PlatnoscInna") == "1" || T(x, "OpisPlatnosci") is not null ? new(null, T(x, "OpisPlatnosci")) : null;
        var descriptions = fa.Elements(ns + "DodatkowyOpis").Select(x => (Key: T(x, "Klucz") ?? "", Value: T(x, "Wartosc") ?? ""))
            .Where(x => x.Key.Length > 0 || x.Value.Length > 0).ToList();
        var footer = string.Join(Environment.NewLine, E(root, "Stopka")?.Elements(ns + "Informacje").Select(x => T(x, "StopkaFaktury")).OfType<string>() ?? []);
        return new KsefFaInvoice(
            T(fa, "RodzajFaktury") ?? "VAT", T(fa, "P_2"), Date(fa, "P_1"), T(fa, "P_1M"),
            Date(fa, "P_6") ?? Date(E(fa, "OkresFa"), "P_6_Do"), Date(E(fa, "OkresFa"), "P_6_Od"), Date(E(fa, "OkresFa"), "P_6_Do"),
            T(fa, "KodWaluty"), D(fa, "P_15"), Party(E(root, "Podmiot1"), ns), Party(E(root, "Podmiot2"), ns), lines, amounts, annotations,
            [.. (payment?.Elements(ns + "TerminPlatnosci") ?? []).Select(Due).Where(x => x != new KsefFaDue(null))],
            [.. (payment?.Elements(ns + "ZaplataCzesciowa") ?? []).Select(x => new KsefFaPartialPayment(Date(x, "DataZaplatyCzesciowej"), D(x, "KwotaZaplatyCzesciowej"), Form(x)))],
            Form(payment), T(payment, "Zaplacono") == "1", Date(payment, "DataZaplaty"),
            T(E(payment, "RachunekBankowy"), "NrRB"),
            correction, D(fa, "KursWalutyZ"),
            descriptions, footer.Length > 0 ? footer : null)
        {
            Advances = [.. fa.Elements(ns + "FakturaZaliczkowa").Select(x => new KsefFaAdvance(T(x, "NrFaZaliczkowej"), T(x, "NrKSeFFaZaliczkowej")))
                .Where(x => (x.Number ?? x.KsefNumber) is not null).Distinct()]
        };
    }

    // Podmiot1/Podmiot2: NIP (rodzaj 0), VAT UE (KodUE + NrVatUE, rodzaj 1), inny numer (KodKraju + NrID, rodzaj 2), BrakID.
    // Adres FA(3) to dwie linie tekstu: AdresL1 — ulica, AdresL2 — zwykle „kod miejscowość”.
    private static FxlParty Party(XElement? party, XNamespace ns)
    {
        var id = party?.Element(ns + "DaneIdentyfikacyjne");
        string? T(XElement? e, string name) => e?.Element(ns + name)?.Value.Trim() is { Length: > 0 } v ? v : null;
        var address = party?.Element(ns + "Adres");
        var country = T(address, "KodKraju");
        var (kind, taxId) = T(id, "NIP") is { } nip ? (0, nip)
            : T(id, "NrVatUE") is { } vat ? (1, (T(id, "KodUE") ?? "") + vat)
            : T(id, "NrID") is { } other ? (2, other) : (0, (string?)null);
        if (kind == 2) country = T(id, "KodKraju") ?? country;
        var line2 = T(address, "AdresL2");
        string? postal = null, city = line2;
        if (line2 is not null && Regex.Match(line2, @"^(\d{2}-\d{3})\s+(.+)$") is { Success: true } m) { postal = m.Groups[1].Value; city = m.Groups[2].Value; }
        return new FxlParty(T(id, "Nazwa"), taxId, kind, T(address, "AdresL1"), postal, city, country, null);
    }
}
