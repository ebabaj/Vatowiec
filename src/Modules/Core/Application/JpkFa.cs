using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// ADR-052: odczyt faktur sprzedaży z pliku JPK_FA(4) i reguły zamiany na dokument. Pola według
// schematu Schemat_JPK_FA(4)_v1-0.xsd (przestrzeń http://jpk.mf.gov.pl/wzor/2022/02/17/02171/).

public sealed record JpkFaLine(int LineNumber, string? Name, string? Unit, decimal? Quantity, decimal? UnitNet, decimal? UnitGross,
    decimal? Discount, decimal? Net, decimal? Gross, string? Rate);

public sealed record JpkFaInvoice(string Number, DateOnly? IssueDate, DateOnly? SaleDate, string? Currency, string? BuyerName,
    string? BuyerAddress, string? BuyerPrefix, string? BuyerNumber, string? SellerTaxId, string Kind,
    IReadOnlyDictionary<string, decimal> Amounts, IReadOnlyList<string> Flags, IReadOnlyDictionary<string, string> Texts,
    string? CorrectionReason, string? CorrectedNumber, string? CorrectedPeriod, IReadOnlyList<string> AdvanceNumbers,
    IReadOnlyList<JpkFaLine> Lines)
{
    public decimal Amount(string field) => Amounts.TryGetValue(field, out var value) ? value : 0m;
    public DateOnly? AddressDate => SaleDate ?? IssueDate;
}

public sealed record JpkFaFile(string FormCode, string? FormVariant, byte? Purpose, DateOnly DateFrom, DateOnly DateTo, string? TaxId,
    DateTimeOffset? CreatedAt, IReadOnlyList<JpkFaInvoice> Invoices)
{
    public int Period => DateFrom.Year * 100 + DateFrom.Month;
}

public sealed record JpkFaParseResult(JpkFaFile? File, IReadOnlyList<string> Errors, IReadOnlyList<string> Warnings);

public static class JpkFile
{
    // Rozpoznanie rodzaju pliku po kodzie systemowym formularza (bez pełnego odczytu).
    public static string? Kind(byte[] bytes)
    {
        try
        {
            using var reader = XmlReader.Create(new MemoryStream(bytes, false), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            while (reader.Read())
                if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "KodFormularza")
                {
                    var code = reader.GetAttribute("kodSystemowy")?.Trim() ?? "";
                    return code.StartsWith("JPK_FA", StringComparison.Ordinal) ? "FA" : code.StartsWith("JPK_V7", StringComparison.Ordinal) ? "V7" : null;
                }
        }
        catch (XmlException) { }
        return null;
    }
}

public static class JpkFaParser
{
    // Adnotacje logiczne (true/false) faktury i ich pola tekstowe.
    public static readonly string[] FlagFields = ["P_16", "P_17", "P_18", "P_18A", "P_19", "P_20", "P_21", "P_22", "P_23", "P_106E_2", "P_106E_3"];
    public static readonly string[] TextFields = ["P_19A", "P_19B", "P_19C", "P_20A", "P_20B", "P_21A", "P_21B", "P_21C", "P_22A", "P_22B", "P_22C", "P_106E_3A"];

    public static JpkFaParseResult Parse(Stream content)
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
        var code = header is null ? null : Child(header, "KodFormularza")?.Attribute("kodSystemowy")?.Value.Trim();
        if (code is null || !code.StartsWith("JPK_FA", StringComparison.Ordinal)) return new(null, ["To nie jest plik JPK_FA."], []);
        var variant = Text(header!, "WariantFormularza");
        // Wariant 3 (schemat 2019/09/27/09271, do marca 2022) ma te same pola faktur i pozycji bez P_14_5
        // i P_12_XII; opisy pól różnią się doprecyzowaniami (ADR-052 pkt 6.4).
        if (variant is not ("3" or "4")) return new(null, [$"Obsługiwany jest JPK_FA w wariantach 3 i 4; plik ma wariant {variant ?? "(brak)"}."], []);
        var from = Date(Text(header!, "DataOd")); var to = Date(Text(header!, "DataDo"));
        if (from is null || to is null || to < from) return new(null, ["Nagłówek nie zawiera poprawnego okresu (DataOd, DataDo)."], []);

