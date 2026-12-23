namespace Vatowiec.Core.Application;

// ADR-069 §7.13: kwoty pozycji, których faktura nie podaje. FA(3) pozwala wystawić pozycję z samą kwotą brutto (cena brutto, art. 106e ust. 7
// i 8 ustawy o VAT) albo z samym netto. Źródłem kwot dokumentu jest stopka VAT, a pozycje mają się do niej sumować. Dokumentu to nie zmienia.
public static class DocumentLineAmounts
{
    public sealed record Line(int? CategoryId, int? RateId, decimal? Net, decimal? Vat, decimal? Gross, bool IsBeforeCorrection);

    public static decimal VatFromGross(decimal gross, decimal percent) => VatEntryCalculator.Round(gross * percent / (100 + percent));

    // rates: stawka → procent; null w słowniku to stawka bez podatku (zw, np), a brak stawki — kwota nieustalona.
    public static (decimal? Net, decimal? Vat) Fill(int? rateId, decimal? net, decimal? vat, decimal? gross, IReadOnlyDictionary<int, decimal?> rates)
    {
        if (net is not null && vat is not null) return (net, vat);
        if (net is null && gross is not null && vat is not null) return (gross - vat, vat);
        if (rateId is not { } id || !rates.TryGetValue(id, out var known)) return (net, vat);
        var percent = known ?? 0;
        if (net is { } n) return (n, VatEntryCalculator.Round(n * percent / 100));
        if (gross is not { } g) return (null, vat);
        var tax = VatFromGross(g, percent);
        return (g - tax, tax);
    }

    // Kwoty wszystkich pozycji dokumentu; grosze zaokrągleń każdej grupy (kategoria i stawka) wyrównane do stopki na największej pozycji
    // z wyliczoną kwotą. Kwot podanych na fakturze nie zmienia, a większej różnicy nie rozkłada.
    public static IReadOnlyList<(decimal? Net, decimal? Vat)> Complete(IReadOnlyList<Line> lines, IReadOnlyList<VatSourceSummary> summaries,
        IReadOnlyDictionary<int, decimal?> rates)
    {
        var result = lines.Select(x => Fill(x.RateId, x.Net, x.Vat, x.Gross, rates)).ToArray();
        foreach (var group in Enumerable.Range(0, lines.Count).Where(i => lines[i].CategoryId is not null).GroupBy(i => (lines[i].CategoryId, lines[i].RateId)))
        {
            var footer = summaries.Where(x => x.CategoryId == group.Key.CategoryId && x.RateId == group.Key.RateId).ToList();
            if (footer.Count == 0 || group.Any(i => result[i].Net is null || result[i].Vat is null)) continue;
            decimal Sign(int i) => lines[i].IsBeforeCorrection ? -1 : 1;
            decimal? Difference(decimal? total, Func<int, decimal?> value) =>
                total - group.Sum(i => Sign(i) * value(i)) is { } d && d != 0 && Math.Abs(d) <= 0.01m * group.Count() ? d : null;
            int? Target(Func<int, bool> computed) => group.Where(computed).OrderByDescending(i => Math.Abs(result[i].Net!.Value)).Select(i => (int?)i).FirstOrDefault();
            if (footer.All(x => x.Net is not null) && Difference(footer.Sum(x => x.Net), i => result[i].Net) is { } net && Target(i => lines[i].Net is null) is { } n)
                result[n].Net += Sign(n) * net;
            if (footer.All(x => x.Vat is not null) && Difference(footer.Sum(x => x.Vat), i => result[i].Vat) is { } vat && Target(i => lines[i].Vat is null) is { } v)
                result[v].Vat += Sign(v) * vat;
        }
        return result;
    }
}
