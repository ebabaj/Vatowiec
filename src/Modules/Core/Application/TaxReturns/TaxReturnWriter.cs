using System.Globalization;
using System.Xml.Linq;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record TaxReturnBuild(byte[]? Content, IReadOnlyList<string> Errors, IReadOnlySet<string> Missing);

// ADR-103 §3: plik zeznania (e-Deklaracja) z arkusza, w kolejności schematu MF. Brakującej kwoty, którą podaje użytkownik, program nie zastępuje
// zerem — zapisuje ją jako brak; zero dopisuje tylko pozycji wyliczonej albo pochodzącej z ksiąg, gdy wymaga jej grupa pól.
public static class TaxReturnWriter
{
    private sealed class State(TaxReturnSheet sheet)
    {
        public TaxReturnSheet Sheet { get; } = sheet;
        public List<string> Errors { get; } = [];
        public HashSet<string> Missing { get; } = new(sheet.Missing, StringComparer.Ordinal);
    }

    public static TaxReturnBuild Build(TaxReturnSheet sheet, int year)
    {
        var (schema, state) = (sheet.Schema.Schema, new State(sheet));
        XNamespace space = schema.Info.Namespace;
        var root = new XElement(space + "Deklaracja", new XAttribute("xmlns", space.NamespaceName),
            schema.Prefixes.Select(x => new XAttribute(XNamespace.Xmlns + x.Prefix, x.Namespace)));
        foreach (var node in schema.Nodes) if (Element(node, "", state, year, node.Field.Required) is { } child) root.Add(child);
        if (state.Errors.Count > 0) return new(null, state.Errors, state.Missing);
        // Deklarujemy tylko używane przestrzenie nazw — załączników, których nie ma, plik nie wymienia.
        var used = root.DescendantsAndSelf().Select(x => x.Name.NamespaceName).ToHashSet(StringComparer.Ordinal);
        root.Attributes().Where(x => x.IsNamespaceDeclaration && x.Name.LocalName != "xmlns" && !used.Contains(x.Value)).Remove();
        var document = new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
        var problems = schema.Validate(document);
        return problems.Count > 0 ? new(null, problems, state.Missing) : new(JpkPackageBuilder.Serialize(document), [], state.Missing);
    }

    private static string? Value(JpkSchemaNode node, string key, State state, int year) => key switch
    {
        "Naglowek.Rok" => year.ToString(CultureInfo.InvariantCulture),
        "Pouczenia" or "Oswiadczenie" => "1",
        _ => node.Field.IsAutomatic ? node.Field.Fixed : state.Sheet.Value(key)
    };

    // Czy element ma w pliku powstać: ma własną wartość albo ma ją coś w środku (sam nagłówek załącznika nie wystarcza).
    private static bool HasContent(JpkSchemaNode node, string parent, State state)
    {
        if (TaxReturnSchema.Key(parent, node) is not { } key) return false;
        if (!node.Field.IsGroup) return !node.Field.IsAutomatic && state.Sheet.Value(key) is not null;
        return TaxReturnSchema.IsList(node) ? state.Sheet.Rows(key).Length > 0 : node.Children.Any(x => !x.IsAttribute && HasContent(x, key, state));
    }

    private static IEnumerable<XObject> Fixed(JpkSchemaNode node) =>
        node.Children.Where(x => x.IsAttribute && x.Field.Fixed is not null).Select(x => new XAttribute(x.Name, x.Field.Fixed!));

    private static XElement? Element(JpkSchemaNode node, string parent, State state, int year, bool required)
    {
        if (TaxReturnSchema.Key(parent, node) is not { } key) return null;
        if (node.Field.IsGroup)
        {
            if (!required && !HasContent(node, parent, state)) return null;
            var group = new XElement(node.Name, Fixed(node));
            Children(node, key, group, state, year);
            return group;
        }
        var value = Value(node, key, state, year);
        if (value is null && required) value = Lack(node, key, state);
        return value is null ? null : new XElement(node.Name, Fixed(node), value);
    }

