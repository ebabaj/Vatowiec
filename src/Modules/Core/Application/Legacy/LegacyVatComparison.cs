using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// Wiersz ewidencji Vatowca w złotych. Net i Vat — z kwot według stawek, a gdy ich nie ma (np. wiersz z pliku JPK) — z pól JPK.
public sealed record LegacyVatNewEntry(int DocumentId, string Register, int Period, decimal Net, decimal Vat);

// Rozliczenie VAT starego programu. Period — miesiąc albo ostatni miesiąc kwartału.
public sealed record LegacyVatPeriod(int Period, bool IsQuarterly, decimal OutputTax, decimal InputTax, decimal CarryForward);

// ADR-080 §4.8: uzgodnienie ewidencji VAT miesiąc po miesiącu. Bez EF; niczego nie poprawia, różnice tylko wyjaśnia.
public static class LegacyVatComparison
{
    // Pola netto bez pól „w tym” (K_12, K_14) i bez marży, która jest kwotą brutto.
    private static readonly string[] NetFields =
        [.. JpkV7Fields.SellerNet.Except(["K_14", JpkV7Fields.SaleMargin]), .. JpkV7Fields.BuyerNet, JpkV7Fields.FixedAssetsPurchase.Net, JpkV7Fields.OtherPurchase.Net];

    // Kwoty wiersza ewidencji w złotych: podstawy są w walucie dokumentu, pola JPK — w złotych.
    public static (decimal Net, decimal Vat) Amounts(string register, decimal? rate, IReadOnlyCollection<(decimal Net, decimal Vat)> bases, IReadOnlyCollection<VatRegisterAmountItem> amounts)
    {
        if (bases.Count > 0) return (VatEntryCalculator.Round(bases.Sum(x => x.Net) * (rate ?? 1)), VatEntryCalculator.Round(bases.Sum(x => x.Vat) * (rate ?? 1)));
        decimal Sum(IEnumerable<string> fields) => amounts.Where(x => fields.Contains(x.Field)).Sum(x => x.Amount);
        return (Sum(NetFields), register == VatRegisterKind.Sale ? Sum(JpkV7Fields.SaleTaxPlus) - Sum(JpkV7Fields.SaleTaxMinus) : Sum(JpkV7Fields.PurchaseTax));
    }

    // PVAT: miesiące (OKR = M) i kwartały (K). Wiersze bez kwot i okresy powtórzone pomijamy.
    public static LegacyVatPeriod[] Settlements(LegacyPackage package) =>
        [.. package["PVAT"].Active.Select(Settlement).OfType<LegacyVatPeriod>().Where(x => x.OutputTax != 0 || x.InputTax != 0 || x.CarryForward != 0)
            .GroupBy(x => (x.Period, x.IsQuarterly)).Where(g => g.Count() == 1).Select(g => g.First()).OrderBy(x => x.Period).ThenBy(x => x.IsQuarterly)];

