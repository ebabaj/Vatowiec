using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// ADR-065: dane wejściowe budowy pliku FA(3) z tabel dokumentów (ADR-049 pkt 3.11). Strony mają już dane z historii
// kartoteki na właściwy dzień, powiązania — wartości uzupełnione z dokumentu powiązanego, kursy pozycji i zaliczek —
// przypisane do wiersza. Nic tu nie pochodzi z oryginału XML z KSeF.
public sealed record FaAddress(string? CountryCode, string? Street, string? BuildingNo, string? ApartmentNo, string? PostalCode, string? City);

public sealed record FaContractor(string? CountryCode, string? TaxId, string? VatEuId, string? KsefIdWew, string? Eori, string? Name,
    FaAddress? Address, FaAddress? Correspondence, string? Regon = null, string? Krs = null, string? Bdo = null);

// Element: część FA(3) ze słownika ról (Podmiot1, Podmiot2, Podmiot3, PodmiotUpowazniony, Podmiot1K, Podmiot2K).
public sealed record FaParty(string Role, string? Element, int? RoleCode, FaContractor Contractor, decimal? Share = null);

public sealed record FaVatMapping(int CategoryId, int? RateId, string? NetField, string? VatField, string? VatPlnField, string? LineRate, string? Annotation);

public sealed record FaLine(int? Number, string? Name = null, string? Unit = null, decimal? Quantity = null, decimal? UnitNet = null,
    decimal? UnitGross = null, int? CategoryId = null, int? RateId = null, decimal? Net = null, decimal? Vat = null, decimal? Gross = null,
    string? Uid = null, DateOnly? Date = null, string? Index = null, string? Gtin = null, string? Pkwiu = null, string? Cn = null, string? Pkob = null,
    decimal? Discount = null, decimal? OssRate = null, bool Annex15 = false, decimal? Excise = null, string? Gtu = null, string? Procedure = null,
    bool BeforeCorrection = false, decimal? ExchangeRate = null);

public sealed record FaVatSummary(int CategoryId, int? RateId, decimal? Net, decimal? Vat, decimal? VatPln);

// Field: pole FA(3) ze słownika rodzajów opisów (np. „Adnotacje/P_16”); puste — DodatkowyOpis.
public sealed record FaDescription(string? Field, string KindName, int? LineIndex = null, string? Key = null, string? Value = null, DateOnly? Date = null);

public sealed record FaPayment(string Kind, DateOnly? Date = null, decimal? Amount = null, string? MethodCode = null, int? TermCount = null,
    string? TermUnit = null, string? TermEvent = null, decimal? ExchangeRate = null);

public sealed record FaPaymentMethod(byte? Form, string Name);

public sealed record FaSettlement(string Kind, decimal? Amount, string? Reason);

public sealed record FaBankAccount(string Number, string? Bic, string? BankName, string? Name, bool Factor);

// Code: rodzaj powiązania (COR, ADV, ORD…). Lines/Total — dokument powiązany (zamówienie dla części Zamowienie).
public sealed record FaRelation(string Code, string? Number = null, DateOnly? IssueDate = null, string? KsefNumber = null, string? Reason = null,
    byte? Effect = null, string? Period = null, string? NumberFixed = null, decimal? TotalBefore = null, decimal? Total = null,
    IReadOnlyList<FaLine>? Lines = null);

public sealed record FaDocument(string KindSymbol, string? InvoiceKind, string? Currency, DateOnly? IssueDate, string? IssuePlace, string? Number,
    DateOnly? SaleDate, DateOnly? PeriodFrom, DateOnly? PeriodTo, decimal? Total, IReadOnlyList<FaLine> Lines, IReadOnlyList<FaVatSummary> VatSummaries,
    IReadOnlyList<FaParty> Parties, IReadOnlyList<FaRelation> Relations, IReadOnlyList<FaDescription> Descriptions,
    IReadOnlyList<FaBankAccount> BankAccounts, IReadOnlyList<FaPayment> Payments, IReadOnlyList<FaSettlement> Settlements,
    decimal? AdvanceRate = null, decimal? RateBeforeCorrection = null);

public sealed record FaDictionaries(IReadOnlyList<FaVatMapping> Mappings, IReadOnlySet<int> VatEuCategories,
    IReadOnlyDictionary<int, string> CategoryNames, IReadOnlyDictionary<int, string> RateNames,
    IReadOnlyDictionary<string, FaPaymentMethod> PaymentMethods);

// Xml — plik zgodny z oficjalnym schematem FA(3); Problems — dlaczego pliku nie da się zbudować.
public sealed record FaBuildResult(byte[]? Xml, IReadOnlyList<string> Problems);

// ADR-065: plik FA(3) wyłącznie z tabel dokumentów (mapa ADR-049 pkt 3.11), np. do wizualizacji PDF. Dane zapisujemy
// tak, jak są w tabelach — bez wyliczania kwot i bez poprawiania. Brak danych wymaganych przez wzór to lista problemów;
// na końcu plik sprawdza oficjalny XSD. Dokument, który przejdzie oba etapy, ma dane wystarczające do wysyłki do KSeF.
public static class KsefFaWriter
{
    public const string SystemInfo = "VATowiec";
    private static readonly XNamespace Ns = KsefFaSchema.Namespace;
    private static readonly Regex NipPattern = new(@"^[1-9]((\d[1-9])|([1-9]\d))\d{7}$", RegexOptions.CultureInvariant);