    private static void Children(JpkSchemaNode node, string key, XElement parent, State state, int year)
    {
        var children = node.Children.Where(x => !x.IsAttribute).ToArray();
        // Grupy nieobowiązkowe, w których coś jest: ich pola wymagane muszą być wszystkie.
        var groups = children.Where(x => x.Together is not null && HasContent(x, key, state)).Select(x => x.Together).ToHashSet();
        foreach (var child in children)
        {
            if (TaxReturnSchema.IsList(child))
            {
                var list = TaxReturnSchema.Key(key, child)!;
                foreach (var row in state.Sheet.Rows(list))
                {
                    var item = new XElement(child.Name, Fixed(child));
                    Children(child, $"{list}[{row}]", item, state, year);
                    parent.Add(item);
                }
                if (child.Field.Required && state.Sheet.Rows(list).Length == 0) state.Errors.Add($"Wypełnij tabelę „{child.Field.Description ?? list}”.");
            }
            else if (Element(child, key, state, year, child.Field.Required || (child.Together is { } together && groups.Contains(together))) is { } element) parent.Add(element);
        }
        foreach (var choice in children.Where(x => x.Field.Choice is not null).GroupBy(x => x.Field.Choice))
            if (choice.All(x => x.Name.LocalName is "NIP" or "PESEL" or "AdresPol" or "AdresZagr") && !choice.Any(x => HasContent(x, key, state)))
            {
                foreach (var x in choice.Take(1)) state.Missing.Add(TaxReturnSchema.Key(key, x)!);
                state.Errors.Add(key.Contains("Adres", StringComparison.Ordinal) ? $"Podaj adres zamieszkania ({(key.StartsWith("Podmiot1", StringComparison.Ordinal) ? "podatnik" : "małżonek")})."
                    : $"Podaj NIP albo PESEL ({(key.Contains("Podmiot1", StringComparison.Ordinal) ? "podatnik" : "małżonek")}).");
            }
    }

    private static string? Lack(JpkSchemaNode node, string key, State state)
    {
        var sheet = state.Sheet;
        if (node.Field.Type is JpkFieldType.Number or JpkFieldType.Integer && sheet.HasProgramSource(key)) return node.Field.Type == JpkFieldType.Integer ? "0" : "0.00";
        state.Missing.Add(key);
        if (sheet.Note(key) is null || sheet.Errors.Count == 0)
            state.Errors.Add($"Podaj pozycję {sheet.Label(key)}{(node.Field.Type is JpkFieldType.Number or JpkFieldType.Integer && node.Field.Values is null ? " (jeżeli nie ma kwoty, wpisz 0)" : "")}.");
        return null;
    }

    // Zeznanie PIT (także nieobsługiwanego wzoru) — inne e-Deklaracje rozpoznaje EuSummaryFile.
    public static bool IsReturn(XDocument document) =>
        MfXml.Child(document.Root!, "Naglowek") is { } header && MfXml.Child(header, "KodFormularza")?.Attribute("kodSystemowy")?.Value.Trim().StartsWith("PIT", StringComparison.Ordinal) == true;

    // Czy plik zeznania zawiera numer PESEL (podatnika, małżonka, dziecka) — odczyt tylko z prawem do PESEL.
    public static bool HasPesel(XDocument document) => IsReturn(document) && document.Descendants().Any(x => x.Name.LocalName == "PESEL"
        || x.Name.LocalName == "P_E1" && x.Ancestors().Any(a => a.Name.LocalName == "Zalacznik_PIT_O"));

    // Dane do tabeli deklaracji (ADR-072 §2.4): rok, podatnik, kwota do zapłaty i nadpłata.
    public static JpkDeclarationReadResult ReadInfo(XDocument document)
    {
        var root = document.Root!;
        if (MfXml.Child(root, "Naglowek") is not { } header || TaxReturnSchema.FormOf(MfXml.Child(header, "KodFormularza")?.Attribute("kodSystemowy")?.Value) is not { } form)
            return new(null, ["Obsługiwane są zeznania PIT-28 (28), PIT-36 (32) i PIT-36L (21)."]);
        if (MfXml.Int(MfXml.Text(header, "Rok")) is not (>= 2000 and <= 9998 and var year)) return new(null, ["Nagłówek nie zawiera poprawnego roku."]);
        var positions = MfXml.Child(root, "PozycjeSzczegolowe");
        decimal? Amount(params string[] names) => positions is null ? null : names.Select(x => MfXml.Number(MfXml.Text(positions, x))).FirstOrDefault(x => x is not null);
        // PIT-36: z dodatkowym zwrotem ulgi na dzieci liczą się pozycje 434 i 436.
        var (due, surplus) = form switch
        {
            TaxReturnForms.LumpSum => (Amount("P_237"), Amount("P_238")),
            TaxReturnForms.Linear => (Amount("P_145"), Amount("P_146")),
            _ => (Amount("P_434", "P_433"), Amount("P_436", "P_435"))
        };
        var taxId = MfXml.Child(root, "Podmiot1")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "NIP")?.Value.Trim();
        return new(new JpkDeclarationInfo(form, MfXml.Text(header, "WariantFormularza"), (byte?)MfXml.Int(MfXml.Text(header, "CelZlozenia")), TaxReturnForms.Period(year),
            string.IsNullOrEmpty(taxId) ? null : taxId, MfXml.Text(header, "KodUrzedu"), null, null, false, null, due, surplus, null), []);
    }
}
