using System.Xml.Linq;
using System.Xml.Schema;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Application.MfXml;

namespace Vatowiec.Core.Application;

// Treść złożonego pliku: VAT-UE ma tylko „jest”. HasCallOff — część F (magazyn call-off stock), której program nie obsługuje.
public sealed record EuSummaryContent(string Form, IReadOnlyList<EuSummaryChange> Changes, bool HasCallOff);

public sealed record EuSummaryBuild(XDocument? Document, byte[]? Content, IReadOnlyList<string> Errors);

// ADR-096 §1, §3 pkt 4: plik VAT-UE(5) i VAT-UEK(5). To e-Deklaracja, a nie JPK, dlatego nie powstaje z definicji plików JPK (ADR-089):
// ma inny element główny, inną bramkę i grupy „było/jest” wyliczane z poprzednich plików.
public static class EuSummaryFile
{
    private static readonly XNamespace Types = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2020/03/11/eD/DefinicjeTypy/";
    private const string SummaryNamespace = "http://crd.gov.pl/wzor/2021/01/12/10293/", CorrectionNamespace = "http://crd.gov.pl/wzor/2021/01/26/10316/";
    // Skrót części w nazwach pól: P_Da (VAT-UE), P_DBa i P_DJa (VAT-UEK).
    private static readonly (string Part, string Group, string Letter)[] Groups =
        [(EuSummaryParts.Supply, "Grupa1", "D"), (EuSummaryParts.Acquisition, "Grupa2", "N"), (EuSummaryParts.Service, "Grupa3", "U")];

    private static readonly Lazy<XmlSchemaSet> SummarySchema = new(() => MfSchemas.Load(SummaryNamespace, "VAT-UE_5.xsd"));
    private static readonly Lazy<XmlSchemaSet> CorrectionSchema = new(() => MfSchemas.Load(CorrectionNamespace, "VAT-UEK_5.xsd"));

    public static string? FormOf(string? systemCode) => systemCode?.Trim() switch
    {
        "VAT-UE (5)" => EuSummaryForms.Summary,
        "VATUEK (5)" => EuSummaryForms.Correction,
        _ => null
    };

    public static EuSummaryBuild Build(string form, int period, string? taxOfficeCode, JpkV7Subject subject, IReadOnlyList<EuSummaryChange> changes)
    {
        // E-maila i telefonu we wzorze nie ma, więc ich braki nie wstrzymują pliku.
        var errors = JpkSubject.Errors(subject with { Email = null, Phone = null }, emailRequired: false);
        if (!EuSummaryForms.Covers(period)) errors.Add($"Program ma wzór {form} ({EuSummaryForms.Variant}) za miesiące od 01.2021 do 06.2028.");
        if (string.IsNullOrWhiteSpace(taxOfficeCode)) errors.Add("Firma nie ma urzędu skarbowego dla VAT (Ustawienia firmy → Podatki).");
        if (changes.Count == 0) errors.Add("Nie ma pozycji do wykazania.");
        if (errors.Count > 0) return new(null, null, errors);
        var correction = form == EuSummaryForms.Correction;
        XNamespace t = correction ? CorrectionNamespace : SummaryNamespace;
        var person = subject.IsNaturalPerson
            ? new XElement(Types + "OsobaFizyczna", new XElement(Types + "NIP", subject.TaxId), new XElement(Types + "ImiePierwsze", subject.FirstName!.Trim()),
                new XElement(Types + "Nazwisko", subject.LastName!.Trim()), new XElement(Types + "DataUrodzenia", JpkSubject.Date(subject.BirthDate!.Value)))
            : new XElement(Types + "OsobaNiefizyczna", new XElement(Types + "NIP", subject.TaxId), new XElement(Types + "PelnaNazwa", subject.FullName!.Trim()));

        IEnumerable<XElement> Half(string prefix, EuSummaryKey key, long? amount) => amount is not { } value ? [] :
            [new(t + (prefix + "a"), key.Country), new(t + (prefix + "b"), key.Number), new(t + (prefix + "c"), value),
                .. key.Part == EuSummaryParts.Service ? Array.Empty<XElement>() : [new(t + (prefix + "d"), key.IsTriangular ? 2 : 1)]];

        var positions = new XElement(t + "PozycjeSzczegolowe", Groups.SelectMany(g => changes.Where(x => x.Key.Part == g.Part).OrderBy(x => x.Key).Select(x => new XElement(t + g.Group,
            correction ? Half($"P_{g.Letter}B", x.Key, x.Was).Concat(Half($"P_{g.Letter}J", x.Key, x.Now)) : Half($"P_{g.Letter}", x.Key, x.Now)))));
        var document = new XDocument(new XDeclaration("1.0", "UTF-8", null), new XElement(t + "Deklaracja",
            new XAttribute("xmlns", t.NamespaceName), new XAttribute(XNamespace.Xmlns + "etd", Types.NamespaceName),
            new XElement(t + "Naglowek",
                new XElement(t + "KodFormularza", new XAttribute("kodSystemowy", correction ? "VATUEK (5)" : "VAT-UE (5)"), new XAttribute("wersjaSchemy", correction ? "2-1E" : "2-0E"), form),
                new XElement(t + "WariantFormularza", EuSummaryForms.Variant), new XElement(t + "Rok", period / 100), new XElement(t + "Miesiac", period % 100),
                new XElement(t + "CelZlozenia", 1), new XElement(t + "KodUrzedu", taxOfficeCode)),
            new XElement(t + "Podmiot1", new XAttribute("rola", "Podatnik"), person), positions, new XElement(t + "Pouczenie", 1)));
        var problems = Validate(form, document);
        return problems.Count > 0 ? new(null, null, problems) : new(document, JpkPackageBuilder.Serialize(document), []);
    }

