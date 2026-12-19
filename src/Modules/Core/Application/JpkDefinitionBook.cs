using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Opis wybrany dla okresu. Id — własny opis instalacji, null — opis programu.
public sealed record JpkBookEntry(JpkReadyDefinition File, int? Id = null)
{
    public JpkDefinition Definition => File.Definition;
    public string Origin => Id is null ? "wzór programu" : $"własna definicja „{Definition.Name}”";
}

// ADR-089 §6: opisy obowiązujące — własny zatwierdzony ma pierwszeństwo przed opisem programu w swoich miesiącach, a z kilku własnych ten, który obowiązuje
// od późniejszego miesiąca. Program sam ich nie podmienia.
public sealed class JpkDefinitionBook(IEnumerable<JpkBookEntry> own, IReadOnlyList<OwnField> ownFields)
{
    private readonly JpkBookEntry[] _own = [.. own.OrderByDescending(x => x.Definition.FromPeriod)];
    public static JpkDefinitionBook BuiltIn { get; } = new([], []);

    public IReadOnlyList<OwnField> OwnFields => ownFields;

    public static JpkBookEntry? Program(string? kind, int period) =>
        JpkDefinitionDefaults.All.FirstOrDefault(x => x.Definition.Kind == kind && x.Definition.Covers(period)) is { } file ? new(file) : null;

    public JpkBookEntry? For(string? kind, int period) => Array.Find(_own, x => x.Definition.Kind == kind && x.Definition.Covers(period)) ?? Program(kind, period);

    // Pliki składane z ekranu „Pliki JPK”: wszystkie oprócz JPK_V7, który ma własny ekran z deklaracją.
    public JpkLedgerChoice[] Choices()
    {
        var own = _own.Where(x => !JpkV7Forms.IsKnown(x.Definition.Kind)).GroupBy(x => x.Definition.Kind).ToDictionary(x => x.Key, x => x.ToArray());
        return
        [
            .. JpkLedgerKinds.All.Select(x => New(x, JpkLedgerKinds.Label(x), [.. own.GetValueOrDefault(x) ?? [], .. JpkDefinitionDefaults.All.Where(d => d.Definition.Kind == x).Select(d => new JpkBookEntry(d))])),
            .. own.Where(x => !JpkLedgerKinds.All.Contains(x.Key)).OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => New(x.Key, x.Value[0].Definition.Name, x.Value))
        ];
        static JpkLedgerChoice New(string kind, string label, JpkBookEntry[] entries) =>
            new(kind, label, [.. JpkModes.All.Where(m => entries.Any(e => e.Definition.Modes.Contains(m)))], entries.Min(e => e.Definition.YearlyFrom ?? e.Definition.FromPeriod / 100));
    }
}

// Części danych potrzebne do zbudowania pliku — według nazw i źródeł użytych w definicji.
public static class JpkDefinitionAreas
{
    private static readonly Dictionary<string, string> Names = JpkDataCatalog.Globals.ToDictionary(x => x.Name.Name, x => x.Area, StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Sources = JpkDataCatalog.Sources.SelectMany(x => x.Nested.Append(x)).ToDictionary(x => x.Code, x => x.Area, StringComparer.Ordinal);

    // Nazwy i źródła użyte w formułach, warunkach i sprawdzeniach.
    public static HashSet<string> Words(JpkDefinition x)
    {
        var texts = x.Fields.SelectMany(f => new[] { f.Value, f.Condition }).Concat(x.Checks.SelectMany(c => JpkTemplate.Parts(c.Text).Where(p => p.IsFormula).Select(p => p.Text).Append(c.Condition)));
        return texts.OfType<string>().SelectMany(JpkFormula.Words).Concat(x.Fields.Select(f => f.Source)).Concat(x.Checks.Select(c => c.Source)).OfType<string>().Where(w => w.Length > 0)
            .ToHashSet(StringComparer.Ordinal);
    }

    public static HashSet<string> Of(JpkDefinition x) =>
        [.. Words(x).Select(w => Names.GetValueOrDefault(w) ?? Sources.GetValueOrDefault(w)).OfType<string>().Where(a => a != JpkDataAreas.Common)];
}
