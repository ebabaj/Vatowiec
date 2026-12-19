using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Wiersz źródła danych: wartości według nazw z JpkDataCatalog i wskazanie wpisu w uwagach.
public sealed record JpkDataRow(IReadOnlyDictionary<string, object?> Values, string? Subject = null, int? EntryId = null, int? DocumentId = null, int? AssetId = null,
    IReadOnlyDictionary<string, JpkDataRow[]>? Nested = null);

// Dane jednego pliku: wartości pojedyncze i wiersze źródeł. Źródła nieużywanego przez definicję nie trzeba podawać.
public sealed record JpkFileData(IReadOnlyDictionary<string, object?> Values, IReadOnlyDictionary<string, JpkDataRow[]> Rows);

// ADR-089: budowa pliku JPK z definicji — jedyne miejsce. Kolejność elementów wyznacza schemat MF, wartości — definicja. Program nie wpisuje zera ani
// tekstu zamiast braku, jeżeli definicja tego nie mówi; wartość niezgodna z typem pola wstrzymuje plik i wskazuje wiersz, a gotowy plik sprawdza schemat.
public static class JpkDefinitionWriter
{
    public static JpkLedgerBuild Build(JpkDefinition definition, JpkSchema schema, JpkFileData data, IReadOnlyList<OwnField>? own = null)
    {
        // Definicja jest sprawdzona przy zatwierdzeniu; tu broni przed wywołaniem z niesprawdzoną.
        if (JpkDefinitionValidator.Validate(definition, schema.Info.Fields, own) is { Length: > 0 } problems)
            return new(null, null, [.. problems.Take(20).Select(x => JpkLedgerXml.Blocking($"Definicja pliku: {(x.Path is null ? "" : x.Path + " — ")}{x.Text}"))]);
        var run = new Run(definition, schema, own ?? []);
        var context = new Context(run, data);
        run.Checks(context);
        var root = run.Root(context);
        if (run.Remarks.Exists(x => x.IsBlocking)) return new(null, null, run.Remarks);
        var document = new XDocument(new XDeclaration("1.0", "UTF-8", null), root);
        var errors = schema.Validate(document);
        return errors.Count > 0 ? new(null, null, [.. run.Remarks, .. errors.Select(JpkLedgerXml.Blocking)]) : new(JpkPackageBuilder.Serialize(document), document, run.Remarks);
    }

    // Wartości nazw w danym miejscu: wiersz, jego wiersze nadrzędne, na końcu dane pojedyncze.
    private sealed class Context(Run run, JpkFileData data, JpkDataRow? row = null, Context? parent = null) : IJpkFormulaValues
    {
        public JpkDataRow? Row => row;

        public object? Value(string name)
        {
            if (row is not null && row.Values.TryGetValue(name, out var value)) return value;
            return parent is not null ? parent.Value(name) : data.Values.TryGetValue(name, out value) ? value : null;
        }

        public IEnumerable<Context> Children(string source)
        {
            for (var at = this; at is not null; at = at.Parent)
                if (at.Row?.Nested?.TryGetValue(source, out var nested) == true) return nested.Select(x => new Context(run, data, x, this));
            return data.Rows.TryGetValue(source, out var rows) ? rows.Select(x => new Context(run, data, x, this))
                : throw new TaxFormulaException($"Danych „{JpkDataCatalog.Sources.FirstOrDefault(x => x.Code == source)?.Label ?? source}” nie ma w tym pliku.");
        }

        private Context? Parent => parent;
        IEnumerable<IJpkFormulaValues> IJpkFormulaValues.Rows(string source) => Children(source);
        public string? Translate(string dictionary, string value) => run.Translate(dictionary, value);
    }

    private sealed class Run(JpkDefinition definition, JpkSchema schema, IReadOnlyList<OwnField> own)
    {
        private readonly JpkNameScope _names = new(definition.Dictionaries.Select(x => x.Name), own);
        private readonly Dictionary<string, JpkField> _fields = definition.Fields.ToDictionary(x => x.Path, StringComparer.Ordinal);
        private readonly Dictionary<(string Path, bool Condition), JpkFormula?> _formulas = [];
        private readonly Dictionary<string, Dictionary<string, string>> _dictionaries =
            definition.Dictionaries.ToDictionary(x => x.Name, x => x.Items.ToDictionary(i => i.From, i => i.To, StringComparer.Ordinal), StringComparer.Ordinal);
        // Uwagi o braku danej (w odróżnieniu od danej błędnej).
        private readonly HashSet<JpkLedgerRemark> _absent = new(ReferenceEqualityComparer.Instance);
        private readonly XmlNamespaceManager _xml = new(new NameTable());

