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

    // Pola pozycji, z których wynikają kwoty. FromGross — podstawą jest cena albo wartość brutto; nie jest polem dokumentu.
    public sealed record LineValues(decimal? Quantity, decimal? PriceNet, decimal? PriceGross, decimal? Discount, decimal? Net, decimal? Vat, decimal? Gross, bool FromGross);

    public static bool IsFromGross(decimal? priceNet, decimal? priceGross, decimal? net, decimal? gross) =>
        priceNet is null && (priceGross is not null || net is null && gross is not null);

    // Cena z wartości: (wartość + rabat) / ilość. Bierze najmniej miejsc po przecinku (2–8, tyle mieści P_9A), przy których ilość i cena dają z powrotem
    // tę samą wartość. Null — ceny nie da się ustalić (brak ilości albo zero).
    public static decimal? PriceOf(decimal? quantity, decimal value, decimal discount)
    {
        if (quantity is not { } q || q == 0) return null;
        for (var digits = 2; digits < 8; digits++)
            if (Math.Round((value + discount) / q, digits, MidpointRounding.AwayFromZero) is var price && Value(q, price, discount) == value) return price;
        return Math.Round((value + discount) / q, 8, MidpointRounding.AwayFromZero);
    }

    // Cena, którą pozycja ma, idzie za zmienioną wartością: netto za wartością netto, brutto za wartością brutto. Pustej ceny program nie wpisuje,
    // rodzaju ceny nie zmienia, a cenę, z której wynika już ta wartość, zostawia co do cyfry.
    public static LineValues FollowPrice(LineValues x, bool netChanged, bool grossChanged)
    {
        return x with { PriceNet = Price(x.PriceNet, x.Net, netChanged), PriceGross = Price(x.PriceGross, x.Gross, grossChanged) };

        decimal? Price(decimal? price, decimal? value, bool changed) => !changed || price is not { } now || value is not { } amount || x.Quantity is not { } quantity ||
            Value(quantity, now, x.Discount ?? 0) == amount ? price : PriceOf(quantity, amount, x.Discount ?? 0) ?? price;
    }

    // Zmiana jednego pola pozycji (nazwa kolumny tabeli pozycji): wpisana wartość zostaje, zmieniają się pola z niej wynikające. Ta sama reguła
    // w formularzu, na liście i w pozycjach pod listą. Wpisana cena netto usuwa cenę brutto i odwrotnie; wpisana wartość zmienia cenę (FollowPrice).
    public static LineValues Follow(LineValues x, string field, bool known, decimal? percent)
    {
        switch (field)
        {
            case "UnitPriceNet": x = x with { FromGross = false, PriceGross = x.PriceNet is null ? x.PriceGross : null }; return FromPrice();
            case "UnitPriceGross": x = x with { FromGross = true, PriceNet = x.PriceGross is null ? x.PriceNet : null }; return FromPrice();
            case "Quantity":
            case "Discount":
                // Po wpisaniu wartości brutto w pozycji z ceną netto (i odwrotnie) liczy się nadal od ceny, którą pozycja ma.
                x = x with { FromGross = x.PriceNet is null && x.PriceGross is not null || x.FromGross && x.PriceGross is not null };
                return FromPrice();
            // Nowa stawka liczy od wartości, którą pozycja już ma — także poprawionej ręcznie.
            case "VatRate": return (x.FromGross ? x.Gross : x.Net) is null ? FromPrice() : FromAmount();
            case "NetAmount": x = x with { FromGross = false }; return FromAmount();
            case "GrossAmount": x = x with { FromGross = true }; return FromAmount();
            case "VatAmount": return x is { Net: { } net, Vat: { } vat } ? Priced(x with { Gross = net + vat }) : x;
            default: return x;
        }

        LineValues FromAmount() => Priced(x.FromGross ? x.Gross is { } gross ? Apply(FromGross(gross, known, percent)) : x : x.Net is { } net ? Apply(FromNet(net, known, percent)) : x);

        LineValues Priced(LineValues now) => FollowPrice(now, field == "NetAmount" || now.Net != x.Net, field == "GrossAmount" || now.Gross != x.Gross);

        LineValues FromPrice()
        {
            if (x.Quantity is not { } quantity || (x.FromGross ? x.PriceGross : x.PriceNet) is not { } price) return x;
            if (!x.FromGross) return Apply(FromNetPrice(quantity, price, known, percent, x.Discount ?? 0));
            return FromGrossPrice(quantity, price, known, percent, x.Discount ?? 0) is { } amounts ? Apply(amounts) : x with { Gross = Value(quantity, price, x.Discount ?? 0) };
        }

        LineValues Apply(LineAmounts? a) => a is null ? x : x with
        {
            Net = field == "NetAmount" ? x.Net : a.Net,
            Vat = a.Vat ?? x.Vat,
            // Bez znanej stawki kwota VAT wpisana przez użytkownika zostaje, a brutto jest sumą.
            Gross = field == "GrossAmount" ? x.Gross : a.Gross ?? (x.Vat is { } typed ? a.Net + typed : x.Gross)
        };
    }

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
            // Jedna pozycja: podsumowanie ma jej kwoty, także z kwotą VAT wpisaną ręcznie.
            if (group.ToArray() is [{ Vat: { } own } one] && (one.Net ?? one.Gross - own) is { } value)
            {
                result.Add(new(group.Key.CategoryId!.Value, group.Key.RateId, Sign(one) * value, Sign(one) * own));
                continue;
            }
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
