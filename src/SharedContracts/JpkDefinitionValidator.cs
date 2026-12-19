namespace Vatowiec.SharedContracts;

// Nazwy dostępne w formule definicji: dane pojedyncze, a w powtarzanym elemencie także dane jego wiersza.
public sealed class JpkNameScope : IJpkFormulaNames
{
    private readonly JpkNameScope? _parent;
    private readonly Dictionary<string, JpkValueKind> _names;
    private readonly JpkDataSource[] _sources;
    private readonly HashSet<string> _dictionaries;
    private readonly IReadOnlyList<OwnField> _own;

    public JpkNameScope(IEnumerable<string>? dictionaries = null, IReadOnlyList<OwnField>? own = null)
    {
        _own = own ?? [];
        _dictionaries = new(dictionaries ?? [], StringComparer.Ordinal);
        _names = JpkDataCatalog.Globals.Select(x => x.Name).Concat(Own(null)).ToDictionary(x => x.Name, x => x.Kind, StringComparer.Ordinal);
        _sources = JpkDataCatalog.Sources;
    }

    private JpkNameScope(JpkNameScope parent, JpkDataSource source)
    {
        (_parent, _dictionaries, _own, _sources) = (parent, parent._dictionaries, parent._own, source.Nested);
        _names = source.Names.Concat(Own(source.Code)).ToDictionary(x => x.Name, x => x.Kind, StringComparer.Ordinal);
    }

    private IEnumerable<JpkDataName> Own(string? source) =>
        _own.Where(x => JpkDataCatalog.IsIn(x, source)).Select(x => new JpkDataName(JpkDataCatalog.OwnName(x), OwnFieldKinds.ValueKind(x.Kind), x.Label));

    public JpkValueKind? Kind(string name) => _names.TryGetValue(name, out var kind) ? kind : _parent?.Kind(name);
    public bool HasDictionary(string name) => _dictionaries.Contains(name);
    IJpkFormulaNames? IJpkFormulaNames.Source(string code) => Source(code);
    public JpkNameScope? Source(string code) => Array.Find(_sources, x => x.Code == code) is { } source ? new(this, source) : _parent?.Source(code);
}

// ADR-089 §4: uwagi do definicji — pusta lista oznacza, że da się według niej budować plik. Zatwierdzenie wymaga do tego próbnego pliku.
public static class JpkDefinitionValidator
{
    public const int MaxFields = 5_000;

    public static string[] ParentPaths(string path)
    {
        var parts = path.Split('/');
        return [.. Enumerable.Range(1, parts.Length - 1).Select(x => string.Join('/', parts[..x]))];
    }

    // Zakres nazw w polu: wiersze źródeł elementów nadrzędnych, a dla wartości — także jego własnego źródła. null — nieznane źródło.
    public static JpkNameScope? Scope(JpkDefinition definition, string path, JpkNameScope root, bool own)
    {
        JpkNameScope? scope = root;
        foreach (var at in own ? [.. ParentPaths(path), path] : ParentPaths(path))
            if (scope is not null && definition.Field(at)?.Source is { Length: > 0 } source) scope = scope.Source(source);
        return scope;
    }

    public static JpkDefinitionProblem[] Validate(JpkDefinition x, JpkSchemaField[] schema, IReadOnlyList<OwnField>? own = null)
    {
        var problems = new List<JpkDefinitionProblem>();
        void Add(string? path, string text) => problems.Add(new(path, text));
        if (string.IsNullOrWhiteSpace(x.Name) || x.Name.Length > 200) Add(null, "Podaj nazwę pliku (najwyżej 200 znaków).");
        if (!TablePeriods.ValidMonth(x.FromPeriod)) Add(null, "Podaj pierwszy miesiąc obowiązywania.");
        if (x.ToPeriod != JpkDefinition.NoEnd && !TablePeriods.ValidMonth(x.ToPeriod)) Add(null, "Podaj ostatni miesiąc obowiązywania albo zostaw go pustego.");
        else if (x.ToPeriod < x.FromPeriod) Add(null, "Ostatni miesiąc obowiązywania jest wcześniejszy niż pierwszy.");
        if (x.Modes.Length == 0 || x.Modes.Except(JpkModes.All).Any()) Add(null, "Wybierz, kiedy plik się składa: co rok, co miesiąc albo na żądanie.");
        if (x.Fields.Length > MaxFields || x.Checks.Length > 500 || x.Dictionaries.Length > 100) Add(null, "Definicja jest za duża.");
        foreach (var group in x.Dictionaries.GroupBy(d => d.Name))
        {
            if (group.Key.Length is 0 or > 64 || group.Count() > 1) Add(null, $"Słowniczek „{group.Key}”: nazwa jest pusta, za długa albo powtórzona.");
            if (group.Any(d => d.Items.Any(i => i.From.Length == 0) || d.Items.DistinctBy(i => i.From).Count() != d.Items.Length)) Add(null, $"Słowniczek „{group.Key}”: pusta albo powtórzona pozycja.");
        }
        var root = new JpkNameScope(x.Dictionaries.Select(d => d.Name), own);
        var known = schema.ToDictionary(f => f.Path, StringComparer.Ordinal);
        foreach (var group in x.Fields.GroupBy(f => f.Path).Where(g => g.Count() > 1)) Add(group.Key, "Pole jest w definicji więcej niż raz.");
        foreach (var field in x.Fields.DistinctBy(f => f.Path))
            if (known.TryGetValue(field.Path, out var target)) Field(x, field, target, root, Add);
            else Add(field.Path, "Tego pola nie ma we wzorze — usuń je z definicji.");

        // Wymagane pole musi mieć wartość, jeżeli jego element trafia do pliku.
        var used = new HashSet<string>(StringComparer.Ordinal);
        foreach (var field in x.Fields.Where(IsUsed)) { used.Add(field.Path); foreach (var parent in ParentPaths(field.Path)) used.Add(parent); }
        bool Active(string? path) => path is null || (known.TryGetValue(path, out var f) && (f.Required || used.Contains(path)) && Active(f.Parent));
        foreach (var field in schema.Where(f => f is { IsGroup: false, Required: true, IsAutomatic: false } && !used.Contains(f.Path) && Active(f.Parent)))
            Add(field.Path, "Pole jest wymagane, a nie ma ustawionej wartości.");

        foreach (var check in x.Checks)
        {
            var label = $"Sprawdzenie „{(check.Text.Length > 60 ? check.Text[..60] + "…" : check.Text)}”";
            if (string.IsNullOrWhiteSpace(check.Text) || check.Text.Length > 500) { Add(null, "Każde sprawdzenie ma treść uwagi (najwyżej 500 znaków)."); continue; }
            var scope = string.IsNullOrEmpty(check.Source) ? root : root.Source(check.Source);
            if (scope is null) { Add(null, $"{label}: nie ma źródła „{check.Source}”."); continue; }
            Formula(check.Condition, scope, JpkValueKind.Condition, t => Add(null, $"{label} — warunek: {t}"));
            foreach (var part in JpkTemplate.Parts(check.Text).Where(p => p.IsFormula)) Formula(part.Text, scope, null, t => Add(null, $"{label} — {{{part.Text}}}: {t}"));
        }
        return [.. problems];
    }