        var lines = new Dictionary<string, List<JpkFaLine>>(StringComparer.Ordinal);
        var lineCount = 0; var lineSum = 0m;
        foreach (var row in root.Elements().Where(x => x.Name.LocalName == "FakturaWiersz"))
        {
            lineCount++;
            var number = Text(row, "P_2B") ?? "";
            if (!lines.TryGetValue(number, out var list)) lines[number] = list = [];
            var net = Dec(row, "P_11", errors, number);
            lineSum += net ?? 0m;
            list.Add(new JpkFaLine(list.Count + 1, Text(row, "P_7"), Text(row, "P_8A"), Dec(row, "P_8B", errors, number), Dec(row, "P_9A", errors, number),
                Dec(row, "P_9B", errors, number), Dec(row, "P_10", errors, number), net, Dec(row, "P_11A", errors, number), Text(row, "P_12")));
        }
        var invoices = new List<JpkFaInvoice>();
        var invoiceSum = 0m;
        foreach (var row in root.Elements().Where(x => x.Name.LocalName == "Faktura"))
        {
            var number = Text(row, "P_2A");
            if (number is null) { errors.Add("Faktura bez numeru (P_2A)."); continue; }
            var amounts = new Dictionary<string, decimal>(StringComparer.Ordinal);
            foreach (var element in row.Elements().Where(x => Regex.IsMatch(x.Name.LocalName, "^P_1[345](_[0-9]+W?)?$")))
                if (Dec(row, element.Name.LocalName, errors, number) is { } value && value != 0) amounts[element.Name.LocalName] = value;
            invoiceSum += amounts.GetValueOrDefault("P_15");
            var kind = Text(row, "RodzajFaktury") ?? "VAT";
            if (kind is not ("VAT" or "KOREKTA" or "ZAL")) errors.Add($"Faktura {number}: nieznany rodzaj {kind}.");
            if (invoices.Any(x => x.Number == number)) errors.Add($"Faktura {number} występuje w pliku dwa razy.");
            lines.TryGetValue(number, out var invoiceLines);
            lines.Remove(number);
            invoices.Add(new JpkFaInvoice(number, Date(Text(row, "P_1")), Date(Text(row, "P_6")), Text(row, "KodWaluty")?.ToUpperInvariant(),
                Text(row, "P_3A"), Text(row, "P_3B"), Text(row, "P_5A")?.ToUpperInvariant(), Text(row, "P_5B"), Text(row, "P_4B"), kind, amounts,
                [.. FlagFields.Where(f => Text(row, f) is "true" or "1")],
                TextFields.Select(f => (f, Text(row, f))).Where(x => x.Item2 is not null).ToDictionary(x => x.f, x => x.Item2!, StringComparer.Ordinal),
                Text(row, "PrzyczynaKorekty"), Text(row, "NrFaKorygowanej"), Text(row, "OkresFaKorygowanej"),
                [.. (Text(row, "NrFaZaliczkowej") ?? "").Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)],
                invoiceLines ?? []));
        }
        foreach (var orphan in lines.Keys) errors.Add($"Pozycje faktury {orphan} nie mają nagłówka faktury w pliku.");
        Control(root, "FakturaCtrl", "LiczbaFaktur", "WartoscFaktur", invoices.Count, invoiceSum, "faktur (P_15)", errors);
        Control(root, "FakturaWierszCtrl", "LiczbaWierszyFaktur", "WartoscWierszyFaktur", lineCount, lineSum, "pozycji (P_11)", errors);
        var taxId = Child(root, "Podmiot1")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "NIP")?.Value.Trim();
        if (invoices.Any(x => x.SellerTaxId is { } seller && Digits(seller) != Digits(taxId)))
            warnings.Add("Na części faktur NIP sprzedawcy różni się od NIP podmiotu pliku.");
        if (errors.Count > 0) return new(null, errors, warnings);
        var created = DateTimeOffset.TryParse(Text(header!, "DataWytworzeniaJPK"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : (DateTimeOffset?)null;
        var purpose = byte.TryParse(Text(header!, "CelZlozenia"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : (byte?)null;
        return new(new JpkFaFile(code, variant, purpose, from.Value, to.Value, taxId, created, invoices), errors, warnings);
    }

    private static void Control(XElement root, string name, string countName, string sumName, int count, decimal sum, string label, List<string> errors)
    {
        var control = Child(root, name);
        if (control is null) { errors.Add($"Brak sumy kontrolnej {label}."); return; }
        if (int.TryParse(Text(control, countName), NumberStyles.Integer, CultureInfo.InvariantCulture, out var expected) is false || expected != count)
            errors.Add($"Liczba {label} ({count}) nie zgadza się z sumą kontrolną ({Text(control, countName)}).");
        if (Number(Text(control, sumName)) is not { } total || total != sum)
            errors.Add($"Suma {label} ({sum.ToString("0.00", CultureInfo.InvariantCulture)}) nie zgadza się z sumą kontrolną ({Text(control, sumName)}).");
    }

    private static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(x => x.Name.LocalName == name);
    private static string? Text(XElement parent, string name) => Child(parent, name)?.Value.Trim() is { Length: > 0 } text ? text : null;
    private static decimal? Number(string? text) => decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) ? v : null;
    private static decimal? Dec(XElement row, string name, List<string> errors, string number)
    {
        var text = Text(row, name);
        if (text is null) return null;
        if (Number(text) is { } value) return value;
        errors.Add($"Faktura {number}: nieprawidłowa liczba w polu {name}.");
        return null;
    }
    private static DateOnly? Date(string? text) => DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;
    internal static string? Digits(string? text) => text is null ? null : new string(text.Where(char.IsAsciiDigit).ToArray());
}

public sealed record JpkFaAddress(string? Street, string? PostalCode, string? City, string? Region = null);

// Reguły zamiany faktury JPK_FA na dokument (ADR-052 pkt 3).
public static class JpkFaMapping
{
    private static readonly HashSet<string> EuPrefixes = new(TaxSchemeSeed.Rules().Where(x => x.VatPrefix != null).Select(x => x.VatPrefix!), StringComparer.Ordinal);

    // VAT → FS; z numerami zaliczek (art. 106f ust. 3) → FRS; ZAL → FZS; KOREKTA → FKS.
    public static string KindSymbol(JpkFaInvoice invoice) => invoice.Kind switch
    {
        "KOREKTA" => "FKS",
        "ZAL" => "FZS",
        _ => invoice.AdvanceNumbers.Count > 0 ? "FRS" : "FS"
    };

    // Klucz nabywcy jak w ADR-051: NIP bez prefiksu dla Polski, VAT UE z prefiksem kraju.
    public static (string Country, string? TaxId, string? VatEuId)? Buyer(JpkFaInvoice invoice)
    {
        var raw = new string((invoice.BuyerNumber ?? "").Where(c => !char.IsWhiteSpace(c) && c is not ('-' or '.')).ToArray()).ToUpperInvariant();
        if (raw.Length == 0 || raw == "BRAK") return null;
        var prefix = invoice.BuyerPrefix;
        if (prefix is null or "PL")
            return ("PL", raw.StartsWith("PL", StringComparison.Ordinal) ? raw[2..] : raw, null);
        var country = prefix == "EL" ? "GR" : prefix;
        if (EuPrefixes.Contains(prefix)) return (country, null, raw.StartsWith(prefix, StringComparison.Ordinal) ? raw : prefix + raw);
        return (country, raw, null);
    }

    private static readonly string[] Voivodeships = ["dolnośląskie", "kujawsko-pomorskie", "lubelskie", "lubuskie", "łódzkie", "małopolskie",
        "mazowieckie", "opolskie", "podkarpackie", "podlaskie", "pomorskie", "śląskie", "świętokrzyskie", "warmińsko-mazurskie",
        "wielkopolskie", "zachodniopomorskie"];
    private static readonly string[] Countries = ["polska", "poland", "pl"];

    // Adres jednym tekstem, np. „ul. Długa 5, 00-001, Miasto, małopolskie, powiat X, Polska” albo
    // „ul. Długa 5 00-001 Miasto małopolskie gmina X”: kod pocztowy NN-NNN rozdziela ulicę z numerem
    // i miejscowość; województwo trafia do regionu, powiat/gmina/poczta i nazwa kraju są pomijane.
    public static JpkFaAddress? Address(string? text)
    {
        var value = Regex.Replace(text ?? "", @"\s+", " ").Trim().Trim(',', ' ');
        if (value.Length == 0) return null;
        var parts = value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries).ToList();
        while (parts.Count > 1 && Countries.Contains(parts[^1].ToLowerInvariant())) parts.RemoveAt(parts.Count - 1);
        value = string.Join(", ", parts);
        var match = Regex.Match(value, @"^(?<street>.*?)[,\s]*(?<code>\d{2}-\d{3})[,\s]*(?<rest>.*)$");
        if (!match.Success) return new(Clip(value, 200), null, null);
        static bool Stop(string word) => Voivodeships.Contains(word.ToLowerInvariant()) || word.ToLowerInvariant() is "powiat" or "gmina" or "poczta" or "woj." or "województwo";
        string? city = null, region = null;
        foreach (var segment in match.Groups["rest"].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var words = segment.Split(' ');
            var stop = Array.FindIndex(words, Stop);
            city ??= string.Join(' ', stop < 0 ? words : words[..stop]) is { Length: > 0 } name ? name : null;
            region ??= words.Select(w => w.ToLowerInvariant()).FirstOrDefault(Voivodeships.Contains);
        }
        return new(Clip(match.Groups["street"].Value.Trim(' ', ','), 200), match.Groups["code"].Value, Clip(city, 150), region);
    }

    // Kod stawki pozycji w słowniku stawek (ADR-049): liczby bez zmian, zw/oo/np wielkimi literami.
    public static string? RateCode(string? rate) => rate?.Trim().ToUpperInvariant() switch
    {
        null or "" => null,
        var r => r
    };

    // Stopka VAT z P_13_x/P_14_x. Pola 4–6 są w schemacie wieloznaczne — rozstrzygamy je stawkami
    // pozycji i prefiksem VAT UE nabywcy (ADR-052 pkt 6.2).
    public static IReadOnlyList<(string Category, string? Rate, decimal Net, decimal? Vat, decimal? VatPln)> Summary(JpkFaInvoice invoice)
    {
        var rates = invoice.Lines.Select(x => RateCode(x.Rate)).OfType<string>().ToHashSet(StringComparer.Ordinal);
        var eu = invoice.BuyerPrefix is { } p && p != "PL";
        var result = new List<(string, string?, decimal, decimal?, decimal?)>();
        void Add(string category, string? rate, string net, string? vat)
        {
            var n = invoice.Amount(net); var v = vat is null ? (decimal?)null : invoice.Amount(vat);
            if (n == 0 && v is null or 0) return;
            result.Add((category, rate, n, v, vat is not null && invoice.Amounts.TryGetValue(vat + "W", out var pln) ? pln : null));
        }
        string Pick(string net, string vat, string main, string other, string mainLabel, string otherLabel)
        {
            if (rates.Contains(other) && !rates.Contains(main)) return otherLabel;
            var n = invoice.Amount(net);
            return n != 0 && Math.Abs(invoice.Amount(vat) / n * 100m - decimal.Parse(other, CultureInfo.InvariantCulture))
                < Math.Abs(invoice.Amount(vat) / n * 100m - decimal.Parse(main, CultureInfo.InvariantCulture)) ? otherLabel : mainLabel;
        }
        Add("KR", Pick("P_13_1", "P_14_1", "23", "22", "23", "22"), "P_13_1", "P_14_1");
        Add("KR", Pick("P_13_2", "P_14_2", "8", "7", "8", "7"), "P_13_2", "P_14_2");
        Add("KR", "5", "P_13_3", "P_14_3");
        if (rates.Contains("OO") || (invoice.Amount("P_13_4") != 0 && invoice.Amount("P_14_4") == 0)) Add("RC", "OO", "P_13_4", "P_14_4");
        else Add("TAXI", "4", "P_13_4", "P_14_4");
        if (invoice.Amount("P_14_5") != 0) Add("OSS", null, "P_13_5", "P_14_5");
        else Add(eu ? "EU_SERV" : "OUTSIDE", "NP", "P_13_5", null);
        Add(eu ? "WDT" : "KR", "0", "P_13_6", null);
        Add("KR", "ZW", "P_13_7", null);
        // Decyzja właściciela 2026-11-30: pola P_13_5–P_13_7 są w schemacie opcjonalne i bywają pomijane
        // (np. JPK_FA(3)), choć pozycje mają stawkę np/0/zw — wtedy wiersz stopki z sumy netto pozycji.
        foreach (var (field, rate, category) in FromLines(eu))
            if (invoice.Amount(field) == 0 && LinesNet(invoice, rate) is var net and not 0)
                result.Add((category, rate, net, null, null));
        return result;
    }

    private static (string Field, string Rate, string Category)[] FromLines(bool eu) =>
        [("P_13_5", "NP", eu ? "EU_SERV" : "OUTSIDE"), ("P_13_6", "0", eu ? "WDT" : "KR"), ("P_13_7", "ZW", "KR")];

    private static decimal LinesNet(JpkFaInvoice invoice, string rate) =>
        invoice.Lines.Where(x => RateCode(x.Rate) == rate).Sum(x => x.Net ?? 0m);

    // Faktury, w których stopka została uzupełniona z pozycji — do ostrzeżenia w podglądzie.
    public static IReadOnlyList<string> SummaryFilledFromLines(JpkFaInvoice invoice) =>
        [.. FromLines(false).Where(x => invoice.Amount(x.Field) == 0 && LinesNet(invoice, x.Rate) != 0).Select(x => x.Rate)];

    // Adnotacje faktury jako opisy dokumentu: kod rodzaju opisu (ADR-049) i wartość.
    public static IReadOnlyList<(string Kind, string Value)> Descriptions(JpkFaInvoice invoice)
    {
        var result = new List<(string, string)>();
        string? T(string field) => invoice.Texts.TryGetValue(field, out var text) ? text : null;
        bool F(string field) => invoice.Flags.Contains(field);
        if (F("P_16")) result.Add(("CASH", "1"));
        if (F("P_17")) result.Add(("SELFBILL", "1"));
        if (F("P_18A")) result.Add(("SPLITPAY", "1"));
        if (F("P_23")) result.Add(("TRIANGULAR", "1"));
        if (F("P_19"))
        {
            if (T("P_19A") is { } a) result.Add(("EXEMPT_ACT", a));
            if (T("P_19B") is { } b) result.Add(("EXEMPT_DIR", b));
            if (T("P_19C") is { } c) result.Add(("EXEMPT_OTHER", c));
            if (T("P_19A") is null && T("P_19B") is null && T("P_19C") is null) result.Add(("DESC", "Zwolnienie z podatku (JPK_FA P_19)"));
        }
        if (F("P_22")) result.Add(("NST", string.Join("; ", new[] { T("P_22A"), T("P_22B"), T("P_22C") }.OfType<string>()) is { Length: > 0 } nst ? nst : "1"));
        if (F("P_18")) result.Add(("DESC", "Odwrotne obciążenie (JPK_FA P_18)"));
        if (F("P_20")) result.Add(("DESC", "Egzekucja (JPK_FA P_20): " + string.Join(", ", new[] { T("P_20A"), T("P_20B") }.OfType<string>())));
        if (F("P_21")) result.Add(("DESC", "Przedstawiciel podatkowy (JPK_FA P_21): " + string.Join(", ", new[] { T("P_21A"), T("P_21B"), T("P_21C") }.OfType<string>())));
        if (F("P_106E_2")) result.Add(("DESC", "Procedura marży — usługi turystyki"));
        if (F("P_106E_3")) result.Add(("DESC", T("P_106E_3A") ?? "Procedura marży"));
        return result;
    }

    public static string Normalize(string? number) => (number ?? "").Replace(" ", "", StringComparison.Ordinal).ToUpperInvariant();
    public static string AddressKey(JpkFaAddress address) => $"{address.Street}|{address.PostalCode}|{address.City}".ToUpperInvariant();
    private static string? Clip(string? value, int length) => string.IsNullOrWhiteSpace(value) ? null : value.Trim()[..Math.Min(value.Trim().Length, length)];
}