        public List<JpkLedgerRemark> Remarks { get; } = [];

        public string? Translate(string dictionary, string value) => _dictionaries[dictionary].GetValueOrDefault(value);

        private void Add(bool blocks, string text, Context context) => Remarks.Add(new(blocks ? JpkLedgerRemarkKinds.Blocking : JpkLedgerRemarkKinds.Reminder, text,
            context.Row?.Subject, context.Row?.EntryId, context.Row?.DocumentId, context.Row?.AssetId));

        private JpkFormula? Formula(JpkField field, bool condition)
        {
            if (_formulas.TryGetValue((field.Path, condition), out var known)) return known;
            var text = condition ? field.Condition : field.Value;
            return _formulas[(field.Path, condition)] = string.IsNullOrWhiteSpace(text) ? null
                : JpkFormula.Parse(text, JpkDefinitionValidator.Scope(definition, field.Path, _names, own: true)!, condition ? JpkValueKind.Condition : null);
        }

        // --- Sprawdzenia przed budową ---

        public void Checks(Context context)
        {
            foreach (var check in definition.Checks)
            {
                var scope = string.IsNullOrEmpty(check.Source) ? _names : _names.Source(check.Source)!;
                var condition = JpkFormula.Parse(check.Condition, scope, JpkValueKind.Condition);
                var parts = JpkTemplate.Parts(check.Text).Select(x => (x.Text, Formula: x.IsFormula ? JpkFormula.Parse(x.Text, scope) : null)).ToArray();
                try
                {
                    foreach (var row in string.IsNullOrEmpty(check.Source) ? [context] : context.Children(check.Source))
                        if (condition.IsTrue(row)) Add(check.Blocks, string.Concat(parts.Select(x => x.Formula is null ? x.Text : JpkFormula.Write(x.Formula.Evaluate(row)))), row);
                }
                catch (TaxFormulaException error) { Add(true, $"Sprawdzenie „{check.Text}”: {error.Text}", context); }
            }
        }

        // --- Elementy ---

        public XElement Root(Context context)
        {
            var info = schema.Info;
            // Przestrzeń nazw wzoru jako domyślna, typy MF z prefiksem — jak w plikach przyjmowanych przez MF.
            var root = new XElement(XName.Get("JPK", info.Namespace), new XAttribute("xmlns", info.Namespace));
            foreach (var (prefix, name) in schema.Prefixes) root.Add(new XAttribute(XNamespace.Xmlns + prefix, name));
            foreach (var node in schema.Nodes) Node(node, context, root);
            return root;
        }

        private void Node(JpkSchemaNode node, Context context, XElement parent)
        {
            var field = _fields.GetValueOrDefault(node.Field.Path);
            if (field?.Source is not { Length: > 0 } source) { Element(node, field, context, parent); return; }
            try { foreach (var row in context.Children(source)) Element(node, field, row, parent); }
            catch (TaxFormulaException error) { Add(true, $"{node.Field.Label}: {error.Text}", context); }
        }

        private void Element(JpkSchemaNode node, JpkField? field, Context context, XElement parent)
        {
            var conditional = false;
            try
            {
                if (field is not null && Formula(field, condition: true) is { } condition)
                {
                    if (!condition.IsTrue(context)) return;
                    conditional = true;
                }
            }
            catch (TaxFormulaException error) { Add(true, $"{node.Field.Label}: {error.Text}", context); return; }

            if (node.IsAttribute)
            {
                if (Value(node, field, context) is { } attribute) parent.Add(new XAttribute(node.Name, attribute));
                return;
            }
            if (!node.Field.IsGroup)
            {
                if (Value(node, field, context) is not { } text) return;
                var leaf = new XElement(node.Name);
                foreach (var child in node.Children) Node(child, context, leaf);
                leaf.Add(text);
                parent.Add(leaf);
                return;
            }
            var group = new XElement(node.Name);
            var before = Remarks.Count;
            foreach (var child in node.Children) Node(child, context, group);
            if (group.HasElements || node.Field.Required || conditional || field?.Source is { Length: > 0 }) parent.Add(group);
            // Nieobowiązkowy element bez żadnej wartości do pliku nie trafia, więc braki jego pól też go nie dotyczą.
            else for (var i = Remarks.Count - 1; i >= before; i--) if (_absent.Contains(Remarks[i])) Remarks.RemoveAt(i);
        }

