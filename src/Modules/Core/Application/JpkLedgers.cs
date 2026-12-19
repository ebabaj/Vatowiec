using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-088: pliki JPK_PKPIR, JPK_EWP i JPK_ST — model, budowa XML i kontrola oficjalnym XSD. Bez EF: dane z bazy składa JpkLedgerFileService.
// Adres firmy potrzebują tylko wzory sprzed 2026 r.
public sealed record JpkCompanyAddress(string? CountryCode, string? Region, string? District, string? Commune, string? Street, string? BuildingNo, string? ApartmentNo,
    string? City, string? PostalCode, string? PostOffice);

public sealed record JpkLedgerHead(JpkLedgerForm Form, byte Purpose, DateOnly From, DateOnly To, string? TaxOfficeCode, DateTimeOffset CreatedAt, JpkV7Subject Subject,
    bool CashMethod = false, JpkCompanyAddress? Address = null);

public sealed record JpkKpirRow(int EntryId, int? DocumentId, int Lp, DateOnly? Date, string? ProofNumber, string? KsefNumber, string? CountryCode, string? TaxId, string? Name,
    string? Address, string? Description, decimal? Sales, decimal? OtherRevenue, decimal? PurchaseGoods, decimal? IncidentalCosts, decimal? Salaries, decimal? OtherExpenses,
    decimal? FreeAmount, string? ResearchDescription, decimal? ResearchAmount, string? Notes)
{
    public decimal Revenue => (Sales ?? 0) + (OtherRevenue ?? 0);
    // Wpis bez kontrahenta z natury rzeczy: raport fiskalny, lista płac, ZUS, odpisy (ADR-088 §4.3).
    public bool HasNoCounterparty => string.IsNullOrWhiteSpace(TaxId) && string.IsNullOrWhiteSpace(Name) && string.IsNullOrWhiteSpace(Address);
}

public sealed record JpkKpirFile(JpkLedgerHead Head, JpkLedgerIncome Income, IReadOnlyList<(DateOnly Date, decimal Value)> Inventories, IReadOnlyList<JpkKpirRow> Rows,
    bool AcceptPlaceholders);

public sealed record JpkRevenueRow(int EntryId, int? DocumentId, int Lp, DateOnly? EntryDate, DateOnly? RevenueDate, string? ProofNumber, string? KsefNumber, string? CountryCode,
    string? TaxId, IReadOnlyList<LumpSumAmount> Amounts, string? Notes);

public sealed record JpkRevenueFile(JpkLedgerHead Head, IReadOnlyList<JpkRevenueRow> Rows, IReadOnlyList<JpkAssetRow> Assets);

public sealed record JpkAssetEnd(DateOnly Date, string Reason, string? DocumentNumber, IReadOnlyList<string> KsefNumbers);

public sealed record JpkAssetRow(int AssetId, int Lp, string? InventoryNumber, bool IsIntangible, DateOnly? AcquiredOn, DateOnly? AcceptedOn, string? AcceptanceNumber,
    string? AcquisitionKind, string? DocumentNumber, string? Name, string? Symbol, string Method, decimal? BasicRate, decimal? CorrectedRate, decimal InitialValue, decimal? UpdatedValue,
    decimal YearWriteOffs, decimal WriteOffs, decimal? UpdatedWriteOffs, decimal? ValueChange, JpkAssetEnd? End, bool Reclassified);

public sealed record JpkAssetFile(JpkLedgerHead Head, bool LumpSum, IReadOnlyList<JpkAssetRow> Rows);

public sealed record JpkLedgerBuild(byte[]? Content, XDocument? Document, IReadOnlyList<JpkLedgerRemark> Remarks);

// Schematy MF (Schemas/JPKPD/README.md) i przestrzenie nazw wzorów.
public static class JpkLedgerSchema
{
    private sealed record Source(string Namespace, string Types, string File, Lazy<XmlSchemaSet> Schemas);

    private const string Types2022 = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/01/05/eD/DefinicjeTypy/";
    private const string Types2020 = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2020/03/11/eD/DefinicjeTypy/";
    private const string Types2016 = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2016/01/25/eD/DefinicjeTypy/";

    private static Source New(string ns, string types, string file) =>
        new(ns, types, file, new(() => MfSchemas.Load(ns, file), LazyThreadSafetyMode.ExecutionAndPublication));

