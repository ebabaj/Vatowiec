namespace Vatowiec.SharedContracts;

// ADR-092 §11.11: kwoty dokumentu wpisywanego ręcznie. Program liczy je tylko w odpowiedzi na zmianę wpisaną przez użytkownika — nigdy przy
// odczycie dokumentu (faktura z KSeF czy z importu zostaje taka, jak ją wystawiono). Zaokrąglenie do grosza: od pół grosza w górę (art. 106e ust. 11
// ustawy o VAT). Podsumowanie VAT liczy podatek od sumy wartości netto każdej stawki (art. 106e ust. 1 pkt 14), a gdy pozycje podano w cenach brutto —
// od sumy wartości brutto (art. 106e ust. 7 i 8).
public static class DocumentAmounts
{
    public static decimal Round(decimal value) => Math.Round(value, 2, MidpointRounding.AwayFromZero);

    // percent: procent stawki; null — stawka bez podatku (zw, np, oo) liczy się jak 0%.
    public static decimal VatFromNet(decimal net, decimal? percent) => Round(net * (percent ?? 0) / 100);
    public static decimal VatFromGross(decimal gross, decimal? percent) => Round(gross * (percent ?? 0) / (100 + (percent ?? 0)));

    // Pozycja: wartość z ilości i ceny. Bez ilości program wartości nie liczy.
    public sealed record LineAmounts(decimal Net, decimal? Vat, decimal? Gross);

    // Wartość pozycji z ceny: ilość × cena − rabat. Rabat (P_10) jest kwotą na całą pozycję (decyzja właściciela 2026-12-24).
    public static decimal Value(decimal quantity, decimal price, decimal discount) => Round(quantity * price - discount);

    // known: czy stawka jest znana (wybrana w słowniku); bez niej znamy tylko wartość z ceny.
    public static LineAmounts FromNetPrice(decimal quantity, decimal price, bool known, decimal? percent, decimal discount = 0)
    {
        var net = Value(quantity, price, discount);
        return FromNet(net, known, percent);
    }

    public static LineAmounts FromNet(decimal net, bool known, decimal? percent) =>
        known ? new(net, VatFromNet(net, percent), net + VatFromNet(net, percent)) : new(net, null, null);

    public static LineAmounts? FromGrossPrice(decimal quantity, decimal price, bool known, decimal? percent, decimal discount = 0) =>
        FromGross(Value(quantity, price, discount), known, percent);

    public static LineAmounts? FromGross(decimal gross, bool known, decimal? percent) =>
        known ? new(gross - VatFromGross(gross, percent), VatFromGross(gross, percent), gross) : null;

    public sealed record Line(int? CategoryId, int? RateId, decimal? Net, decimal? Vat, decimal? Gross, bool FromGross, bool IsBeforeCorrection);
    public sealed record Summary(int CategoryId, int? RateId, decimal Net, decimal Vat);

    // Podsumowanie VAT z pozycji: grupa = kategoria VAT i stawka. Null — nie da się policzyć (pozycja bez kategorii, bez wartości albo bez stawki
    // i bez kwoty VAT); wtedy program podsumowania nie zmienia. Pozycja „stan przed korektą” wchodzi ze znakiem minus.
    public static Summary[]? Summaries(IReadOnlyList<Line> lines, IReadOnlyDictionary<int, decimal?> rates)
    {
        var used = lines.Where(x => x.Net is not null || x.Gross is not null || x.Vat is not null).ToArray();
        if (used.Length == 0 || used.Any(x => x.CategoryId is null)) return null;
        var result = new List<Summary>();
        foreach (var group in used.GroupBy(x => (x.CategoryId, x.RateId)).OrderBy(g => g.Key.CategoryId).ThenBy(g => g.Key.RateId))
        {
            static decimal Sign(Line x) => x.IsBeforeCorrection ? -1 : 1;
            var known = group.Key.RateId is { } id && rates.ContainsKey(id);
            var percent = known ? rates[group.Key.RateId!.Value] : null;
            if (known && group.All(x => x.FromGross && x.Gross is not null))
            {
                var gross = group.Sum(x => Sign(x) * x.Gross!.Value);
                var tax = VatFromGross(gross, percent);
                result.Add(new(group.Key.CategoryId!.Value, group.Key.RateId, gross - tax, tax));
                continue;
            }
            if (group.Any(x => x.Net is null)) return null;
            var net = group.Sum(x => Sign(x) * x.Net!.Value);
            if (known) result.Add(new(group.Key.CategoryId!.Value, group.Key.RateId, net, VatFromNet(net, percent)));
            else if (group.All(x => x.Vat is not null)) result.Add(new(group.Key.CategoryId!.Value, group.Key.RateId, net, group.Sum(x => Sign(x) * x.Vat!.Value)));
            else return null;
        }
        return [.. result];
    }

    // Kwota należności ogółem (P_15) z podsumowania VAT.
    public static decimal Total(IEnumerable<Summary> summaries) => summaries.Sum(x => x.Net + x.Vat);
}
