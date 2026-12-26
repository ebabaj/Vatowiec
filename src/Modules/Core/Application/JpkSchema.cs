using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed class JpkSchemaException(string message) : Exception(message);

// Element albo atrybut wzoru w kolejności ze schematu. Type — typ wartości, gdy element ją ma (element z atrybutami ma i wartość, i Children).
// Together — nieobowiązkowa grupa pól, w której to pole jest wymagane: podane jedno pole grupy wymaga pozostałych.
public sealed record JpkSchemaNode(JpkSchemaField Field, XName Name, bool IsAttribute, XmlSchemaSimpleType? Type, JpkSchemaNode[] Children, string? Together = null);

// ADR-089: schemat pliku JPK — pola z opisami MF i kontrola gotowego pliku. Schemat wczytany przez administratora to obcy plik:
// bez DTD, bez sieci, z limitem rozmiaru; brakujące schematy typów wymienia komunikat z ich adresem.
public sealed class JpkSchema
{
    public const int MaxBytes = 5_000_000;
    public const int MaxFields = 5_000;
    private const int MaxDepth = 24;

    private readonly XmlSchemaSet _set;

    private JpkSchema(XmlSchemaSet set, JpkSchemaInfo info, JpkSchemaNode[] nodes, (string Prefix, string Namespace)[] prefixes) =>
        (_set, Info, Nodes, Prefixes) = (set, info, nodes, prefixes);

    public JpkSchemaInfo Info { get; }
    public JpkSchemaNode[] Nodes { get; }
    // Przestrzenie nazw typów MF użyte w polach, z prefiksem ze schematu (np. etd).
    public (string Prefix, string Namespace)[] Prefixes { get; }

    public IReadOnlyList<string> Validate(XDocument document, int max = 5) => MfSchemas.Validate(document, _set, Info.Namespace, Info.SystemCode, max);

    // --- Wczytanie ---

    // Root — element główny wzoru; e-Deklaracje (ADR-103) mają „Deklaracja” zamiast „JPK”.
    public static JpkSchema BuiltIn(string targetNamespace, string file, string root = "JPK") => From(MfSchemas.Load(targetNamespace, file), targetNamespace, root);

