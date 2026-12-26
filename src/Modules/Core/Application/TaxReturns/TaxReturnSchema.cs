using System.Text.RegularExpressions;
using System.Xml;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Pozycja zeznania według wzoru MF. Pattern — klucz pozycji; w tabelach (spółki, darowizny, dzieci) zamiast numeru wiersza ma „[]”.
public sealed record TaxReturnField(string Pattern, JpkSchemaNode Node, string? List, string Position, string Part, string Name, string? Unsupported);

// ADR-103 §3: pozycje zeznania i obsługiwanych załączników odczytane ze schematu MF — nazwy, rodzaje i ograniczenia nie są powielane w kodzie.
// Klucz pozycji to ścieżka w pliku bez „PozycjeSzczegolowe”, z załącznikiem na początku: P_28, PIT/O:P_D[1].P_D5, Podmiot1.OsobaFizyczna.NIP.
public sealed partial class TaxReturnSchema
{
    public const string Business = "PIT/B", Reliefs = "PIT/O", Partnerships = "PIT-28/B", Reasons = "ORD-ZU";
    private static readonly Dictionary<string, string> Attachments = new(StringComparer.Ordinal)
    {
        ["Zalacznik_PIT_B"] = Business,
        ["Zalacznik_PIT_O"] = Reliefs,
        ["Zalacznik_PIT-28_B"] = Partnerships,
        ["Zalacznik_ORD-ZU"] = Reasons
    };

    private static readonly Dictionary<string, Lazy<TaxReturnSchema>> Known = new(StringComparer.Ordinal)
    {
        [TaxReturnForms.LumpSum] = new(() => new(TaxReturnForms.LumpSum, "http://crd.gov.pl/wzor/2026/09/14/14369/", "PIT-28_28.xsd")),
        [TaxReturnForms.Scale] = new(() => new(TaxReturnForms.Scale, "http://crd.gov.pl/wzor/2026/10/13/14405/", "PIT-36_32.xsd")),
        [TaxReturnForms.Linear] = new(() => new(TaxReturnForms.Linear, "http://crd.gov.pl/wzor/2026/09/17/14379/", "PIT-36L_21.xsd"))
    };

    public static TaxReturnSchema For(string form) => Known[form].Value;

    // Kod systemowy z nagłówka pliku: PIT-28 (28), PIT-36 (32), PIT36L (21).
    public static string? FormOf(string? systemCode) => systemCode?.Trim() switch
    {
        "PIT-28 (28)" => TaxReturnForms.LumpSum,
        "PIT-36 (32)" => TaxReturnForms.Scale,
        "PIT36L (21)" => TaxReturnForms.Linear,
        _ => null
    };

    private readonly Dictionary<string, TaxReturnField> _fields;

    private TaxReturnSchema(string form, string space, string file)
    {
        Form = form;
        Schema = JpkSchema.BuiltIn(space, file, "Deklaracja");
        var fields = new List<TaxReturnField>();
        Collect(Schema.Nodes, "", null, fields);
        Fields = [.. fields.Select((x, i) => (Field: x, Order: i)).OrderBy(x => Group(x.Field.Pattern)).ThenBy(x => x.Field.List is null ? Number(x.Field.Position) : ListPlace(fields, x.Field)).ThenBy(x => x.Order).Select(x => x.Field)];
        _fields = Fields.ToDictionary(x => x.Pattern, StringComparer.Ordinal);
    }

    public string Form { get; }
    public JpkSchema Schema { get; }
    // W kolejności formularza: dane podatnika, pozycje według numerów, załączniki.
    public IReadOnlyList<TaxReturnField> Fields { get; }

    public TaxReturnField? Find(string key) => _fields.GetValueOrDefault(Index().Replace(key, "[]"));