    private static LegacyVatPeriod? Settlement(DbfRecord x)
    {
        var isQuarterly = x["OKR"] == "K";
        if (LegacyText.Year(x["ROK"]) is not { } year || (!isQuarterly && x["OKR"] != "M") || !int.TryParse(x["MSC"], NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number < 1 || number > (isQuarterly ? 4 : 12)) return null;
        return new(year * 100 + (isQuarterly ? number * 3 : number), isQuarterly, LegacyRows.Value(x, "NALEZNY"), LegacyRows.Value(x, "ZAKUP_VAT"), LegacyRows.Value(x, "PRZENIES"));
    }

    private sealed record OldRow(string Key, string Register, int Period, decimal Net, decimal Vat);

    public static LegacyVatCheckRow[] Compare(LegacyPackage package, LegacyDocumentPlan[] plans, LegacyVatNewEntry[] entries, int? startYear)
    {
        var footers = package["RVV"].Active.ToLookup(x => (x["NR_DOK"], x["ZRV"]));
        var old = LegacyRows.Dated(package["RV"]).Where(x => x["ZRV"] is "S" or "Z").Select(x =>
        {
            var own = footers[(x["NR_DOK"], x["ZRV"])].ToArray();
            return new OldRow(x["NR_DOK"], x["ZRV"] == "S" ? VatRegisterKind.Sale : VatRegisterKind.Purchase,
                own.Select(f => f.Period("RMV")).FirstOrDefault(p => p is not null) ?? VatEntryCalculator.Period(x.Date("DATA")!.Value),
                own.Sum(f => LegacyRows.Value(f, "NETTO")), own.Sum(f => LegacyRows.Value(f, "VAT")));
        }).Where(x => startYear is null || x.Period / 100 >= startYear).ToLookup(x => (x.Period, x.Register));
        if (old.Count == 0) return [];
        var taxes = Settlements(package).Where(x => !x.IsQuarterly).ToDictionary(x => x.Period);
        var documents = plans.Where(x => x.Source is not null).ToDictionary(x => x.Key, StringComparer.Ordinal);
        var moved = plans.Where(x => x.DocumentId is not null).Select(x => x.DocumentId!.Value).ToHashSet();
        var current = entries.ToLookup(x => (x.Period, x.Register));
        // Także strony i miesiące, które ma tylko Vatowiec — od początku zakresu importu do ostatniego miesiąca starego programu.
        var first = startYear is { } year ? year * 100 + 1 : old.Min(g => g.Key.Period);
        var last = old.Select(g => g.Key.Period).Concat(taxes.Keys).Max();
        return [.. old.Select(g => g.Key).Union(current.Select(g => g.Key).Where(x => x.Period >= first && x.Period <= last))
            .OrderBy(x => x.Period).ThenBy(x => x.Register == VatRegisterKind.Sale ? 0 : 1).Select(key =>
        {
            var g = old[key].ToArray();
            var mine = current[key].ToArray();
            var own = mine.ToLookup(x => x.DocumentId);
            var skipped = g.Count(x => documents.GetValueOrDefault(x.Key)?.State == LegacyDocumentStates.Skipped);
            var waiting = g.Count(x => documents.GetValueOrDefault(x.Key) is { DocumentId: null, State: not LegacyDocumentStates.Skipped });
            var strange = mine.Select(x => x.DocumentId).Where(x => !moved.Contains(x)).Distinct().Count();
            var different = g.Where(x => documents.GetValueOrDefault(x.Key) is { DocumentId: { } id, State: not LegacyDocumentStates.Skipped } && (own[id].Sum(e => e.Net) != x.Net || own[id].Sum(e => e.Vat) != x.Vat))
                .Select(x => documents[x.Key].Source!.Number is { Length: > 0 } number ? number : x.Key).ToArray();
            List<string> remarks = [];
            if (waiting > 0) remarks.Add($"Nieprzeniesione dokumenty: {waiting}.");
            if (skipped > 0) remarks.Add($"Dokumenty z decyzją „nie przenoś”: {skipped}.");
            if (strange > 0) remarks.Add($"Dokumenty tylko w Vatowcu: {strange}.");
            if (g.Length == 0 && strange == 0) remarks.Add("W starym programie te dokumenty są w innym miesiącu albo rejestrze.");
            if (different.Length > 0) remarks.Add($"Inna kwota albo inny miesiąc: {string.Join(", ", different.Take(5))}{(different.Length > 5 ? $" i jeszcze {different.Length - 5}" : "")}.");
            var tax = taxes.GetValueOrDefault(key.Period) is { } settled ? key.Register == VatRegisterKind.Sale ? settled.OutputTax : settled.InputTax : (decimal?)null;
            // Deklaracje miały kwoty w pełnych złotych, więc różnica poniżej kilku złotych to zaokrąglenia.
            if (tax is { } paid && Math.Abs(paid - g.Sum(x => x.Vat)) >= 5) remarks.Add("W starym programie rozliczenie miesiąca ma inny podatek niż jego rejestr.");
            return new LegacyVatCheckRow(key.Period, key.Register, g.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count(), g.Sum(x => x.Net), g.Sum(x => x.Vat), tax,
                mine.Select(x => x.DocumentId).Distinct().Count(), mine.Sum(x => x.Net), mine.Sum(x => x.Vat), remarks.Count == 0 ? null : string.Join(" ", remarks));
        })];
    }
}