        // Wartość w postaci z pliku; null — pola w pliku nie ma (pominięte albo wstrzymało plik).
        private string? Value(JpkSchemaNode node, JpkField? field, Context context)
        {
            var target = node.Field;
            if (field is null || !JpkDefinitionValidator.IsUsed(field)) return target.IsAutomatic ? target.Fixed : null;
            object? value;
            try { value = Formula(field, condition: false)?.Evaluate(context); }
            catch (TaxFormulaException error) { Add(true, $"{target.Label}: {error.Text}", context); return null; }
            // Tekst wielowierszowy (xsd:string, np. uzasadnienie) zachowuje odstępy; w polach jednowierszowych schemat i tak je ściska.
            if (value is string raw) value = (node.Type?.TypeCode == XmlTypeCode.String ? raw.Trim() : JpkLedgerXml.Collapse(raw)) is { Length: > 0 } clean ? clean : null;
            if (value is null or false)
            {
                if (field.Missing == JpkMissing.Constant) return Check(node, field, field.Text!.Trim(), context);
                if (field.Missing is JpkMissing.Block or JpkMissing.Remind)
                {
                    Add(field.Missing == JpkMissing.Block, string.IsNullOrWhiteSpace(field.Text) ? $"Brak danych: {target.Label}." : field.Text, context);
                    _absent.Add(Remarks[^1]);
                }
                return null;
            }
            if (value is decimal number)
            {
                var places = target.Type == JpkFieldType.Integer ? 0 : target.Decimals;
                if (places is { } digits && decimal.Round(number, digits) != number)
                {
                    Add(true, $"{target.Label}: wartość {number.ToString("0.##########", CultureInfo.GetCultureInfo("pl-PL"))} ma za dużo miejsc po przecinku (dozwolone: {digits}) — w definicji użyj ZAOKR.", context);
                    return null;
                }
                return Check(node, field, places is { } x ? number.ToString("F" + x.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture) : JpkFormula.Write(number)!, context);
            }
            return Check(node, field, JpkFormula.Write(value)!, context);
        }

        private string? Check(JpkSchemaNode node, JpkField field, string text, Context context)
        {
            var target = node.Field;
            if (JpkLedgerXml.HasForbiddenCharacter(text))
            {
                Add(true, $"{target.Label}: tekst zawiera znak niedozwolony w pliku XML — popraw go.", context);
                return null;
            }
            if (target.MaxLength is { } max && text.Length > max && target.Values is null && target.Type == JpkFieldType.Text)
            {
                if (!field.Cut) { Add(true, $"{target.Label}: tekst ma więcej niż {max} znaków.", context); return null; }
                Add(false, $"Dłuższy niż {max} znaków: {target.Label} — w pliku będzie skrócony.", context);
                text = text[..(char.IsHighSurrogate(text[max - 1]) ? max - 1 : max)].TrimEnd();
            }
            try { node.Type?.Datatype?.ParseValue(text, _xml.NameTable, _xml); return text; }
            catch (Exception error) when (error is XmlSchemaException or FormatException or OverflowException)
            {
                var message = new StringBuilder($"{target.Label}: wzór nie przyjmuje wartości „{(text.Length > 60 ? text[..60] + "…" : text)}”.");
                if (target.Values is { Length: > 0 } list) message.Append($" Dozwolone: {string.Join(", ", list.Take(20).Select(x => x.Value))}{(list.Length > 20 ? "…" : "")}.");
                else if (target.Rule is { Length: <= 60 } rule) message.Append($" Wymagane: {rule}.");
                Add(true, message.ToString(), context);
                return null;
            }
        }
    }
}
