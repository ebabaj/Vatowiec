using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record ProductCandidate(int Id, string Name, string? Gtin);

// ADR-092 §4.7 B: towar dla pozycji bez powiązania — tylko jednoznaczna zgodność GTIN albo całej nazwy. Podobnych nazw nie zgadujemy.
public static class ProductMatching
{
    // GTIN-8, 12, 13 i 14 tego samego towaru różnią się tylko zerami z przodu.
    public static string? Gtin(string? value) => value?.Trim() is { Length: >= 8 and <= 14 } text && text.All(char.IsAsciiDigit) ? text.PadLeft(14, '0') : null;

    public static IEnumerable<string> GtinForms(string gtin)
    {
        foreach (var length in new[] { 14, 13, 12, 8 })
            if (gtin[..(14 - length)].All(x => x == '0')) yield return gtin[(14 - length)..];
    }

    public static (int ProductId, string Match)? Find(string? name, string? gtin, IReadOnlyCollection<ProductCandidate> products)
    {
        var code = Gtin(gtin);
        if (code is not null)
        {
            var same = products.Where(x => Gtin(x.Gtin) == code).Select(x => x.Id).Distinct().ToArray();
            if (same.Length > 0) return same.Length == 1 ? (same[0], ProductMatches.Gtin) : null;
        }
        if (string.IsNullOrWhiteSpace(name)) return null;
        var named = products.Where(x => string.Equals(x.Name.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)).ToArray();
        // Ta sama nazwa, ale inny GTIN na dokumencie i w kartotece — to nie jest ten sam towar.
        return named.Length == 1 && (code is null || Gtin(named[0].Gtin) is null) ? (named[0].Id, ProductMatches.Name) : null;
    }
}