    public static IReadOnlyList<string> Validate(string form, XDocument document) => form == EuSummaryForms.Correction
        ? MfSchemas.Validate(document, CorrectionSchema.Value, CorrectionNamespace, "VAT-UEK(5)")
        : MfSchemas.Validate(document, SummarySchema.Value, SummaryNamespace, "VAT-UE(5)");

    // Odczyt pozycji pliku złożonego wcześniej, także w innym programie. null — to nie jest VAT-UE(5) ani VAT-UEK(5) zgodny ze wzorem.
    public static EuSummaryContent? Read(XDocument document)
    {
        if (document.Root is not { } root || Child(root, "Naglowek") is not { } header || Child(header, "KodFormularza") is not { } code) return null;
        if (FormOf(code.Attribute("kodSystemowy")?.Value) is not { } form || Validate(form, document).Count > 0) return null;
        var positions = Child(root, "PozycjeSzczegolowe")!;
        var changes = new Dictionary<EuSummaryKey, EuSummaryChange>();
        foreach (var (part, group, letter) in Groups)
            foreach (var element in positions.Elements().Where(x => x.Name.LocalName == group))
            {
                (EuSummaryKey Key, long Amount)? Half(string prefix) => Text(element, prefix + "a") is not { } country ? null
                    : (new(part, country, Text(element, prefix + "b")!, Text(element, prefix + "d") == "2"), (long)Number(Text(element, prefix + "c"))!.Value);
                void Put((EuSummaryKey Key, long Amount)? half, bool was)
                {
                    if (half is not { } x) return;
                    var known = changes.GetValueOrDefault(x.Key) ?? new EuSummaryChange(x.Key, null, null);
                    changes[x.Key] = was ? known with { Was = x.Amount } : known with { Now = x.Amount };
                }
                // Korekta numeru albo znacznika ma w jednej grupie różne pozycje w „było” i „jest” — każda połowa trafia do swojej pozycji.
                if (form == EuSummaryForms.Correction) { Put(Half($"P_{letter}B"), true); Put(Half($"P_{letter}J"), false); }
                else Put(Half($"P_{letter}"), false);
            }
        return new(form, [.. changes.Values.OrderBy(x => x.Key)], positions.Elements().Any(x => x.Name.LocalName == "Grupa4"));
    }

    // Dane do tabeli deklaracji (ADR-072 §2.4) — nagłówek i NIP.
    public static JpkDeclarationReadResult ReadInfo(XDocument document)
    {
        var root = document.Root!;
        var header = Child(root, "Naglowek");
        if (header is null || FormOf(Child(header, "KodFormularza")?.Attribute("kodSystemowy")?.Value) is not { } form)
            return new(null, ["Z e-Deklaracji obsługiwane są tylko pliki VAT-UE (5) i VAT-UEK (5)."]);
        var (year, month) = (Int(Text(header, "Rok")), Int(Text(header, "Miesiac")));
        if (year is not (>= 2000 and <= 9999) || month is not (>= 1 and <= 12)) return new(null, ["Nagłówek nie zawiera poprawnego okresu (rok i miesiąc)."]);
        var taxId = Child(root, "Podmiot1")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "NIP")?.Value.Trim();
        return new(new JpkDeclarationInfo(form, Text(header, "WariantFormularza"), (byte?)Int(Text(header, "CelZlozenia")), year * 100 + month,
            string.IsNullOrEmpty(taxId) ? null : taxId, Text(header, "KodUrzedu"), null, null, false, null, null, null, null), []);
    }
}