    // Kolejność pól stopki VAT w schemacie FA(3).
    private static readonly string[] AmountFields =
    [
        "P_13_1", "P_14_1", "P_14_1W", "P_13_2", "P_14_2", "P_14_2W", "P_13_3", "P_14_3", "P_14_3W", "P_13_4", "P_14_4", "P_14_4W",
        "P_13_5", "P_14_5", "P_13_6_1", "P_13_6_2", "P_13_6_3", "P_13_7", "P_13_8", "P_13_9", "P_13_10", "P_13_11"
    ];
    private static readonly string[] MarginFields = ["P_PMarzy_2", "P_PMarzy_3_1", "P_PMarzy_3_2", "P_PMarzy_3_3"];
    private static readonly string[] ExemptionFields = ["P_19A", "P_19B", "P_19C"];

    // Pola FA(3), które obsługują opisy dokumentu (ADR-049 pkt 3.8); inne — problem „nieznane pole”.
    private static readonly HashSet<string> DescriptionFields = new(StringComparer.Ordinal)
    {
        "DodatkowyOpis", "WZ", "FP", "TP", "ZwrotAkcyzy", "Adnotacje/P_16", "Adnotacje/P_17", "Adnotacje/P_18", "Adnotacje/P_18A",
        "Adnotacje/P_23", "Adnotacje/Zwolnienie/P_19A", "Adnotacje/Zwolnienie/P_19B", "Adnotacje/Zwolnienie/P_19C",
        "WarunkiTransakcji/Umowy", "WarunkiTransakcji/Zamowienia", "WarunkiTransakcji/NrPartiiTowaru", "WarunkiTransakcji/WarunkiDostawy",
        "WarunkiTransakcji/KursUmowny", "WarunkiTransakcji/WalutaUmowna", "WarunkiTransakcji/PodmiotPosredniczacy",
        "Stopka/Informacje", "Stopka/Rejestry", "Platnosc/Skonto", "Platnosc/LinkDoPlatnosci", "Platnosc/IPKSeF"
    };

    public static FaBuildResult Build(FaDocument document, FaDictionaries dictionaries, DateTimeOffset createdAt)
    {
        if (document.InvoiceKind is not { } kind || !KsefFa.Kinds.Contains(kind))
            return new(null, [$"Rodzaj dokumentu „{document.KindSymbol}” nie jest fakturą FA(3) (słownik rodzajów: pusty „Rodzaj faktury FA(3)”)."]);
        var problems = new List<string>();
        var xml = new Builder(document, dictionaries, kind, problems).Build(createdAt);
        if (problems.Count > 0) return new(null, [.. problems.Distinct()]);
        var schema = KsefFaSchema.Validate(xml);
        return schema.Count > 0 ? new(null, schema) : new(Bytes(xml), []);
    }

