using System.Globalization;
using System.Xml;
using System.Xml.Linq;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-051: odczyt ewidencji z pliku JPK_V7M(3)/JPK_V7K(3) i reguły zamiany wierszy rejestru
// na dokumenty. Elementy czytamy po nazwie lokalnej (bez wiązania z przestrzenią nazw), część
// deklaracyjną pomijamy. Sumy kontrolne liczymy według opisów elementów w schemacie XSD.

public sealed record JpkVatRow(string Register, int LineNumber, string? CountryCode, string? ContractorNumber,
    string? ContractorName, string? DocumentNumber, DateOnly? IssueDate, DateOnly? SaleDate, DateOnly? ReceivedDate,
    string? KsefNumber, string? DocumentType, IReadOnlyList<string> Markers, IReadOnlyDictionary<string, decimal> Amounts,
    DateOnly? PaymentDueDate, DateOnly? PaidDate);

public sealed record JpkVatFile(string FormCode, string? FormVariant, byte? Purpose, int Period, string? TaxId,
    string? SystemName, DateTimeOffset? CreatedAt, IReadOnlyList<JpkVatRow> Sales, IReadOnlyList<JpkVatRow> Purchases);

public sealed record JpkVatParseResult(JpkVatFile? File, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

public static class JpkVatParser
{
    // Pola sumowane do PodatekNalezny / PodatekNaliczony — JpkV7Fields (opis elementów w XSD JPK_V7M(3); wariant 2 nie ma K_360).
    private const string Sale = VatRegisterKind.Sale, Purchase = VatRegisterKind.Purchase;

    private static readonly HashSet<string> SaleFields = new(StringComparer.Ordinal)
    {
        "LpSprzedazy", "KodKrajuNadaniaTIN", "NrKontrahenta", "NazwaKontrahenta", "DowodSprzedazy", "DataWystawienia",
        "DataSprzedazy", "NrKSeF", "TypDokumentu", "TerminPlatnosci", "DataZaplaty", "SprzedazVAT_Marza"
    };
    private static readonly HashSet<string> PurchaseFields = new(StringComparer.Ordinal)
    {
        "LpZakupu", "KodKrajuNadaniaTIN", "NrDostawcy", "NazwaDostawcy", "DowodZakupu", "DataZakupu", "DataWplywu",
        "NrKSeF", "DokumentZakupu", "ZakupVAT_Marza"
    };

    public static JpkVatParseResult Parse(Stream content)
    {
        var errors = new List<string>(); var warnings = new List<string>();
        XDocument document;
        try
        {
            using var reader = XmlReader.Create(content, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            document = XDocument.Load(reader);
        }
        catch (XmlException error) { return new(null, [$"Plik nie jest poprawnym XML (wiersz {error.LineNumber}): {error.Message}"], []); }
        var root = document.Root;
        if (root?.Name.LocalName != "JPK") return new(null, ["To nie jest plik JPK: brak elementu głównego JPK."], []);
        var header = Child(root, "Naglowek");
        var form = header is null ? null : Child(header, "KodFormularza");
        var code = form?.Attribute("kodSystemowy")?.Value.Trim();
        if (code is null || !(code.StartsWith("JPK_V7M", StringComparison.Ordinal) || code.StartsWith("JPK_V7K", StringComparison.Ordinal)))
            return new(null, ["Obsługiwane są tylko pliki JPK_V7M i JPK_V7K."], []);
        // Wariant 2 (okresy do stycznia 2026) ma te same pola ewidencji bez KSeF i K_360, a sumy
        // kontrolne według tych samych opisów w XSD (bez K_360, którego nie ma).
        var variant = Text(header!, "WariantFormularza");
        if (variant is not ("2" or "3")) errors.Add($"Obsługiwane są warianty 2 i 3 formularza; plik ma wariant {variant ?? "(brak)"}.");
        var year = Int(Text(header!, "Rok")); var month = Int(Text(header!, "Miesiac"));
        if (year is null or < 2000 or > 9999 || month is null or < 1 or > 12) errors.Add("Nagłówek nie zawiera poprawnego roku i miesiąca.");
        var ewidencja = Child(root, "Ewidencja");
        if (ewidencja is null) errors.Add("Plik nie zawiera części ewidencyjnej.");
        if (errors.Count > 0) return new(null, errors, warnings);

        var sales = ewidencja!.Elements().Where(x => x.Name.LocalName == "SprzedazWiersz").Select(x => Row(x, Sale, errors, warnings)).ToList();
        var purchases = ewidencja.Elements().Where(x => x.Name.LocalName == "ZakupWiersz").Select(x => Row(x, Purchase, errors, warnings)).ToList();
        Control(ewidencja, "SprzedazCtrl", "LiczbaWierszySprzedazy", "PodatekNalezny", sales.Count,
            sales.Where(x => x.DocumentType != JpkV7Fields.InvoiceToReceipt).Sum(x => JpkV7Fields.SaleTaxPlus.Sum(f => x.Amount(f)) - JpkV7Fields.SaleTaxMinus.Sum(f => x.Amount(f))), "sprzedaży", errors);
        Control(ewidencja, "ZakupCtrl", "LiczbaWierszyZakupow", "PodatekNaliczony", purchases.Count,
            purchases.Sum(x => JpkV7Fields.PurchaseTax.Sum(f => x.Amount(f))), "zakupów", errors);
        var subject = Child(root, "Podmiot1");
        var taxId = subject?.Descendants().FirstOrDefault(x => x.Name.LocalName == "NIP")?.Value.Trim();
        var created = DateTimeOffset.TryParse(Text(header!, "DataWytworzeniaJPK"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : (DateTimeOffset?)null;
        var purpose = byte.TryParse(Text(header!, "CelZlozenia"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : (byte?)null;
        if (errors.Count > 0) return new(null, errors, warnings);
        return new(new JpkVatFile(code, variant, purpose, year!.Value * 100 + month!.Value, taxId, Text(header!, "NazwaSystemu"), created, sales, purchases),
            errors, warnings.Distinct().ToArray());
    }

    private static decimal Amount(this JpkVatRow row, string field) => row.Amounts.TryGetValue(field, out var value) ? value : 0m;

    private static void Control(XElement ewidencja, string name, string countName, string taxName, int rows, decimal tax, string label, List<string> errors)
    {
        var control = Child(ewidencja, name);
        if (control is null) { errors.Add($"Brak sumy kontrolnej ewidencji {label}."); return; }
        if (Int(Text(control, countName)) != rows) errors.Add($"Liczba wierszy ewidencji {label} ({rows}) nie zgadza się z sumą kontrolną ({Text(control, countName)}).");
        if (Dec(Text(control, taxName)) is not { } expected || expected != tax)
            errors.Add($"Podatek z wierszy ewidencji {label} ({tax.ToString("0.00", CultureInfo.InvariantCulture)}) nie zgadza się z sumą kontrolną ({Text(control, taxName)}).");
    }

    private static JpkVatRow Row(XElement row, string register, List<string> errors, List<string> warnings)
    {
        var sale = register == Sale;
        var known = sale ? SaleFields : PurchaseFields;
        var line = Int(Text(row, sale ? "LpSprzedazy" : "LpZakupu")) ?? 0;
        var markers = new List<string>(); var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var element in row.Elements())
        {
            var name = element.Name.LocalName; var value = element.Value.Trim();
            if (name.StartsWith("K_", StringComparison.Ordinal) || name.EndsWith("VAT_Marza", StringComparison.Ordinal))
            {
                if (Dec(value) is not { } amount) { errors.Add($"Wiersz {line}: nieprawidłowa kwota w polu {name}."); continue; }
                if (amount != 0) amounts[name] = amount;
            }
            else if (known.Contains(name)) continue;
            else if (value == "1") markers.Add(name);
            else warnings.Add($"Pominięto nieznane pole {name}.");
        }
        var type = Text(row, sale ? "TypDokumentu" : "DokumentZakupu");
        if (type is not null) markers.Add(type);
        return new JpkVatRow(register, line, Text(row, "KodKrajuNadaniaTIN"), Text(row, sale ? "NrKontrahenta" : "NrDostawcy"),
            Text(row, sale ? "NazwaKontrahenta" : "NazwaDostawcy"), Text(row, sale ? "DowodSprzedazy" : "DowodZakupu"),
            Date(Text(row, sale ? "DataWystawienia" : "DataZakupu")), sale ? Date(Text(row, "DataSprzedazy")) : null,
            sale ? null : Date(Text(row, "DataWplywu")), Text(row, "NrKSeF"), type, markers, amounts,
            Date(Text(row, "TerminPlatnosci")), Date(Text(row, "DataZaplaty")));
    }

    private static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(x => x.Name.LocalName == name);
    private static string? Text(XElement parent, string name) => Child(parent, name)?.Value.Trim() is { Length: > 0 } text ? text : null;
    private static int? Int(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    private static decimal? Dec(string? text) => decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
    private static DateOnly? Date(string? text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;
}

public sealed record JpkVatSummaryLine(string CategoryCode, string? RateCode, decimal Net, decimal? Vat);

// Reguły zamiany wiersza rejestru na dokument (ADR-051 pkt 3.2).
public static class JpkVatMapping
{
    // Pola VAT należnego od nabycia: WNT, import towarów art. 33a, import usług, odwrotne obciążenie.
    private static readonly string[] Acquisition = [.. JpkV7Fields.BuyerNet, .. JpkV7Fields.BuyerVat];
    // Pola strony sprzedawcy: K_10–K_22 i marża.
    private static readonly string[] SaleProper = [.. JpkV7Fields.SellerNet, .. JpkV7Fields.SellerVat, .. JpkV7Fields.NetSubset];

    private static readonly HashSet<string> EuPrefixes = new(TaxSchemeSeed.Rules().Where(x => x.VatPrefix != null).Select(x => x.VatPrefix!), StringComparer.Ordinal);

    // Wiersz sprzedaży z samym VAT należnym od nabycia opisuje dokument zakupu.
    public static bool IsPurchaseDocument(JpkVatRow row) => row.Register == VatRegisterKind.Purchase ||
        (!SaleProper.Any(row.Amounts.ContainsKey) && Acquisition.Any(row.Amounts.ContainsKey));

    public static string KindSymbol(JpkVatRow row)
    {
        var purchase = IsPurchaseDocument(row);
        var marked = row.Markers;
        if (marked.Contains(JpkV7Fields.Receipts)) return "RF";
        if (marked.Contains(JpkV7Fields.Internal)) return "DW";
        if (marked.Contains(JpkV7Fields.FarmerInvoice)) return "FRR";
        if (marked.Contains(JpkV7Fields.Import) || (row.Register == VatRegisterKind.Sale && (row.Amounts.ContainsKey("K_25") || row.Amounts.ContainsKey("K_26")))) return "SAD";
        var net = row.Amounts.Where(x => x.Key is "K_10" or "K_11" or "K_13" or "K_15" or "K_17" or "K_19" or "K_21" or "K_22" or "K_23" or "K_25"
            or "K_27" or "K_29" or "K_31" or "K_40" or "K_42").Sum(x => x.Value);
        return purchase ? net < 0 ? "FKZ" : "FZ" : net < 0 ? "FKS" : "FS";
    }

    // Klucz kontrahenta: kraj i numer w postaci zapisywanej w kartotece (NIP bez prefiksu,
    // VAT UE z prefiksem kraju, inny numer bez zmian). Null — wiersz bez kontrahenta.
    public static (string Country, string? TaxId, string? VatEuId)? Contractor(JpkVatRow row)
    {
        var raw = new string((row.ContractorNumber ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '.')).ToArray()).ToUpperInvariant();
        if (raw.Length == 0 || raw == "BRAK") return null;
        var country = (row.CountryCode ?? "PL").Trim().ToUpperInvariant();
        if (country == "PL")
            return ("PL", raw.StartsWith("PL", StringComparison.Ordinal) ? raw[2..] : raw, null);
        var prefix = country == "GR" ? "EL" : country;
        if (EuPrefixes.Contains(prefix) && prefix != "PL")
            return (country, null, raw.StartsWith(prefix, StringComparison.Ordinal) ? raw : prefix + raw);
        return (country, raw, null);
    }

    // Stopka VAT dokumentu sprzedaży z pól K. Stawkę „22% albo 23%” i „7% albo 8%” wybieramy
    // z proporcji VAT do netto. Pola zakupowe, marża, K_14 i pola korekt zostają tylko w rejestrze.
    public static IReadOnlyList<JpkVatSummaryLine> SaleSummary(JpkVatRow row)
    {
        decimal A(string field) => row.Amounts.TryGetValue(field, out var value) ? value : 0m;
        var lines = new List<JpkVatSummaryLine>();
        void Add(string category, string? rate, decimal net, decimal? vat) { if (net != 0 || vat is not (null or 0)) lines.Add(new(category, rate, net, vat)); }
        Add("KR", "ZW", A("K_10"), null);
        Add("EU_SERV", "NP", A("K_12"), null);
        Add("OUTSIDE", "NP", A("K_11") - A("K_12"), null);
        Add("KR", "0", A("K_13"), null);
        Add("KR", "5", A("K_15"), A("K_16"));
        Add("KR", Pick(A("K_17"), A("K_18"), 8m, 7m), A("K_17"), A("K_18"));
        Add("KR", Pick(A("K_19"), A("K_20"), 23m, 22m), A("K_19"), A("K_20"));
        Add("WDT", "0", A("K_21"), null);
        Add("EX", "0", A("K_22"), null);
        return lines;
    }

    // ADR-051 — proporcja musi potwierdzić dokładnie jedną stawkę po zaokrągleniu.
    internal static string? Pick(decimal net, decimal vat, decimal main, decimal other)
    {
        var current = VatEntryCalculator.Round(net * main / 100) == vat;
        var historical = VatEntryCalculator.Round(net * other / 100) == vat;
        return current == historical ? null : (current ? main : other).ToString(CultureInfo.InvariantCulture);
    }

    public static string Normalize(string? number) => (number ?? "").Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();

    // ADR-069 §9 „klasyfikacja” (N-07): rodzaj zdarzenia wiersza z importu wyłącznie z danych pliku — oznaczenie
    // KorektaPodstawyOpodt, TerminPlatnosci, DataZaplaty i pola K_44–K_47 — bez zgadywania po znaku kwoty.
    // Ta sama reguła co SQL migracji VatRegisterAdr069 dla wierszy zaimportowanych wcześniej.
    public static string EventKind(JpkVatRow row)
    {
        var marked = row.Markers.Contains(JpkV7Fields.BasisCorrection);
        var fields = row.Amounts.Where(x => x.Value != 0).Select(x => x.Key).ToList();
        const string sale = VatRegisterKind.Sale, purchase = VatRegisterKind.Purchase;
        if (row.Register == sale && marked && row.PaymentDueDate is not null && row.PaidDate is null) return VatEntryEventKind.BadDebt;
        if (row.Register == sale && marked && row.PaidDate is not null && row.PaymentDueDate is null) return VatEntryEventKind.BadDebtPaid;
        if (row.Register == purchase && fields.Count > 0 && fields.All(x => x == JpkV7Fields.DebtorReduction)) return VatEntryEventKind.DebtorCorr;
        if (row.Register == purchase && fields.Count > 0 && fields.All(x => x == JpkV7Fields.DebtorPaidIncrease)) return VatEntryEventKind.DebtorPaid;
        if (!marked && !fields.Any(JpkV7Fields.DeductionCorrections.Contains)) return VatEntryEventKind.Regular;
        return VatEntryEventKind.Imported;
    }
}
