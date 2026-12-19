namespace Vatowiec.SharedContracts;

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