    public static byte[] Bytes(XDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = true }))
            document.Save(writer);
        return stream.ToArray();
    }

    private sealed class Builder(FaDocument d, FaDictionaries dict, string kind, List<string> problems)
    {
        private readonly HashSet<string> annotations = new(StringComparer.Ordinal);
        private bool vatEu;

        public XDocument Build(DateTimeOffset createdAt)
        {
            foreach (var field in new[] { "Platnosc/LinkDoPlatnosci", "Platnosc/IPKSeF", "WarunkiTransakcji/WarunkiDostawy" })
                if (Descriptions(field).Skip(1).Any()) problems.Add($"FA(3) — pole {field} może wystąpić tylko raz.");
            if (ExemptionFields.SelectMany(x => Descriptions("Adnotacje/Zwolnienie/" + x)).Skip(1).Any())
                problems.Add("FA(3) — wskaż jedną podstawę zwolnienia z VAT.");
            if (d.Relations.Count(x => x.Code == "ORD") > 1)
                problems.Add("FA(3) — kilka powiązań zamówienia. Wskaż jedno zamówienie.");
            if (d.Settlements.Where(x => x.Kind is "CHARGE_SUM" or "DEDUCTION_SUM" or "TO_PAY" or "TO_SETTLE")
                .GroupBy(x => x.Kind is "TO_PAY" or "TO_SETTLE" ? "TOTAL" : x.Kind).Any(x => x.Count() > 1))
                problems.Add("FA(3) — powtórzona suma rozliczenia albo równoczesne DoZaplaty i DoRozliczenia.");
            if (d.Payments.Where(x => x.Kind is "METHOD" or "DUE" || x.Kind == "PAID" && x.Amount is null)
                .Select(x => x.MethodCode).OfType<string>().Distinct().Skip(1).Any())
                problems.Add("FA(3) — różne formy płatności dla całego dokumentu.");
            // Najpierw przypisania VAT (stawki pozycji, stopka) — wyznaczają adnotacje i strony z numerem VAT UE.
            var lines = d.Lines.Select((x, i) => Line(x, i)).ToList();
            var amounts = Amounts();
            var parties = Parties();
            var fa = E("Fa",
                Text("KodWaluty", d.Currency, "Brak waluty dokumentu (KodWaluty)."),
                Date("P_1", d.IssueDate, "Brak daty wystawienia (P_1)."),
                Opt("P_1M", d.IssuePlace),
                Text("P_2", d.Number, "Brak numeru faktury (P_2)."),
                Descriptions("WZ").Select(x => Opt("WZ", x.Value)),
                d.PeriodFrom is { } from && d.PeriodTo is { } to ? E("OkresFa", E("P_6_Od", Day(from)), E("P_6_Do", Day(to)))
                    : d.SaleDate is { } sale ? E("P_6", Day(sale)) : null,
                amounts,
                d.Total is { } total ? E("P_15", Amount(total)) : Problem("Brak kwoty należności ogółem (P_15)."),
                d.AdvanceRate is { } advance ? E("KursWalutyZ", Quantity(advance)) : null,
                Annotations(),
                E("RodzajFaktury", kind),
                kind.StartsWith("KOR", StringComparison.Ordinal) ? Correction() : null,
                d.Payments.Where(x => x.Kind == "ADVANCE").Select(x => E("ZaliczkaCzesciowa",
                    Date("P_6Z", x.Date, "Zapłata zaliczki bez daty (P_6Z)."),
                    x.Amount is { } a ? E("P_15Z", Amount(a)) : Problem("Zapłata zaliczki bez kwoty (P_15Z)."),
                    x.ExchangeRate is { } r ? E("KursWalutyZW", Quantity(r)) : null)),
                Flag("FP") ? E("FP", "1") : null,
                Flag("TP") ? E("TP", "1") : null,
                AdditionalDescriptions(),
                d.Relations.Where(x => x.Code == "ADV").Select(x => E("FakturaZaliczkowa", x.KsefNumber is { Length: > 0 } ksef
                    ? (object)E("NrKSeFFaZaliczkowej", ksef)
                    : new object?[] { E("NrKSeFZN", "1"), Text("NrFaZaliczkowej", x.Number, "Faktura zaliczkowa bez numeru (powiązanie „Rozliczenie zaliczki”).") })),
                Flag("ZwrotAkcyzy") ? E("ZwrotAkcyzy", "1") : null,
                lines,
                Settlement(),
                Payment(),
                Terms(),
                kind is "ZAL" or "KOR_ZAL" ? Order() : null);
            var root = E("Faktura",
                E("Naglowek",
                    new XElement(Ns + "KodFormularza", new XAttribute("kodSystemowy", "FA (3)"), new XAttribute("wersjaSchemy", "1-0E"), "FA"),
                    E("WariantFormularza", "3"),
                    E("DataWytworzeniaFa", createdAt.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)),
                    E("SystemInfo", SystemInfo)),
                parties, fa, Footer());
            return new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
        }

        // ---- Strony (ADR-049 pkt 3.6) ----

        private IEnumerable<FaParty> Of(string element) => d.Parties.Where(x => x.Element == element);

        private FaParty? One(string element, string label)
        {
            var list = Of(element).ToList();
            if (list.Count > 1) problems.Add($"Dokument ma kilka stron w roli „{label}” — FA(3) przyjmuje jedną.");
            return list.FirstOrDefault();
        }

        private object?[] Parties()
        {
            var seller = One("Podmiot1", "sprzedawca");
            var buyer = One("Podmiot2", "nabywca");
            var authorized = One("PodmiotUpowazniony", "podmiot upoważniony");
            var third = Of("Podmiot3").ToList();
            if (third.Count > 100) problems.Add("FA(3) przyjmuje najwyżej 100 podmiotów trzecich.");
            return
            [
                seller is null ? Problem("Brak sprzedawcy (strona dokumentu w roli „Sprzedawca”).") : E("Podmiot1",
                    vatEu ? Prefix(seller.Contractor) : null,
                    Opt("NrEORI", seller.Contractor.Eori),
                    E("DaneIdentyfikacyjne", Nip(seller.Contractor, "sprzedawcy"), Name(seller.Contractor, "sprzedawcy")),
                    Address("Adres", seller.Contractor.Address, seller.Contractor) ?? Problem("Brak adresu sprzedawcy (adres rejestrowy w kartotece na dzień wystawienia)."),
                    Address("AdresKoresp", seller.Contractor.Correspondence, seller.Contractor)),
                buyer is null ? Problem("Brak nabywcy (strona dokumentu w roli „Nabywca”).") : E("Podmiot2",
                    Opt("NrEORI", buyer.Contractor.Eori),
                    E("DaneIdentyfikacyjne", Identity(buyer.Contractor, idWew: false, preferVatEu: vatEu), Opt("Nazwa", buyer.Contractor.Name)),
                    Address("Adres", buyer.Contractor.Address, buyer.Contractor),
                    Address("AdresKoresp", buyer.Contractor.Correspondence, buyer.Contractor),
                    E("JST", third.Any(x => x.RoleCode == 8) ? "1" : "2"),
                    E("GV", third.Any(x => x.RoleCode == 10) ? "1" : "2")),
                third.Select(x => E("Podmiot3",
                    Opt("NrEORI", x.Contractor.Eori),
                    E("DaneIdentyfikacyjne", Identity(x.Contractor, idWew: true, preferVatEu: false), Opt("Nazwa", x.Contractor.Name)),
                    Address("Adres", x.Contractor.Address, x.Contractor),
                    Address("AdresKoresp", x.Contractor.Correspondence, x.Contractor),
                    x.RoleCode is { } code ? (object)E("Rola", code.ToString(CultureInfo.InvariantCulture)) : new object?[] { E("RolaInna", "1"), Opt("OpisRoli", x.Role) },
                    x.Share is { } share ? E("Udzial", Percent(share, $"Udział strony „{x.Role}”")) : null)),
                authorized is null ? null : E("PodmiotUpowazniony",
                    Opt("NrEORI", authorized.Contractor.Eori),
                    E("DaneIdentyfikacyjne", Nip(authorized.Contractor, "podmiotu upoważnionego"), Name(authorized.Contractor, "podmiotu upoważnionego")),
                    Address("Adres", authorized.Contractor.Address, authorized.Contractor) ?? Problem("Brak adresu podmiotu upoważnionego."),
                    Address("AdresKoresp", authorized.Contractor.Correspondence, authorized.Contractor),
                    authorized.RoleCode is { } pu ? E("RolaPU", pu.ToString(CultureInfo.InvariantCulture)) : Problem("Rola podmiotu upoważnionego bez numeru roli FA(3) (słownik ról).")),
            ];
        }

        private static XElement? Prefix(FaContractor c) => VatEu(c.VatEuId) is { } v ? E("PrefiksPodatnika", v.Country) : null;

        private object? Nip(FaContractor c, string who)
        {
            if ((c.CountryCode ?? "PL") != "PL" || Digits(c.TaxId) is not { Length: > 0 } nip)
                return Problem($"Brak polskiego NIP {who} — FA(3) wymaga go w tej części faktury.");
            return NipPattern.IsMatch(nip) ? E("NIP", nip) : Problem($"NIP {who} ma niepoprawny format ({c.TaxId}).");
        }

        private object? Name(FaContractor c, string who) => Opt("Nazwa", c.Name) ?? Problem($"Brak nazwy {who} (kartoteka kontrahentów na dzień wystawienia).");

        // Kolejność z ADR-049 pkt 3.6: IDWew (tylko Podmiot3), NIP, numer VAT UE, inny numer z krajem, brak identyfikatora.
        // Przy kategorii VAT „wymaga VAT UE” nabywca jest wskazany numerem VAT UE.
        private static object Identity(FaContractor c, bool idWew, bool preferVatEu)
        {
            var vat = VatEu(c.VatEuId);
            if (idWew && NoSpaces(c.KsefIdWew) is { Length: > 0 } wew) return E("IDWew", wew);
            if (preferVatEu && vat is { } v1) return new[] { E("KodUE", v1.Country), E("NrVatUE", v1.Number) };
            if ((c.CountryCode ?? "PL") == "PL" && Digits(c.TaxId) is { Length: > 0 } nip) return E("NIP", nip);
            if (vat is { } v2) return new[] { E("KodUE", v2.Country), E("NrVatUE", v2.Number) };
            if (NoSpaces(c.TaxId) is { Length: > 0 } other) return new[] { Opt("KodKraju", c.CountryCode), E("NrID", other) };
            return E("BrakID", "1");
        }

        private static (string Country, string Number)? VatEu(string? value) =>
            Compact(value)?.ToUpperInvariant() is { Length: > 2 } v && char.IsAsciiLetter(v[0]) && char.IsAsciiLetter(v[1]) ? (v[..2], v[2..]) : null;

        // Adres FA(3) to dwie linie: AdresL1 — ulica i numer (bez ulicy: miejscowość i numer), AdresL2 — kod i miejscowość.
        private static XElement? Address(string name, FaAddress? a, FaContractor owner)
        {
            if (a is null) return null;
            var number = Join("/", a.BuildingNo, a.ApartmentNo);
            var line1 = Join(" ", Clean(a.Street) ?? Clean(a.City), number);
            var line2 = Join(" ", a.PostalCode, a.City);
            if (line1 is null) return null;
            return E(name, E("KodKraju", Clean(a.CountryCode) ?? Clean(owner.CountryCode) ?? "PL"), E("AdresL1", line1), Opt("AdresL2", line2));
        }

        // ---- Stopka VAT i pozycje (ADR-049 pkt 3.3 i 3.5) ----

        private FaVatMapping? Mapping(int? category, int? rate, string where)
        {
            if (category is not { } c)
            {
                if (rate is not null) problems.Add($"{where}: stawka VAT bez kategorii VAT — nie da się ustalić pola FA(3).");
                return null;
            }
            if (dict.VatEuCategories.Contains(c)) vatEu = true;
            var mapping = dict.Mappings.FirstOrDefault(x => x.CategoryId == c && x.RateId == rate);
            if (mapping is null)
            {
                problems.Add($"{where}: brak przypisania do pól FA(3) dla kategorii „{dict.CategoryNames.GetValueOrDefault(c, c.ToString(CultureInfo.InvariantCulture))}”" +
                    (rate is { } r ? $" i stawki „{dict.RateNames.GetValueOrDefault(r, r.ToString(CultureInfo.InvariantCulture))}”" : "") +
                    " (słownik „Przypisanie VAT do pól FA(3)”).");
                return null;
            }
            if (mapping.Annotation is { Length: > 0 } annotation) annotations.Add(annotation);
            return mapping;
        }

        private object?[] Amounts()
        {
            var sums = new Dictionary<string, decimal?>(StringComparer.Ordinal);
            void Add(string? field, decimal? value)
            {
                if (field is null) return;
                if (!AmountFields.Contains(field)) { problems.Add($"Nieznane pole stopki FA(3) „{field}” w słowniku „Przypisanie VAT do pól FA(3)”."); return; }
                sums[field] = value is { } v ? (sums.GetValueOrDefault(field) ?? 0m) + v : sums.GetValueOrDefault(field);
            }
            foreach (var row in d.VatSummaries)
            {
                if (Mapping(row.CategoryId, row.RateId, "Stopka VAT") is not { } m) continue;
                Add(m.NetField, row.Net); Add(m.VatField, row.Vat); Add(m.VatPlnField, row.VatPln);
            }
            foreach (var field in sums.Where(x => x.Value is null && !x.Key.EndsWith('W') && x.Key != "P_14_5").Select(x => x.Key))
                problems.Add($"Stopka VAT: brak kwoty w polu {field}.");
            foreach (var group in new[] { "1", "2", "3", "4" })
                if (sums.ContainsKey("P_13_" + group) != sums.ContainsKey("P_14_" + group))
                    problems.Add($"Stopka VAT: pola P_13_{group} i P_14_{group} występują tylko razem (słownik „Przypisanie VAT do pól FA(3)”).");
            return [.. AmountFields.Where(f => sums.GetValueOrDefault(f) is not null).Select(f => E(f, Amount(sums[f]!.Value)))];
        }

        private XElement Line(FaLine x, int index)
        {
            var number = x.Number ?? index + 1;
            var mapping = Mapping(x.CategoryId, x.RateId, $"Pozycja {number}");
            return E("FaWiersz",
                E("NrWierszaFa", number.ToString(CultureInfo.InvariantCulture)),
                Opt("UU_ID", x.Uid),
                x.Date is { } date ? E("P_6A", Day(date)) : null,
                Opt("P_7", x.Name), Opt("Indeks", x.Index), Opt("GTIN", x.Gtin), Opt("PKWiU", x.Pkwiu), Opt("CN", x.Cn), Opt("PKOB", x.Pkob),
                Opt("P_8A", x.Unit),
                x.Quantity is { } q ? E("P_8B", Quantity(q)) : null,
                x.UnitNet is { } un ? E("P_9A", Price(un)) : null,
                x.UnitGross is { } ug ? E("P_9B", Price(ug)) : null,
                x.Discount is { } disc ? E("P_10", Price(disc)) : null,
                x.Net is { } net ? E("P_11", Amount(net)) : null,
                x.Gross is { } gross ? E("P_11A", Amount(gross)) : null,
                x.Vat is { } vat ? E("P_11Vat", Amount(vat)) : null,
                Opt("P_12", mapping?.LineRate),
                x.OssRate is { } oss ? E("P_12_XII", Percent(oss, $"Stawka OSS pozycji {number}")) : null,
                x.Annex15 ? E("P_12_Zal_15", "1") : null,
                x.Excise is { } excise ? E("KwotaAkcyzy", Amount(excise)) : null,
                Opt("GTU", x.Gtu), Opt("Procedura", x.Procedure),
                x.ExchangeRate is { } rate ? E("KursWaluty", Quantity(rate)) : null,
                x.BeforeCorrection ? E("StanPrzed", "1") : null);
        }

        // ---- Opisy i adnotacje (ADR-049 pkt 3.8) ----

        private IEnumerable<FaDescription> Descriptions(string field) => d.Descriptions.Where(x => x.Field == field);

        private bool Flag(string field)
        {
            bool? flag = null;
            foreach (var description in Descriptions(field))
            {
                // Opis bez wartości jest samym znacznikiem (np. TP).
                bool? current = Clean(description.Value)?.ToUpperInvariant() switch
                {
                    null or "1" or "TAK" or "TRUE" or "YES" => true,
                    "0" or "2" or "NIE" or "FALSE" or "NO" => false,
                    _ => null
                };
                if (current is null || flag is not null && flag != current)
                    problems.Add($"FA(3) — niejednoznaczna wartość znacznika {field}.");
                flag = current;
            }
            return flag == true;
        }

        private bool Annotation(string field) => Flag("Adnotacje/" + field) || annotations.Contains(field);

        private XElement Annotations()
        {
            foreach (var unknown in d.Descriptions.Where(x => x.Field is { Length: > 0 } f && !DescriptionFields.Contains(f)))
                problems.Add(unknown.Field!.StartsWith("Adnotacje/NoweSrodkiTransportu", StringComparison.Ordinal)
                    ? "Dostawa nowych środków transportu — VATowiec nie buduje jeszcze tej części FA(3)."
                    : unknown.Field == "WarunkiTransakcji/Transport"
                        ? "Informacje o transporcie — VATowiec nie buduje jeszcze tej części FA(3)."
                        : $"Rodzaj opisu „{unknown.KindName}” wskazuje nieznane pole FA(3) „{unknown.Field}”.");
            object Choice(string field) => E(field, Annotation(field) ? "1" : "2");
            var basis = ExemptionFields.Select(f => (Field: f, Value: Descriptions("Adnotacje/Zwolnienie/" + f).Select(x => Clean(x.Value)).FirstOrDefault(v => v is not null)))
                .FirstOrDefault(x => x.Value is not null);
            object? exemption = basis.Value is { } text ? (object)new[] { E("P_19", "1"), E(basis.Field, text) }
                : Annotation("P_19") ? Problem("Zwolnienie z VAT bez podstawy prawnej (opis „Podstawa zwolnienia”).") : E("P_19N", "1");
            var margins = MarginFields.Where(Annotation).ToList();
            if (margins.Count > 1) problems.Add("FA(3) — kilka rodzajów procedury marży.");
            var margin = margins.FirstOrDefault();
            return E("Adnotacje",
                Choice("P_16"), Choice("P_17"), Choice("P_18"), Choice("P_18A"),
                E("Zwolnienie", exemption),
                E("NoweSrodkiTransportu", E("P_22N", "1")),
                Choice("P_23"),
                E("PMarzy", margin is null ? (object)E("P_PMarzyN", "1") : new[] { E("P_PMarzy", "1"), E(margin, "1") }));
        }

        private IEnumerable<XElement> AdditionalDescriptions()
        {
            foreach (var x in d.Descriptions.Where(x => x.Field is null or "" or "DodatkowyOpis"))
            {
                if (Clean(x.Value) is not { } value) { problems.Add($"Opis „{x.Key ?? x.KindName}” bez wartości."); continue; }
                var line = x.LineIndex is { } i && i >= 0 && i < d.Lines.Count ? d.Lines[i].Number ?? i + 1 : (int?)null;
                yield return E("DodatkowyOpis", line is { } n ? E("NrWiersza", n.ToString(CultureInfo.InvariantCulture)) : null,
                    E("Klucz", Clean(x.Key) ?? x.KindName), E("Wartosc", value));
            }
        }

        // ---- Korekta (ADR-049 pkt 3.7) ----

        private object?[] Correction()
        {
            var corrections = d.Relations.Where(x => x.Code == "COR").ToList();
            if (corrections.Count == 0) return [Problem("Korekta bez wskazania faktury korygowanej (powiązanie „Korekta dokumentu”).")];
            var first = corrections[0];
            var originalSeller = One("Podmiot1K", "sprzedawca przed korektą");
            return
            [
                Opt("PrzyczynaKorekty", first.Reason),
                first.Effect is { } effect ? E("TypKorekty", effect.ToString(CultureInfo.InvariantCulture)) : null,
                corrections.Select(x => E("DaneFaKorygowanej",
                    Date("DataWystFaKorygowanej", x.IssueDate, "Brak daty wystawienia faktury korygowanej."),
                    Text("NrFaKorygowanej", x.Number, "Brak numeru faktury korygowanej."),
                    x.KsefNumber is { Length: > 0 } ksef ? new[] { E("NrKSeF", "1"), E("NrKSeFFaKorygowanej", ksef) } : new[] { E("NrKSeFN", "1") })),
                Opt("OkresFaKorygowanej", first.Period),
                Opt("NrFaKorygowany", first.NumberFixed),
                originalSeller is null ? null : E("Podmiot1K",
                    vatEu ? Prefix(originalSeller.Contractor) : null,
                    E("DaneIdentyfikacyjne", Nip(originalSeller.Contractor, "sprzedawcy przed korektą"), Name(originalSeller.Contractor, "sprzedawcy przed korektą")),
                    Address("Adres", originalSeller.Contractor.Address, originalSeller.Contractor) ?? Problem("Brak adresu sprzedawcy przed korektą.")),
                Of("Podmiot2K").Select(x => E("Podmiot2K",
                    E("DaneIdentyfikacyjne", Identity(x.Contractor, idWew: false, preferVatEu: vatEu), Opt("Nazwa", x.Contractor.Name)),
                    Address("Adres", x.Contractor.Address, x.Contractor))),
                first.TotalBefore is { } before
                    ? new[] { E("P_15ZK", Amount(before)), d.RateBeforeCorrection is { } r ? E("KursWalutyZK", Quantity(r)) : null }
                    : null,
            ];
        }

        // ---- Rozliczenie, płatność, warunki transakcji, zamówienie (ADR-049 pkt 3.9, 3.9a) ----

        private XElement? Settlement()
        {
            if (d.Settlements.Count == 0) return null;
            IEnumerable<XElement> Items(string kind, string name) => d.Settlements.Where(x => x.Kind == kind).Select(x => E(name,
                x.Amount is { } a ? E("Kwota", Amount(a)) : Problem("Rozliczenie: wiersz bez kwoty."),
                Text("Powod", x.Reason, "Rozliczenie: obciążenie albo odliczenie bez powodu.")));
            XElement? Sum(string kind, string name) => d.Settlements.FirstOrDefault(x => x.Kind == kind)?.Amount is { } a ? E(name, Amount(a)) : null;
            return E("Rozliczenie", Items("CHARGE", "Obciazenia"), Sum("CHARGE_SUM", "SumaObciazen"), Items("DEDUCTION", "Odliczenia"),
                Sum("DEDUCTION_SUM", "SumaOdliczen"), Sum("TO_PAY", "DoZaplaty") ?? Sum("TO_SETTLE", "DoRozliczenia"));
        }

        private object? Method(string? code, string where)
        {
            if (code is null) return null;
            if (!dict.PaymentMethods.TryGetValue(code, out var method)) return Problem($"{where}: nieznana forma płatności „{code}”.");
            return method.Form is { } form ? E("FormaPlatnosci", form.ToString(CultureInfo.InvariantCulture))
                : new[] { E("PlatnoscInna", "1"), E("OpisPlatnosci", method.Name) };
        }

        private XElement? Payment()
        {
            var paid = d.Payments.Where(x => x.Kind == "PAID").ToList();
            var partial = paid.Where(x => x.Amount is not null).ToList();
            if (paid.Count(x => x.Amount is null) > 1 || partial.Count > 0 && partial.Count != paid.Count)
                problems.Add("Platnosc — nie można połączyć kilku zapłat pełnych ani pełnej z częściową.");
            var full = paid.FirstOrDefault(x => x.Amount is null);
            var due = d.Payments.Where(x => x.Kind == "DUE" && (x.Date is not null || x.TermCount is not null || x.TermUnit is not null || x.TermEvent is not null)).ToList();
            if (d.BankAccounts.Count(x => !x.Factor) > 100) problems.Add("RachunekBankowy — FA(3) dopuszcza do 100 rachunków.");
            if (d.BankAccounts.Count(x => x.Factor) > 20) problems.Add("RachunekBankowyFaktora — FA(3) dopuszcza do 20 rachunków.");
            var methodCode = d.Payments.FirstOrDefault(x => x.Kind == "METHOD" && x.MethodCode is not null)?.MethodCode
                ?? d.Payments.FirstOrDefault(x => x.Kind is "DUE" or "PAID" && x.MethodCode is not null)?.MethodCode;
            var skonto = Descriptions("Platnosc/Skonto").ToList();
            string? SkontoValue(string fragment) => skonto.FirstOrDefault(x => (x.Key ?? "").Contains(fragment, StringComparison.OrdinalIgnoreCase))?.Value;
            var content = new object?[]
            {
                partial.Count > 0
                    ? new object?[]
                    {
                        E("ZnacznikZaplatyCzesciowej", d.Total is { } total && partial.Sum(x => x.Amount!.Value) >= total ? "2" : "1"),
                        partial.Select(x => E("ZaplataCzesciowa", E("KwotaZaplatyCzesciowej", Amount(x.Amount!.Value)),
                            Date("DataZaplatyCzesciowej", x.Date, "Zapłata częściowa bez daty."), Method(x.MethodCode, "Zapłata częściowa")))
                    }
                    : full is not null ? new[] { E("Zaplacono", "1"), Date("DataZaplaty", full.Date, "Zapłata bez daty (DataZaplaty).") } : null,
                due.Select(x => E("TerminPlatnosci",
                    x.Date is { } date ? E("Termin", Day(date)) : null,
                    x.TermCount is { } count && Clean(x.TermUnit) is { } unit && Clean(x.TermEvent) is { } start
                        ? E("TerminOpis", E("Ilosc", count.ToString(CultureInfo.InvariantCulture)), E("Jednostka", unit), E("ZdarzeniePoczatkowe", start))
                        : null)),
                Method(methodCode, "Płatność"),
                d.BankAccounts.Where(x => !x.Factor).Select(x => Account("RachunekBankowy", x)),
                d.BankAccounts.Where(x => x.Factor).Select(x => Account("RachunekBankowyFaktora", x)),
                skonto.Count == 0 ? null : SkontoValue("warun") is { } terms && SkontoValue("wysoko") is { } size
                    ? E("Skonto", E("WarunkiSkonta", terms), E("WysokoscSkonta", size))
                    : Problem("Skonto wymaga opisów z kluczami „Warunki” i „Wysokość”."),
                Opt("LinkDoPlatnosci", Descriptions("Platnosc/LinkDoPlatnosci").Select(x => x.Value).FirstOrDefault()),
                Opt("IPKSeF", Descriptions("Platnosc/IPKSeF").Select(x => x.Value).FirstOrDefault()),
            };
            var element = E("Platnosc", content);
            return element.HasElements ? element : null;
        }

        private static XElement Account(string name, FaBankAccount x) => E(name, E("NrRB", Compact(x.Number) ?? x.Number),
            Opt("SWIFT", Compact(x.Bic)?.ToUpperInvariant()), Opt("NazwaBanku", x.BankName), Opt("OpisRachunku", x.Name));

        private static bool TryRate(string text, out decimal rate)
        {
            rate = 0;
            var separator = text.IndexOfAny([',', '.']);
            if (separator >= 0)
            {
                var digits = text.Length - separator - 1;
                if (separator == 0 || digits is < 1 or > 6 || text[separator] == ',' && digits == 3) return false;
            }
            return decimal.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out rate);
        }

        private XElement? Terms()
        {
            if (Descriptions("WarunkiTransakcji/KursUmowny").Skip(1).Any() || Descriptions("WarunkiTransakcji/WalutaUmowna").Skip(1).Any())
                problems.Add("Kurs umowny i walutę można podać tylko raz.");
            var rate = Descriptions("WarunkiTransakcji/KursUmowny").Select(x => Clean(x.Value)).FirstOrDefault(x => x is not null);
            var currency = Descriptions("WarunkiTransakcji/WalutaUmowna").Select(x => Clean(x.Value)).FirstOrDefault(x => x is not null);
            object? agreed = null;
            if (rate is not null || currency is not null)
                agreed = rate is null || currency is null ? (object?)Problem("Kurs umowny i waluta umowna występują tylko razem.")
                    : !TryRate(rate, out var r) ? Problem("Kurs umowny — podaj liczbę bez grupowania tysięcy, do 6 miejsc po kropce. Przy trzech miejscach użyj kropki.")
                    : new[] { E("KursUmowny", Quantity(r)), E("WalutaUmowna", currency.ToUpperInvariant()) };
            var element = E("WarunkiTransakcji",
                Descriptions("WarunkiTransakcji/Umowy").Select(x => E("Umowy", x.Date is { } dt ? E("DataUmowy", Day(dt)) : null, Opt("NrUmowy", x.Value))),
                Descriptions("WarunkiTransakcji/Zamowienia").Select(x => E("Zamowienia", x.Date is { } dt ? E("DataZamowienia", Day(dt)) : null, Opt("NrZamowienia", x.Value))),
                Descriptions("WarunkiTransakcji/NrPartiiTowaru").Select(x => Opt("NrPartiiTowaru", x.Value)),
                Opt("WarunkiDostawy", Descriptions("WarunkiTransakcji/WarunkiDostawy").Select(x => x.Value).FirstOrDefault()),
                agreed,
                Flag("WarunkiTransakcji/PodmiotPosredniczacy") ? E("PodmiotPosredniczacy", "1") : null);
            return element.HasElements ? element : null;
        }

        private XElement? Order()
        {
            if (d.Relations.FirstOrDefault(x => x.Code == "ORD") is not { } order) return null;
            var lines = order.Lines ?? [];
            if (lines.Count == 0) return Problem("Zamówienie powiązane z fakturą zaliczkową nie ma pozycji.");
            return E("Zamowienie",
                order.Total is { } total ? E("WartoscZamowienia", Amount(total)) : Problem("Zamówienie powiązane z fakturą zaliczkową nie ma kwoty ogółem."),
                lines.Select((x, i) =>
                {
                    var number = x.Number ?? i + 1;
                    var mapping = Mapping(x.CategoryId, x.RateId, $"Pozycja zamówienia {number}");
                    return E("ZamowienieWiersz",
                        E("NrWierszaZam", number.ToString(CultureInfo.InvariantCulture)),
                        Opt("UU_IDZ", x.Uid), Opt("P_7Z", x.Name), Opt("IndeksZ", x.Index), Opt("GTINZ", x.Gtin), Opt("PKWiUZ", x.Pkwiu),
                        Opt("CNZ", x.Cn), Opt("PKOBZ", x.Pkob), Opt("P_8AZ", x.Unit),
                        x.Quantity is { } q ? E("P_8BZ", Quantity(q)) : null,
                        x.UnitNet is { } un ? E("P_9AZ", Price(un)) : null,
                        x.Net is { } net ? E("P_11NettoZ", Amount(net)) : null,
                        x.Vat is { } vat ? E("P_11VatZ", Amount(vat)) : null,
                        Opt("P_12Z", mapping?.LineRate),
                        x.OssRate is { } oss ? E("P_12Z_XII", Percent(oss, $"Stawka OSS pozycji zamówienia {number}")) : null,
                        x.Annex15 ? E("P_12Z_Zal_15", "1") : null,
                        Opt("GTUZ", x.Gtu), Opt("ProceduraZ", x.Procedure),
                        x.Excise is { } excise ? E("KwotaAkcyzyZ", Amount(excise)) : null,
                        x.BeforeCorrection ? E("StanPrzedZ", "1") : null);
                }));
        }

        // ---- Stopka faktury (ADR-049 pkt 3.8: FOOTER, REGISTRY) ----

        private XElement? Footer()
        {
            var info = Descriptions("Stopka/Informacje").Select(x => Clean(x.Value)).OfType<string>().ToList();
            if (info.Count > 3) problems.Add("FA(3) przyjmuje najwyżej 3 informacje w stopce faktury.");
            var registry = Descriptions("Stopka/Rejestry").ToList();
            if (registry.GroupBy(x => RegistryKey(x.Key)).Any(x => x.Count() > 1))
                problems.Add("FA(3) — powtórzone pole rejestru w stopce.");
            XElement? registers = null;
            if (registry.Count > 0)
            {
                var seller = Of("Podmiot1").FirstOrDefault()?.Contractor;
                string? Value(string kind, string? fromRegister) => registry.Where(x => RegistryKey(x.Key) == kind).Select(x => Clean(x.Value) ?? Clean(fromRegister))
                    .FirstOrDefault(x => x is not null);
                registers = E("Rejestry", Opt("PelnaNazwa", Value("NAME", seller?.Name)), Opt("KRS", Value("KRS", seller?.Krs)),
                    Opt("REGON", Value("REGON", seller?.Regon)), Opt("BDO", Value("BDO", seller?.Bdo)));
                if (!registers.HasElements) registers = null;
            }
            var element = E("Stopka", info.Select(x => E("Informacje", E("StopkaFaktury", x))), registers);
            return element.HasElements ? element : null;
        }

        private static string RegistryKey(string? key)
        {
            var k = (key ?? "").ToUpperInvariant();
            return k.Contains("KRS", StringComparison.Ordinal) ? "KRS" : k.Contains("REGON", StringComparison.Ordinal) ? "REGON"
                : k.Contains("BDO", StringComparison.Ordinal) ? "BDO" : "NAME";
        }

        // ---- Pomocnicze ----

        private static XElement E(string name, params object?[] content) => new(Ns + name, content.Where(x => x is not null));

        private static XElement? Opt(string name, string? value) => Clean(value) is { } v ? E(name, v) : null;

        private XElement? Text(string name, string? value, string missing) => Opt(name, value) ?? Problem(missing);

        private XElement? Date(string name, DateOnly? value, string missing) => value is { } v ? E(name, Day(v)) : Problem(missing);

        private XElement? Problem(string message) { problems.Add(message); return null; }

        private string Percent(decimal value, string what)
        {
            if (decimal.Round(value, 2) != value) problems.Add($"{what}: FA(3) przyjmuje najwyżej 2 miejsca po przecinku.");
            return value.ToString("0.##", CultureInfo.InvariantCulture);
        }

        private static string Day(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        private static string Amount(decimal value) => value.ToString("0.00##########################", CultureInfo.InvariantCulture);
        private static string Price(decimal value) => value.ToString("0.00##########################", CultureInfo.InvariantCulture);
        private static string Quantity(decimal value) => value.ToString("0.############################", CultureInfo.InvariantCulture);
        private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        private static string? NoSpaces(string? value) => Clean(value) is { } v ? string.Concat(v.Where(c => !char.IsWhiteSpace(c))) : null;
        private static string? Compact(string? value) => Clean(value) is { } v ? string.Concat(v.Where(c => !char.IsWhiteSpace(c) && c != '-')) : null;
        private static string? Digits(string? value) => Clean(value) is { } v ? string.Concat(v.Where(char.IsAsciiDigit)) : null;
        private static string? Join(string separator, params string?[] parts) =>
            parts.Select(Clean).OfType<string>().ToArray() is { Length: > 0 } list ? string.Join(separator, list) : null;
    }
}