    private static readonly Dictionary<string, Source> Sources = new(StringComparer.Ordinal)
    {
        ["JPK_PKPIR (3)"] = New("http://jpk.mf.gov.pl/wzor/2024/10/30/10302/", Types2022, "JPK_PKPIR_3.xsd"),
        ["JPK_PKPIR (2)"] = New("http://jpk.mf.gov.pl/wzor/2016/10/26/10262/", Types2016, "JPK_PKPIR_2.xsd"),
        ["JPK_EWP (4)"] = New("http://jpk.mf.gov.pl/wzor/2024/10/30/10301/", Types2022, "JPK_EWP_4.xsd"),
        ["JPK_EWP (3)"] = New("http://jpk.mf.gov.pl/wzor/2022/02/01/02011/", Types2020, "JPK_EWP_3.xsd"),
        ["JPK_EWP (2)"] = New("http://jpk.mf.gov.pl/wzor/2021/01/25/01251/", Types2020, "JPK_EWP_2.xsd"),
        ["JPK_EWP (1)"] = New("http://jpk.mf.gov.pl/wzor/2016/03/09/03097/", Types2016, "JPK_EWP_1.xsd"),
        ["JPK_ST (1)"] = New("http://jpk.mf.gov.pl/wzor/2024/11/26/11262/", Types2022, "JPK_ST_1.xsd")
    };

    public static XNamespace Namespace(JpkLedgerForm form) => Sources[form.SystemCode].Namespace;
    public static XNamespace Types(JpkLedgerForm form) => Sources[form.SystemCode].Types;
    public static IReadOnlyList<string> Validate(XDocument document, JpkLedgerForm form, int max = 5) =>
        MfSchemas.Validate(document, Sources[form.SystemCode].Schemas.Value, Sources[form.SystemCode].Namespace, form.SystemCode, max);
}

// Części wspólne trzech plików: nagłówek, podatnik, teksty, uwagi.
public static partial class JpkLedgerXml
{
    public const int MaxText = 256;
    public const string Placeholder = "brak";

    [GeneratedRegex(@"^([1-9]((\d[1-9])|([1-9]\d))\d{7}|M\d{9}|[A-Z]{3}\d{7})-(20[2-9][0-9]|2[1-9][0-9]{2}|[3-9][0-9]{3})(0[1-9]|1[0-2])(0[1-9]|[1-2][0-9]|3[0-1])-([0-9A-F]{6})-?([0-9A-F]{6})-([0-9A-F]{2})$")]
    private static partial Regex KsefPattern();

    public static bool IsKsefNumber(string? text) => text is not null && KsefPattern().IsMatch(text.Trim());

    // Tekst w polu pliku: bez zbędnych odstępów, najwyżej 256 znaków (limit wzoru; w księdze zostaje całość).
    public static string Text(string? value)
    {
        var text = Collapse(value);
        if (text.Length <= MaxText) return text;
        var cut = char.IsHighSurrogate(text[MaxText - 1]) ? MaxText - 1 : MaxText;
        return text[..cut].TrimEnd();
    }

    public static string Collapse(string? value) => string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    public static bool IsCut(string? value) => Collapse(value).Length > MaxText;
    public static bool HasForbiddenCharacter(params string?[] values) => values.Any(v => v is not null && !IsXml(v));

    private static bool IsXml(string text)
    {
        try { XmlConvert.VerifyXmlChars(text); return true; }
        catch (XmlException) { return false; }
    }

    public static string Percent(decimal value) => value.ToString("0.##", CultureInfo.InvariantCulture);

    // Numer podatkowy w pliku: polski — same cyfry NIP; z UE — pełny numer z prefiksem (odpowiedź MF nr 153); spoza UE — numer bez kodu kraju,
    // który księga dopisuje z przodu (KpirEntryCalculator.TaxId).
    public static string TaxNumber(string? country, string taxId)
    {
        var number = Collapse(taxId);
        if (country == "PL")
        {
            var digits = number.StartsWith("PL", StringComparison.OrdinalIgnoreCase) ? number[2..] : number;
            return new string([.. digits.Where(x => x is not (' ' or '-'))]);
        }
        var prefix = country == "GR" ? "EL" : country;
        if (prefix is null || TaxSchemeSeed.VatEuPrefixes.Contains(prefix)) return number.Replace(" ", "", StringComparison.Ordinal);
        return number.Length > prefix.Length && number.StartsWith(prefix, StringComparison.Ordinal) ? number[prefix.Length..].Trim() : number;
    }