    // Pliki wczytane przez administratora: wzór i schematy, do których się odwołuje. Schematów typów znanych programowi nie trzeba wczytywać.
    public static JpkSchema Load(byte[] main, IReadOnlyDictionary<string, byte[]> others)
    {
        if (main.Length + others.Values.Sum(x => (long)x.Length) > MaxBytes) throw new JpkSchemaException("Pliki schematu są za duże (razem najwyżej 5 MB).");
        var target = Parse(main, "wzór").Attribute("targetNamespace")?.Value;
        if (string.IsNullOrWhiteSpace(target)) throw new JpkSchemaException("Schemat nie ma przestrzeni nazw (targetNamespace) — to nie jest wzór pliku JPK.");
        var files = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, content) in others) files[FileName(name)] = content;
        var missing = new SortedDictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var done = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var queue = new Queue<(byte[] Content, string Name)>([(main, "wzór")]);
        while (queue.TryDequeue(out var item))
        {
            foreach (var reference in Parse(item.Content, item.Name).Elements().Where(x => x.Name.NamespaceName == XmlSchema.Namespace && x.Name.LocalName is "import" or "include" or "redefine"))
            {
                if (reference.Attribute("schemaLocation")?.Value is not { Length: > 0 } location) continue;
                var name = FileName(location);
                if (!done.Add(name)) continue;
                if (files.TryGetValue(name, out var content) || MfSchemas.TryRead(name, out content)) { files[name] = content; queue.Enqueue((content, name)); }
                else missing[name] = location;
            }
        }
        if (missing.Count > 0)
            throw new JpkSchemaException("Wzór odwołuje się do plików, których program nie ma. Pobierz je ze strony Ministerstwa Finansów i wczytaj razem ze wzorem: "
                + string.Join("; ", missing.Select(x => $"{x.Key} — {x.Value}")) + ".");
        try { return From(MfSchemas.Load(target, main, files), target); }
        catch (XmlSchemaException error) { throw new JpkSchemaException($"Schemat jest niepoprawny (wiersz {error.LineNumber}): {error.Message}"); }
    }

    private static string FileName(string path) => path[(path.LastIndexOfAny(['/', '\\']) + 1)..];

    private static XElement Parse(byte[] content, string name)
    {
        try
        {
            using var stream = new MemoryStream(content, false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            return XDocument.Load(reader).Root is { } root && root.Name == XName.Get("schema", XmlSchema.Namespace) ? root
                : throw new JpkSchemaException($"To nie jest plik schematu XSD: {name}.");
        }
        catch (XmlException error) { throw new JpkSchemaException($"Plik {name} nie jest poprawnym XML (wiersz {error.LineNumber}): {error.Message}"); }
    }

    // --- Pola ---

    private static JpkSchema From(XmlSchemaSet set, string target, string main = "JPK")
    {
        if (set.GlobalElements[new XmlQualifiedName(main, target)] is not XmlSchemaElement { ElementSchemaType: XmlSchemaComplexType type } root)
            throw new JpkSchemaException($"Schemat nie opisuje elementu {main} — to nie jest wzór pliku JPK.");
        var reader = new Reader();
        var nodes = reader.Children(type, "", 0);
        JpkSchemaNode? Find(string path) => path.Split('/').Aggregate((JpkSchemaNode?)null, (parent, name) =>
            (parent is null ? nodes : parent.Children).FirstOrDefault(x => x.Field.Name == name) ?? (parent is null ? null : new(parent.Field, "brak", false, null, [])));
        string? Fixed(string path) => Find(path) is { } node && node.Field.Path == path ? node.Field.Fixed : null;
        var (code, system, version, variant) = (Fixed("Naglowek/KodFormularza"), Fixed("Naglowek/KodFormularza/@kodSystemowy"), Fixed("Naglowek/KodFormularza/@wersjaSchemy"),
            Fixed("Naglowek/WariantFormularza"));
        if (code is null || system is null || version is null || variant is null)
            throw new JpkSchemaException("Nagłówek wzoru nie podaje kodu formularza, kodu systemowego, wersji schematu albo wariantu.");
        var fields = new List<JpkSchemaField>();
        void Collect(IEnumerable<JpkSchemaNode> items) { foreach (var x in items) { fields.Add(x.Field); Collect(x.Children); } }
        Collect(nodes);
        var used = reader.Namespaces.Where(x => x.Length > 0 && x != target).ToArray();
        var declared = set.Schemas(target).Cast<XmlSchema>().SelectMany(x => x.Namespaces.ToArray()).Where(x => x.Name.Length > 0).ToArray();
        var prefixes = used.Select((x, i) => (declared.FirstOrDefault(d => d.Namespace == x)?.Name ?? $"n{i + 1}", x)).ToArray();
        return new(set, new(code, system, version, variant, target, Documentation(root), [.. fields], [.. reader.Warnings]), nodes, prefixes);
    }

    private static string? Documentation(XmlSchemaAnnotated? item) =>
        item?.Annotation?.Items.OfType<XmlSchemaDocumentation>().SelectMany(x => x.Markup ?? []).Select(x => x?.InnerText.Trim()).FirstOrDefault(x => !string.IsNullOrEmpty(x));

    private sealed class Reader
    {
        private int _count, _choices, _groups;
        public HashSet<string> Namespaces { get; } = new(StringComparer.Ordinal);
        public List<string> Warnings { get; } = [];

        public JpkSchemaNode[] Children(XmlSchemaComplexType type, string path, int depth)
        {
            if (depth > MaxDepth) throw new JpkSchemaException($"Wzór ma zbyt głęboko zagnieżdżone elementy ({path}).");
            var nodes = new List<JpkSchemaNode>();
            foreach (var attribute in type.AttributeUses.Values.Cast<XmlSchemaAttribute>().Where(x => x.Use != XmlSchemaUse.Prohibited))
            {
                var name = XName.Get(attribute.QualifiedName.Name, attribute.QualifiedName.Namespace);
                nodes.Add(new(Field($"{path}/@{name.LocalName}".TrimStart('/'), Documentation(attribute), attribute.AttributeSchemaType, attribute.Use == XmlSchemaUse.Required, false, null,
                    attribute.FixedValue), name, true, attribute.AttributeSchemaType, []));
            }
            Particle(type.ContentTypeParticle, path, depth, true, false, null, null, nodes);
            return [.. nodes];
        }

        private void Particle(XmlSchemaParticle particle, string path, int depth, bool required, bool repeats, string? choice, string? together, List<JpkSchemaNode> nodes)
        {
            // Grupa nieobowiązkowa albo jeden z wariantów wyboru: pola w niej wymagane trzeba podać razem.
            if (particle is XmlSchemaSequence && (particle.MinOccurs == 0 || together == "")) together = $"{path}+{++_groups}";
            else if (particle.MinOccurs == 0 || together == "") together = null;
            required &= particle.MinOccurs > 0;
            repeats |= particle.MaxOccurs > 1;
            switch (particle)
            {
                case XmlSchemaElement element: Element(element, path, depth, required, repeats, choice, together, nodes); break;
                case XmlSchemaChoice group:
                    var mark = $"{path}#{++_choices}";
                    foreach (var item in group.Items.Cast<XmlSchemaParticle>()) Particle(item, path, depth, false, repeats, choice ?? mark, "", nodes);
                    break;
                case XmlSchemaGroupBase group:
                    if (particle.MaxOccurs > 1 && group.Items.Count > 1) Warnings.Add($"Wzór powtarza grupę pól w „{path}” — program ułoży każde pole osobno. Sprawdź próbny plik.");
                    foreach (var item in group.Items.Cast<XmlSchemaParticle>()) Particle(item, path, depth, required, repeats, choice, together, nodes);
                    break;
                case XmlSchemaAny: Warnings.Add($"Wzór dopuszcza dowolne elementy w „{path}” — program ich nie wytworzy."); break;
            }
        }

        private void Element(XmlSchemaElement element, string path, int depth, bool required, bool repeats, string? choice, string? together, List<JpkSchemaNode> nodes)
        {
            if (++_count > MaxFields) throw new JpkSchemaException($"Wzór ma więcej niż {MaxFields} pól.");
            var name = XName.Get(element.QualifiedName.Name, element.QualifiedName.Namespace);
            if (nodes.Exists(x => !x.IsAttribute && x.Name == name))
            {
                Warnings.Add($"Element „{path}/{name.LocalName}” występuje we wzorze w kilku miejscach — program użyje pierwszego.");
                return;
            }
            Namespaces.Add(name.NamespaceName);
            var own = $"{path}/{name.LocalName}".TrimStart('/');
            var simple = element.ElementSchemaType as XmlSchemaSimpleType;
            JpkSchemaNode[] children = [];
            var text = Documentation(element) ?? Documentation(element.ElementSchemaType);
            if (element.ElementSchemaType is XmlSchemaComplexType complex)
            {
                children = Children(complex, own, depth + 1);
                // Prosta treść z atrybutami, np. KodFormularza: typ wartości jest podstawą typu złożonego.
                if (complex.ContentType == XmlSchemaContentType.TextOnly)
                    for (XmlSchemaType? at = complex; at is not null && simple is null; at = at.BaseXmlSchemaType) simple = at as XmlSchemaSimpleType;
            }
            var field = simple is null ? new JpkSchemaField(own, text, JpkFieldType.Group, required, repeats, choice)
                : Field(own, text, simple, required, repeats, choice, element.FixedValue);
            nodes.Add(new(field, name, false, simple, children, together));
        }

        private static JpkSchemaField Field(string path, string? description, XmlSchemaSimpleType? type, bool required, bool repeats, string? choice, string? fixedValue)
        {
            JpkSchemaValue[]? values = null;
            int? length = null, decimals = null;
            var rules = new List<string>();
            for (var at = type; at is not null; at = at.BaseXmlSchemaType as XmlSchemaSimpleType)
            {
                if (at.Content is not XmlSchemaSimpleTypeRestriction restriction) continue;
                var facets = restriction.Facets.Cast<XmlSchemaFacet>().ToArray();
                if (values is null && facets.OfType<XmlSchemaEnumerationFacet>().Select(x => new JpkSchemaValue(x.Value!, Documentation(x))).ToArray() is { Length: > 0 } list) values = list;
                length ??= facets.FirstOrDefault(x => x is XmlSchemaMaxLengthFacet or XmlSchemaLengthFacet) is { } max ? int.Parse(max.Value!, System.Globalization.CultureInfo.InvariantCulture) : null;
                decimals ??= facets.OfType<XmlSchemaFractionDigitsFacet>().FirstOrDefault() is { } digits ? int.Parse(digits.Value!, System.Globalization.CultureInfo.InvariantCulture) : null;
                foreach (var facet in facets)
                    if (facet switch
                    {
                        XmlSchemaPatternFacet x => $"postać: {x.Value}",
                        XmlSchemaMinInclusiveFacet x => $"od {x.Value}",
                        XmlSchemaMinExclusiveFacet x => $"więcej niż {x.Value}",
                        XmlSchemaMaxInclusiveFacet x => $"do {x.Value}",
                        XmlSchemaMaxExclusiveFacet x => $"mniej niż {x.Value}",
                        _ => null
                    } is { } rule && !rules.Contains(rule)) rules.Add(rule);
            }
            var kind = type?.TypeCode switch
            {
                XmlTypeCode.Decimal => JpkFieldType.Number,
                XmlTypeCode.Integer or XmlTypeCode.NonNegativeInteger or XmlTypeCode.PositiveInteger or XmlTypeCode.NonPositiveInteger or XmlTypeCode.NegativeInteger or XmlTypeCode.Long
                    or XmlTypeCode.Int or XmlTypeCode.Short or XmlTypeCode.Byte or XmlTypeCode.UnsignedLong or XmlTypeCode.UnsignedInt or XmlTypeCode.UnsignedShort or XmlTypeCode.UnsignedByte or XmlTypeCode.GYear
                    => JpkFieldType.Integer,
                XmlTypeCode.Date => JpkFieldType.Date,
                XmlTypeCode.DateTime => JpkFieldType.DateTime,
                _ => JpkFieldType.Text
            };
            // Jedyna dozwolona wartość pola wymaganego, np. wariant formularza, też jest narzucona.
            return new(path, description, kind, required, repeats, choice, fixedValue ?? (values is [var only] && required ? only.Value : null), values, length, kind == JpkFieldType.Number ? decimals : null,
                rules.Count == 0 ? null : string.Join("; ", rules.Take(3)));
        }
    }

    // --- Porównanie wersji wzoru ---

    // Pola nowe, usunięte i zmienione względem poprzedniego wzoru (bez danych formularza, które zmieniają się zawsze).
    public static JpkSchemaChange[] Compare(JpkSchemaField[] before, JpkSchemaField[] after)
    {
        var old = before.ToDictionary(x => x.Path, StringComparer.Ordinal);
        var changes = new List<JpkSchemaChange>();
        foreach (var x in after.Where(x => !x.IsAutomatic))
        {
            if (!old.TryGetValue(x.Path, out var was)) { changes.Add(new(x.Path, JpkSchemaChange.Added, "Nowe pole.")); continue; }
            var text = new List<string>();
            static string Clean(string? value) => string.Join(' ', (value ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (Clean(was.Description) != Clean(x.Description)) text.Add($"Opis był: „{Clean(was.Description)}”.");
            if (was.Required != x.Required) text.Add(x.Required ? "Pole stało się wymagane." : "Pole przestało być wymagane.");
            if (was.Type != x.Type || was.MaxLength != x.MaxLength || was.Decimals != x.Decimals || was.Rule != x.Rule) text.Add($"Rodzaj wartości był: {was.TypeLabel}{(was.Rule is null ? "" : $" ({was.Rule})")}.");
            if (was.Repeats != x.Repeats) text.Add(x.Repeats ? "Element można teraz powtarzać." : "Elementu nie można już powtarzać.");
            static string[] List(JpkSchemaField f) => [.. (f.Values ?? []).Select(v => v.Value)];
            if (List(x).Except(List(was)).ToArray() is { Length: > 0 } added && List(was).Length > 0) text.Add($"Nowe wartości: {string.Join(", ", added)}.");
            if (List(was).Except(List(x)).ToArray() is { Length: > 0 } removed && List(x).Length > 0) text.Add($"Usunięte wartości: {string.Join(", ", removed)}.");
            if (text.Count > 0) changes.Add(new(x.Path, JpkSchemaChange.Changed, string.Join(" ", text)));
        }
        var now = after.Select(x => x.Path).ToHashSet(StringComparer.Ordinal);
        changes.AddRange(before.Where(x => !x.IsAutomatic && !now.Contains(x.Path)).Select(x => new JpkSchemaChange(x.Path, JpkSchemaChange.Removed, "Pola nie ma już we wzorze.")));
        return [.. changes];
    }
}