    // Numery PESEL (podatnika, małżonka, dzieci) widzi i wpisuje tylko użytkownik z prawem do PESEL.
    public static bool IsPesel(string key) => key.EndsWith("PESEL", StringComparison.Ordinal) || key.StartsWith(Reliefs + ":P_E[", StringComparison.Ordinal) && key.EndsWith(".P_E1", StringComparison.Ordinal);

    [GeneratedRegex(@"\[[1-9][0-9]?\]")]
    private static partial Regex Index();

    // Klucz elementu w pliku; null — załącznik, którego program nie wytwarza.
    internal static string? Key(string parent, JpkSchemaNode node) => node.Name.LocalName switch
    {
        "PozycjeSzczegolowe" => parent,
        "Zalaczniki" => "",
        var name when name.StartsWith("Zalacznik", StringComparison.Ordinal) => Attachments.TryGetValue(name, out var code) ? code + ":" : null,
        var name => parent + (parent.Length == 0 || parent.EndsWith(':') ? "" : ".") + name
    };

    internal static bool IsList(JpkSchemaNode node) => node.Field is { Repeats: true, IsGroup: true } && !node.Name.LocalName.StartsWith("Zalacznik", StringComparison.Ordinal);

    private void Collect(IEnumerable<JpkSchemaNode> nodes, string parent, string? list, List<TaxReturnField> fields)
    {
        foreach (var node in nodes.Where(x => !x.IsAttribute))
        {
            if (Key(parent, node) is not { } key) continue;
            if (IsList(node)) Collect(node.Children, key + "[]", key, fields);
            else if (node.Field.IsGroup) Collect(node.Children, key, list, fields);
            else if (!node.Field.IsAutomatic && key is not ("Pouczenia" or "Oswiadczenie" or "Naglowek.Rok"))
                fields.Add(new(key, node, list, Place(node.Name.LocalName), Part(key), Title(node), Reason(key)));
        }
    }

    // --- Opis pozycji ---

    private static int Group(string key) => key.StartsWith("Naglowek", StringComparison.Ordinal) ? 0 : key.StartsWith("Podmiot1", StringComparison.Ordinal) ? 1
        : key.StartsWith("Podmiot2", StringComparison.Ordinal) ? 2 : key.IndexOf(':') < 0 ? 3 : key.StartsWith(Business, StringComparison.Ordinal) ? 4
        : key.StartsWith(Partnerships, StringComparison.Ordinal) ? 5 : key.StartsWith(Reliefs, StringComparison.Ordinal) ? 6 : 7;

    private static string Place(string name) => name.StartsWith("P_", StringComparison.Ordinal) ? name[2..].Replace('_', '.') : "";