    public static IEnumerable<string> Errors(JpkLedgerHead head)
    {
        if (head.From > head.To || head.From.Year != head.To.Year) yield return "Okres pliku musi mieścić się w jednym roku.";
        if (head.TaxOfficeCode is not { Length: 4 } office || !office.All(char.IsAsciiDigit)) yield return "Brak kodu urzędu skarbowego (podatek dochodowy) — Ustawienia firmy → Podatki.";
        foreach (var error in JpkSubject.Errors(head.Subject, emailRequired: false)) yield return error;
        if (!head.Form.OnDemandOnly) yield break;
        if (head.Subject.IsNaturalPerson && string.IsNullOrWhiteSpace(head.Subject.FullName)) yield return "Brak nazwy firmy (kontrahent 0).";
        var a = head.Address;
        if (string.IsNullOrWhiteSpace(a?.City)) yield return "Ten wzór wymaga adresu firmy — uzupełnij adres rejestrowy na karcie własnej firmy (miejscowość).";
        if (head.Form.Kind != JpkLedgerKinds.Revenue) yield break;
        if (string.IsNullOrWhiteSpace(a?.BuildingNo) || string.IsNullOrWhiteSpace(a?.PostalCode)) yield return "Ten wzór wymaga numeru domu i kodu pocztowego w adresie rejestrowym firmy.";
        if (a?.CountryCode is not (null or "" or "PL")) yield return "Ten wzór przyjmuje tylko polski adres firmy.";
        if (string.IsNullOrWhiteSpace(a?.Region) || string.IsNullOrWhiteSpace(a?.District) || string.IsNullOrWhiteSpace(a?.Commune)) yield return "Ten wzór wymaga województwa, powiatu i gminy firmy — wpisz je w danych pliku.";
        if (head.Form.Variant == 1 && string.IsNullOrWhiteSpace(a?.PostOffice)) yield return "Ten wzór wymaga nazwy poczty — wpisz ją w danych pliku.";
    }

    public static XElement Root(JpkLedgerHead head)
    {
        var form = head.Form;
        XNamespace t = JpkLedgerSchema.Namespace(form), types = JpkLedgerSchema.Types(form);
        var header = new XElement(t + "Naglowek",
            new XElement(t + "KodFormularza", new XAttribute("kodSystemowy", form.SystemCode), new XAttribute("wersjaSchemy", form.SchemaVersion), form.Kind),
            new XElement(t + "WariantFormularza", form.Variant),
            new XElement(t + "CelZlozenia", head.Purpose),
            new XElement(t + "DataWytworzeniaJPK", head.CreatedAt.ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)),
            new XElement(t + "DataOd", JpkSubject.Date(head.From)), new XElement(t + "DataDo", JpkSubject.Date(head.To)),
            form.OnDemandOnly ? new XElement(t + "DomyslnyKodWaluty", "PLN") : null,
            new XElement(t + "KodUrzedu", head.TaxOfficeCode));
        var subject = form.OnDemandOnly
            ? new XElement(t + "Podmiot1",
                new XElement(t + "IdentyfikatorPodmiotu", new XElement(types + "NIP", head.Subject.TaxId), new XElement(types + "PelnaNazwa", Collapse(head.Subject.FullName))),
                Address(head, t, types))
            : new XElement(t + "Podmiot1", new XAttribute("rola", "Podatnik"), JpkSubject.Element(t, types, head.Subject),
                head.CashMethod && form.Kind != JpkLedgerKinds.Assets ? new XElement(t + "Kasowy_PIT", 1) : null);
        // Przestrzeń nazw wzoru jako domyślna, typy MF z prefiksem etd — jak w plikach JPK_V7 przyjmowanych przez MF.
        return new XElement(t + "JPK", new XAttribute("xmlns", t.NamespaceName), new XAttribute(XNamespace.Xmlns + "etd", types.NamespaceName), header, subject);
    }

    // Adres w księdze ma typ z wzoru, w ewidencji przychodów — typ MF (inna przestrzeń nazw).
    private static XElement Address(JpkLedgerHead head, XNamespace t, XNamespace types)
    {
        var a = head.Address!;
        var ns = head.Form.Kind == JpkLedgerKinds.Kpir ? t : types;
        XElement? Optional(string name, string? value) => string.IsNullOrWhiteSpace(value) ? null : new XElement(ns + name, Collapse(value));
        return new XElement(t + "AdresPodmiotu", new XElement(ns + "KodKraju", string.IsNullOrWhiteSpace(a.CountryCode) ? "PL" : a.CountryCode),
            Optional("Wojewodztwo", a.Region), Optional("Powiat", a.District), Optional("Gmina", a.Commune), Optional("Ulica", a.Street), Optional("NrDomu", a.BuildingNo),
            Optional("NrLokalu", a.ApartmentNo), Optional("Miejscowosc", a.City), Optional("KodPocztowy", a.PostalCode),
            head.Form.SystemCode == "JPK_EWP (1)" ? Optional("Poczta", a.PostOffice) : null);
    }

    // Wskazanie wpisu w uwagach: „Lp. 12, FV 5/2026”.
    public static string Subject(int lp, string? proof) => string.IsNullOrWhiteSpace(proof) ? $"Lp. {lp}" : $"Lp. {lp}, {Collapse(proof)}";

    public static JpkLedgerRemark Blocking(string text) => new(JpkLedgerRemarkKinds.Blocking, text);

    public static JpkLedgerBuild Finish(JpkLedgerForm form, XElement root, IReadOnlyList<JpkLedgerRemark> remarks)
    {
        var document = new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
        var schema = JpkLedgerSchema.Validate(document, form);
        return schema.Count > 0 ? new(null, null, [.. remarks, .. schema.Select(Blocking)]) : new(JpkPackageBuilder.Serialize(document), document, remarks);
    }
}
