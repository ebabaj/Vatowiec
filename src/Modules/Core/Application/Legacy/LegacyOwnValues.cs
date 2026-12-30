using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Pole starego programu bez odpowiednika w Vatowcu, które można przenieść do pola własnego (ADR-089 §12). Key — klucz odpowiednika w legacy.Mappings.
public sealed record LegacyOwnSource(string Key, string Table, string Field, string Place, string Label, string Description);

// Wartość jednego rekordu. Record — numer wewnętrzny dokumentu albo kontrahenta; Line i Name — pozycja dokumentu, tak jak zapisał ją import.
public sealed record LegacyOwnValue(string Record, string Text, int? Line = null, string? Name = null);

// ADR-080 §10.15: cel i miejsce transakcji ze starego programu. Pole własne wskazuje użytkownik w zakładce „Słowniki”; tekst przechodzi bez zmian.
// Miejsca środka trwałego i wyposażenia tu nie ma — trafia do zwykłego pola „Miejsce” karty środka (LegacyAssets).
public static class LegacyOwnValues
{
    public static readonly LegacyOwnSource[] Sources =
    [
        new("KD.CEL", "KD", "CEL", OwnFieldPlaces.Document, "Dokument — cel", "Cel transakcji wpisany przy dokumencie"),
        new("KD.MIEJSCE", "KD", "MIEJSCE", OwnFieldPlaces.Document, "Dokument — miejsce", "Miejsce transakcji wpisane przy dokumencie"),
        new("RVP.MIEJSCE", "RVP", "MIEJSCE", OwnFieldPlaces.DocumentLine, "Pozycja dokumentu — miejsce", "Miejsce transakcji wpisane przy pozycji dokumentu"),
        new("DK.CEL", "DK", "CEL", OwnFieldPlaces.Contractor, "Kontrahent — cel", "Cel wyjazdu wpisany w kartotece kontrahentów")
    ];

    public static LegacyOwnSource? Source(string key) => Array.Find(Sources, x => x.Key == key);

    public static LegacyOwnValue[] Read(LegacyPackage package, LegacyOwnSource source)
    {
        var filled = package[source.Table].Active.Where(x => x.Has(source.Field)).ToArray();
        if (filled.Length == 0) return [];
        if (source.Table == "DK") return [.. filled.Where(x => x["DST_KLI"] != LegacyRows.OwnCompany).Select(x => new LegacyOwnValue(x["DST_KLI"], x[source.Field]))];
        if (source.Table == "KD") return [.. filled.Where(x => !LegacyRows.IsTotal(x)).DistinctBy(x => x["NR_DOK"], StringComparer.Ordinal).Select(x => new LegacyOwnValue(x["NR_DOK"], x[source.Field]))];
        var documents = filled.Select(x => x["NR_DOK"]).ToHashSet(StringComparer.Ordinal);
        var goods = LegacyDocuments.Goods(package);
        return [.. package["RVP"].Active.Where(x => documents.Contains(x["NR_DOK"])).GroupBy(x => x["NR_DOK"], StringComparer.Ordinal)
            .SelectMany(g => LegacyDocuments.KeptLines(g, goods).Select((x, i) => (x.Row, x.Name, Line: i + 1)).Where(x => x.Row.Has(source.Field)).Select(x => new LegacyOwnValue(g.Key, x.Row[source.Field], x.Line, x.Name)))];
    }
}
