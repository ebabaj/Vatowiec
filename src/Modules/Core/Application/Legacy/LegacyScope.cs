namespace Vatowiec.Core.Application.Legacy;

// ADR-080 §10.10: co z paczki jest potrzebne przy imporcie od wybranego roku. Dokument należy do roku swojej daty; przeniesiony wcześniej zostaje
// w zakresie, bo jego zmiany w starym programie nadal przechodzą. null — cała historia, bez ograniczeń.
public static class LegacyScope
{
    public static IReadOnlySet<string>? Documents(LegacyPackage package, int? startYear, IEnumerable<string> moved)
    {
        if (startYear is not { } start) return null;
        // Datę daje księga, a rejestr VAT tylko dokumentom spoza księgi — tak samo jak w LegacyDocuments.
        var result = LegacyRows.Dated(package["KD"]).Concat(LegacyRows.Dated(package["RV"])).GroupBy(x => x["NR_DOK"], StringComparer.Ordinal)
            .Where(g => g.First().Date("DATA")!.Value.Year >= start).Select(g => g.Key).ToHashSet(StringComparer.Ordinal);
        result.UnionWith(moved);
        return result;
    }

    // Kontrahenci dokumentów z zakresu i własna firma.
    public static IReadOnlySet<string>? Contractors(LegacyPackage package, IReadOnlySet<string>? documents) => documents is null ? null
        : LegacyRows.Dated(package["KD"]).Concat(LegacyRows.Dated(package["RV"])).Where(x => documents.Contains(x["NR_DOK"])).Select(x => x["DST_KLI"])
            .Append(LegacyRows.OwnCompany).ToHashSet(StringComparer.Ordinal);
}