    public static bool IsUsed(JpkField x) => !string.IsNullOrWhiteSpace(x.Value) || x.Missing == JpkMissing.Constant || !string.IsNullOrWhiteSpace(x.Condition) || !string.IsNullOrEmpty(x.Source);

    private static JpkFormula? Formula(string text, JpkNameScope scope, JpkValueKind? expected, Action<string> problem)
    {
        try { return JpkFormula.Parse(text, scope, expected); }
        catch (TaxFormulaException error) { problem(error.Text); return null; }
    }

    private static void Field(JpkDefinition x, JpkField field, JpkSchemaField target, JpkNameScope root, Action<string?, string> add)
    {
        void Add(string text) => add(field.Path, text);
        if (!JpkMissing.All.Contains(field.Missing)) Add("Nieznane ustawienie „Gdy pusto”.");
        if (field.Text is { Length: > 500 }) Add("Tekst ma najwyżej 500 znaków.");
        if (!string.IsNullOrEmpty(field.Source) && !target.Repeats) Add("Ten element występuje w pliku najwyżej raz, więc nie może mieć źródła wierszy.");
        if (Scope(x, field.Path, root, own: true) is not { } scope) { Add($"W tym miejscu nie ma źródła wierszy „{field.Source}”."); return; }
        if (!string.IsNullOrWhiteSpace(field.Condition)) Formula(field.Condition, scope, JpkValueKind.Condition, t => Add($"Warunek: {t}"));
        if (target.IsGroup)
        {
            if (!string.IsNullOrWhiteSpace(field.Value) || field.Missing == JpkMissing.Constant) Add("To element z polami w środku — sam nie ma wartości.");
            return;
        }
        if (target.IsAutomatic && IsUsed(field)) Add($"Wartość narzuca wzór ({target.Fixed}) — program wpisze ją sam.");
        if (field.Missing == JpkMissing.Constant && string.IsNullOrWhiteSpace(field.Text)) Add("Podaj stałą, którą program ma wpisać.");
        if (field.Missing == JpkMissing.Constant && field.Text is { } constant && target.Values is { Length: > 0 } list && !list.Any(v => v.Value == constant.Trim()))
            Add($"Wzór nie przyjmuje wartości „{constant}”. Dozwolone: {string.Join(", ", list.Take(20).Select(v => v.Value))}.");
        if (string.IsNullOrWhiteSpace(field.Value)) return;
        if (Formula(field.Value, scope, null, Add) is not { Kind: { } kind }) return;
        var fits = kind switch
        {
            JpkValueKind.Text => true,
            JpkValueKind.Number => target.Type is JpkFieldType.Number or JpkFieldType.Integer,
            JpkValueKind.Date => target.Type is JpkFieldType.Date,
            _ => target.Type is JpkFieldType.Integer or JpkFieldType.Text or JpkFieldType.Number
        };
        if (!fits) Add($"Wzór oczekuje tu: {target.TypeLabel}, a formuła daje: {JpkFormula.Label(kind)}." + (kind == JpkValueKind.Number ? " Liczbę w polu tekstowym zapisuje TEKST(liczba)." : ""));
    }
}

// Treść uwagi z wynikami formuł w klamrach, np. „Wpisy bez kontrahenta: {LICZBA(ksiega; wpis.bez_kontrahenta)}”.
public static class JpkTemplate
{
    public static IEnumerable<(string Text, bool IsFormula)> Parts(string text)
    {
        var at = 0;
        while (at < text.Length)
        {
            var open = text.IndexOf('{', at);
            var close = open < 0 ? -1 : text.IndexOf('}', open);
            if (close < 0) break;
            if (open > at) yield return (text[at..open], false);
            yield return (text[(open + 1)..close], true);
            at = close + 1;
        }
        if (at < text.Length) yield return (text[at..], false);
    }
}