    private static decimal Number(string position) =>
        decimal.TryParse(string.Concat(position.SkipWhile(char.IsLetter).TakeWhile(x => char.IsDigit(x) || x == '.')).TrimEnd('.'), System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : 0;

    // Tabela (np. darowizny) stoi przed pierwszą pozycją, która jest za nią na formularzu.
    private static decimal ListPlace(List<TaxReturnField> fields, TaxReturnField field)
    {
        var list = field.List!;
        var columns = fields.Where(x => x.List == list).Select(x => Number(x.Position)).ToArray();
        var head = list[..(list.IndexOf(':') + 1)];
        return head == Reliefs + ":" ? list.EndsWith("P_D", StringComparison.Ordinal) ? 22.5m : 51.5m : columns.Min() - 0.5m;
    }

    private static readonly Dictionary<string, string> Titles = new(StringComparer.Ordinal)
    {
        ["CelZlozenia"] = "Cel złożenia: 1 — złożenie, 2 — korekta",
        ["KodUrzedu"] = "Urząd skarbowy (kod)",
        ["NIP"] = "NIP",
        ["PESEL"] = "PESEL",
        ["ImiePierwsze"] = "Pierwsze imię",
        ["Nazwisko"] = "Nazwisko",
        ["DataUrodzenia"] = "Data urodzenia",
        ["KodKraju"] = "Kraj",
        ["Wojewodztwo"] = "Województwo",
        ["Powiat"] = "Powiat",
        ["Gmina"] = "Gmina",
        ["Ulica"] = "Ulica",
        ["NrDomu"] = "Nr domu",
        ["NrLokalu"] = "Nr lokalu",
        ["Miejscowosc"] = "Miejscowość",
        ["KodPocztowy"] = "Kod pocztowy"
    };

    private static string Title(JpkSchemaNode node) => Titles.GetValueOrDefault(node.Name.LocalName)
        ?? string.Join(' ', (node.Field.Description ?? node.Name.LocalName).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private string Part(string key)
    {
        if (key.StartsWith("Naglowek", StringComparison.Ordinal)) return "Zeznanie";
        if (key.Contains("AdresZagr", StringComparison.Ordinal)) return key.StartsWith("Podmiot1", StringComparison.Ordinal) ? "Adres za granicą — podatnik" : "Adres za granicą — małżonek";
        if (key.Contains("Adres", StringComparison.Ordinal)) return key.StartsWith("Podmiot1", StringComparison.Ordinal) ? "Adres — podatnik" : "Adres — małżonek";
        if (key.StartsWith("Podmiot1", StringComparison.Ordinal)) return "Podatnik";
        if (key.StartsWith("Podmiot2", StringComparison.Ordinal)) return "Małżonek";
        if (key.IndexOf(':') is > 0 and var at) return "Załącznik " + key[..at];
        var number = Number(Place(key));
        return Parts[Form].Last(x => number >= x.From).Title;
    }

    private static readonly Dictionary<string, (int From, string Title)[]> Parts = new(StringComparer.Ordinal)
    {
        [TaxReturnForms.Linear] =
        [
            (0, "Oświadczenia i wybory"), (22, "Przychody zwolnione"), (28, "Działalność gospodarcza"), (33, "Działy specjalne"), (38, "Odliczenia od dochodu"), (51, "Doliczenia i zmniejszenia straty"),
            (57, "Niezapłacone faktury — strata"), (62, "Niezapłacone faktury — działy specjalne"), (67, "Podstawa obliczenia podatku"), (74, "Obliczenie podatku"), (82, "Podatek a należne zaliczki"),
            (85, "Zaliczki należne i zapłacone"), (138, "Inne podatki"), (145, "Do zapłaty albo nadpłata"), (147, "Ryczałt osób spoza Polski (art. 44 ust. 1b)"), (159, "Odsetki (art. 22e)"),
            (171, "Dochody z art. 45 ust. 3c"), (172, "1,5% podatku dla OPP"), (176, "Kontakt"), (178, "Liczba załączników"), (190, "Rachunek do zwrotu nadpłaty"), (193, "Karta Dużej Rodziny")
        ],
        [TaxReturnForms.Scale] =
        [
            (0, "Sposób opodatkowania"), (36, "Oświadczenia i wybory"), (59, "Przychody zwolnione"), (77, "Podatnik — praca"), (84, "Podatnik — emerytury i renty"), (87, "Podatnik — działalność gospodarcza"),
            (93, "Podatnik — działy specjalne"), (98, "Podatnik — działalność osobista"), (105, "Podatnik — prawa autorskie i inne prawa"), (112, "Podatnik — odpłatne zbycie rzeczy"),
            (116, "Podatnik — działalność nierejestrowana"), (120, "Podatnik — przetworzone produkty"), (124, "Podatnik — inne źródła"), (135, "Podatnik — razem"), (139, "Małżonek — praca"),
            (146, "Małżonek — emerytury i renty"), (149, "Małżonek — działalność gospodarcza"), (155, "Małżonek — działy specjalne"), (160, "Małżonek — działalność osobista"),
            (167, "Małżonek — prawa autorskie i inne prawa"), (174, "Małżonek — odpłatne zbycie rzeczy"), (178, "Małżonek — działalność nierejestrowana"), (182, "Małżonek — przetworzone produkty"),
            (186, "Małżonek — inne źródła"), (197, "Małżonek — razem"), (201, "Dochody małoletnich dzieci"), (205, "Straty i składki"), (212, "Odliczenia od dochodu"), (238, "Doliczenia i zmniejszenia straty"),
            (250, "Niezapłacone faktury — strata z działalności"), (260, "Niezapłacone faktury — strata z działów specjalnych"), (270, "Niezapłacone faktury — strata z przetworzonych produktów"),
            (280, "Podstawa obliczenia podatku"), (295, "Obliczenie podatku"), (307, "Podatek a należne zaliczki"), (310, "Podatnik — zaliczki należne i zapłacone"), (362, "Małżonek — zaliczki należne i zapłacone"),
            (414, "Dodatkowy zwrot ulgi na dzieci"), (419, "Inne podatki"), (433, "Do zapłaty albo nadpłata"), (437, "Ryczałt osób spoza Polski (art. 44 ust. 1b)"), (461, "Odsetki (art. 22e)"),
            (485, "Zaliczki z art. 44 ust. 1a, 1c i 7"), (509, "Dochody z art. 45 ust. 3c"), (510, "1,5% podatku dla OPP"), (514, "Kontakt"), (516, "Liczba załączników"), (536, "Rachunek do zwrotu nadpłaty"),
            (540, "Karta Dużej Rodziny")
        ],
        [TaxReturnForms.LumpSum] =
        [
            (0, "Zeznanie"), (20, "Przychody zwolnione"), (26, "Przychody z własnej działalności"), (36, "Przychody ze spółek"), (46, "Najem prywatny"), (49, "Przetworzone produkty"), (51, "Przychody razem"),
            (64, "Przychody określone przez urząd (art. 17)"), (75, "Udział stawek w przychodach"), (87, "Udział stawek — art. 17"), (97, "Odliczenia od przychodu"), (105, "Składka zdrowotna i terminal"),
            (108, "Podział odliczeń na stawki"), (121, "Podział składki zdrowotnej na stawki"), (131, "Przychody po odliczeniach"), (145, "Niezapłacone faktury — zwiększenia"), (158, "Niezapłacone faktury — zmniejszenia"),
            (171, "Wierzytelności nierozliczone"), (172, "Przychody po zwiększeniach i zmniejszeniach"), (184, "Wierzytelności z poprzednich lat"), (196, "Podstawa obliczenia ryczałtu"), (211, "Ryczałt według stawek"),
            (224, "Obliczenie ryczałtu"), (233, "Zwolnienie z art. 21 ust. 6–13"), (236, "Do zapłaty albo nadpłata"), (239, "Ryczałt należny za miesiące"), (251, "Zawieszenie i sprzedaż majątku"), (253, "1,5% podatku dla OPP"),
            (257, "Kontakt"), (259, "Załączniki"), (266, "Karta Dużej Rodziny i wybory"), (269, "Rachunek do zwrotu nadpłaty")
        ]
    };

    // --- Czego program nie wytwarza (ADR-103 §5) ---

    private sealed record Limit(string Attachment, int[] Positions);

    private static int[] Range(params (int From, int To)[] ranges) => [.. ranges.SelectMany(x => Enumerable.Range(x.From, x.To - x.From + 1))];

    private static readonly Dictionary<string, Limit[]> Limits = new(StringComparer.Ordinal)
    {
        [TaxReturnForms.Linear] =
        [
            new("PIT/Z", [11, 21, 183]), new("PIT/BR", [12, 43, 181]), new("PIT/SE", [20, 144, 188]), new("PIT/DS", [.. Range((33, 37), (54, 54), (56, 56), (62, 66)), 182]), new("PIT/WOT", [48, 189]), new("PIT/ZG", [77, 180]),
            new("PIT/MIT", [.. Range((91, 102), (116, 129)), 138, 187]), new("PIT/IP", [143, 179]), new("PIT/PM", [184]), new("PIT/NZI", [186])
        ],
        [TaxReturnForms.Scale] =
        [
            new("PIT/Z", [.. Range((36, 39), (58, 58)), 92, 154, 527]), new("PIT/BR", [40, 41, 214, 215, 517]), new("PIT/SE", [42, 43, 431, 432, 521]), new("SSE-R", [236, 237, 520]),
            new("PIT/DS", [.. Range((93, 97), (155, 159), (260, 269)), 244, 245, 248, 249, 518]),
            new("drugi PIT/B (działalność małżonka)", [.. Range((149, 153), (362, 367), (380, 392), (407, 413)), 243, 247, 251, 253, 255, 257, 259, 283, 285, 289]),
            new("PIT/M", [.. Range((201, 204)), 524]), new("PIT/WOT", [224, 225, 529]), new("PIT/D", [228, 229, 234, 235, 305, 522, 523, 533, 534, 535]), new("PIT/ZG", [293, 294, 299, 300, 526]),
            new("PIT/MIT", [.. Range((316, 327), (341, 354), (368, 379), (393, 406)), 420, 528]), new("PIT/IP", [429, 430, 519]), new("PIT/PM", [530]), new("PIT/NZI", [531]), new("certyfikat rezydencji", [532])
        ],
        [TaxReturnForms.LumpSum] =
        [
            new("wyliczenie przychodów określonych przez urząd (art. 17)", [.. Range((64, 74), (87, 96)), 120, 130, 143, 156, 169, 182, 195, 208, 223]),
            new("PIT/D", [101, 102, 103, 231, 260, 261, 263, 264, 265]), new("rozliczenie zwolnienia z art. 21 ust. 6–13", [233, 234, 235])
        ]
    };

    private string? Reason(string key)
    {
        if (key.StartsWith(Business, StringComparison.Ordinal) && Number(Place(key[(Business.Length + 1)..])) is >= 26 and <= 29 && !key.Contains("[]", StringComparison.Ordinal))
            return "Tę pozycję wypełnia się z załącznikiem PIT/IP. Program go nie wytwarza — takie zeznanie złóż poza programem.";
        if (key.StartsWith(Partnerships, StringComparison.Ordinal) && Number(Place(key[(key.LastIndexOfAny([':', '.']) + 1)..])) is var x
            && (key.Contains("[]", StringComparison.Ordinal) ? x is >= 20 and <= 28 or >= 39 and <= 47 : x is >= 57 and <= 65))
            return "Przychodów określonych przez urząd (art. 17) program nie rozlicza — takie zeznanie złóż poza programem.";
        if (key.IndexOf(':') >= 0 || !key.StartsWith("P_", StringComparison.Ordinal)) return null;
        var number = (int)Number(Place(key));
        return Limits[Form].FirstOrDefault(l => l.Positions.Contains(number)) is not { } limit ? null
            : limit.Attachment.StartsWith("PIT", StringComparison.Ordinal) || limit.Attachment.StartsWith("SSE", StringComparison.Ordinal)
                ? $"Tę pozycję wypełnia się z załącznikiem {limit.Attachment}. Program go nie wytwarza — takie zeznanie złóż poza programem."
                : $"Potrzebne jest: {limit.Attachment}. Program tego nie obsługuje — takie zeznanie złóż poza programem.";
    }

    // Wartość w zapisie z pliku (kropka, RRRR-MM-DD); null — zgodna ze wzorem, inaczej komunikat.
    public static string? Problem(TaxReturnField field, string value)
    {
        try { field.Node.Type!.Datatype!.ParseValue(value, new NameTable(), null); return null; }
        catch (System.Xml.Schema.XmlSchemaException)
        {
            var info = field.Node.Field;
            return $"Niedozwolona wartość. Wzór przyjmuje: {info.TypeLabel}{(info.Values is { Length: > 0 and <= 10 } values ? $" ({string.Join(", ", values.Select(x => x.Value))})" : info.Rule is { } rule ? $", {rule}" : "")}.";
        }
    }
}
