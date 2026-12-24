using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Ustawienia firmy w miesiącu (ADR-081, ADR-085): forma, status VAT i stawka podstawowa ryczałtu — null: nie ustalono.
public sealed record RevenueContext(IReadOnlyDictionary<int, KpirCategory> Categories, Func<int, string?> VatStatusFor, Func<int, string?> IncomeTaxFormFor,
    Func<int, decimal?> DefaultRateFor, TaxRuleBook Rules);

public sealed record RevenueCalculation(RevenueEntryDraft[] Entries, string[] Blocking, string[] Info, decimal? DefaultRate = null)
{
    // Pozycje dokumentu (numer od 0) policzone stawką podstawową firmy — zatwierdza je użytkownik (ADR-085 §3.2).
    public IReadOnlyCollection<(int Line, decimal Rate)> Defaulted { get; init; } = [];
}

// ADR-085 §3.2: propozycja „Do ewidencji” z pozycji dokumentu — przychód netto według stawek, osobny wiersz na każdą datę sprzedaży.
public static class RevenueEntryCalculator
{
    private static int Month(DateOnly date) => date.Year * 100 + date.Month;

    // Kategoria przychodu: ze stawką ryczałtu albo z polem przychodu księgi.
    public static bool IsRevenue(KpirCategory category) =>
        category.LumpSumRate is not null || category.KpirField is { } field && IncomeTaxRules.RevenueFields.Contains(field);

    public static RevenueCalculation Propose(KpirSource source, RevenueContext context)
    {
        var blocking = new List<string>();
        var info = new List<string>();
        if (source.Direction == DocumentDirection.Purchase)
            return new([], ["Dokument zakupu nie trafia do ewidencji przychodów."], []);
        if (source.Attention is { } attention) blocking.Add(DocumentAttention.Blocking(attention));
        blocking.AddRange(source.RevenueProblems());
        if (source.CurrencyCode is { Length: > 0 } currency && currency != "PLN")
            blocking.Add($"Dokument w walucie {currency}: kwoty w złotych według kursu z art. 11a ustawy o PIT wpisz ręcznie.");
        if (source.Lines.Count == 0) blocking.Add("Dokument nie ma pozycji — dodaj pozycje albo wpisz kwoty ręcznie.");

        var lines = source.Lines.Select(x => (Line: x, Category: x.CategoryId is { } id ? context.Categories.GetValueOrDefault(id) : null)).ToList();
        if (source.Direction == DocumentDirection.Internal && lines.Where(x => x.Category is null).Select(x => x.Line).ToList() is { Count: > 0 } unknown)
            blocking.Add("Przypisz kategorię księgową pozycjom: " + KpirEntryCalculator.Names(unknown) + ".");
        foreach (var skipped in lines.Where(x => x.Category is { } c && !IsRevenue(c)).GroupBy(x => x.Category!.Code))
            info.Add($"Pominięto pozycje kategorii {skipped.Key} (nie jest przychodem): {KpirEntryCalculator.Names(skipped.Select(x => x.Line))}.");
        var booked = lines.Where(x => x.Category is { } c ? IsRevenue(c) : source.Direction == DocumentDirection.Sale).ToList();
        if (booked.Count == 0)
        {
            if (blocking.Count == 0) blocking.Add("Żadna pozycja nie ma kategorii przychodu — dokument nie trafia do ewidencji przychodów.");
            return new([], [.. blocking], [.. info]);
        }

        // Data uzyskania przychodu: sprzedaż pozycji albo dokumentu, nie później niż wystawienie; korekta — data jej wystawienia.
        DateOnly? Date(KpirSourceLine line)
        {
            if (source.IsCorrection) return source.IssueDate;
            var sale = line.SaleDate ?? source.SaleDate;
            return sale is { } s && source.IssueDate is { } issued ? (s < issued ? s : issued) : sale ?? source.IssueDate;
        }
        if (booked.Any(x => Date(x.Line) is null))
        {
            blocking.Add("Uzupełnij datę wystawienia dokumentu (data uzyskania przychodu).");
            return new([], [.. blocking], [.. info]);
        }
        if (source.IsCorrection)
            info.Add("Korekta wchodzi do miesiąca jej wystawienia. Jeśli poprawia błąd rachunkowy albo inną oczywistą omyłkę, zmień datę i miesiąc na pierwotne (art. 14 ust. 1m ustawy o PIT).");

        var entries = new List<RevenueEntryDraft>();
        var withoutRate = new List<KpirSourceLine>();
        var defaulted = new List<KpirSourceLine>();
        var grossOnly = new List<KpirSourceLine>();
        var defaults = new List<decimal>();
        var approvals = new List<(int, decimal)>();
        foreach (var group in booked.GroupBy(x => Date(x.Line)!.Value).OrderBy(x => x.Key))
        {
            var period = Month(group.Key);
            var form = context.IncomeTaxFormFor(period);
            if (form is null) info.Add($"Nie ustalono formy opodatkowania na {ClosedPeriodAreas.Month(period)} (Ustawienia firmy → Podatki).");
            else if (!RevenueRecordRules.KeepsRecords(form))
                blocking.Add($"W {ClosedPeriodAreas.Month(period)} forma opodatkowania to „{IncomeTaxForms.Label(form)}” — firma nie prowadzi wtedy ewidencji przychodów.");
            if (period < RevenueRecordRules.FirstPeriod)
                blocking.Add($"Program prowadzi ewidencję przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}.");
            var amounts = new List<LumpSumAmount>();
            foreach (var (line, category) in group)
            {
                decimal net;
                if (line.Net is { } n) net = n;
                else if (line.Gross is { } gross && (line.Vat is not null || context.VatStatusFor(period) == VatStatuses.Exempt)) net = gross - (line.Vat ?? 0);
                else { grossOnly.Add(line); continue; }
                if (category?.LumpSumRate is not { } rate)
                {
                    if (context.DefaultRateFor(period) is not { } fallback) { withoutRate.Add(line); continue; }
                    defaulted.Add(line);
                    defaults.Add(fallback);
                    approvals.Add((source.Lines.Index().First(x => ReferenceEquals(x.Item, line)).Index, fallback));
                    rate = fallback;
                }
                amounts.Add(new(rate, line.IsBeforeCorrection ? -net : net));
            }
            entries.Add(new(period, group.Key, [.. LumpSumAmount.Sum(amounts).Select(x => x with { Amount = decimal.Round(x.Amount, 2, MidpointRounding.AwayFromZero) })
                    .Where(x => x.Amount != 0)], null, source.IsCorrection ? KpirEntryKinds.Correction : KpirEntryKinds.Regular,
                KpirEntryCalculator.Text(source.KsefNumber, 64), KpirEntryCalculator.Text(source.Number, 256),
                source.Direction == DocumentDirection.Internal ? null : KpirEntryCalculator.Text(KpirEntryCalculator.TaxId(source.Counterparty), 100),
                CounterpartyCountryCode: source.Direction == DocumentDirection.Internal ? null : KpirEntryCalculator.Country(source.Counterparty)));
        }
        if (grossOnly.Count > 0) blocking.Add("Pozycje bez kwoty netto — wpisz przychód bez VAT ręcznie: " + KpirEntryCalculator.Names(grossOnly) + ".");
        if (withoutRate.Count > 0)
            blocking.Add("Brak stawki ryczałtu — przypisz pozycjom kategorię ze stawką albo wybierz stawkę podstawową firmy (Ustawienia firmy → Podatki): " + KpirEntryCalculator.Names(withoutRate) + ".");
        if (defaulted.Count > 0)
            info.Add($"Stawka podstawowa firmy {RevenueRecordRules.RatesText(defaults)} — sprawdź pozycje: {KpirEntryCalculator.Names(defaulted)}.");
        blocking.AddRange(entries.Where(x => x.Period >= RevenueRecordRules.FirstPeriod).Select(x => RevenueRecordRules.Problem(context.Rules, x.Period, x.Amounts)).OfType<string>());
        if (blocking.Count == 0 && entries.All(x => x.Amounts!.Length == 0)) blocking.Add("Przychód z pozycji dokumentu wynosi zero.");
        if (string.IsNullOrWhiteSpace(source.Number)) blocking.Add("Dokument nie ma numeru — wpisz numer dowodu.");
        return new([.. entries.Where(x => x.Amounts!.Length > 0 || entries.Count == 1)], [.. blocking.Distinct()], [.. info.Distinct()],
            defaults.Count > 0 ? defaults[^1] : null)
        { Defaulted = approvals };
    }
}

// ADR-085: zgoda na stawkę podstawową firmy dotyczy konkretnej pozycji dokumentu, a nie jej miejsca na liście.
public static class DefaultRateConsent
{
    /// <summary>Pozycje policzone stawką podstawową, których użytkownik jeszcze nie zatwierdził. Zatwierdzona jest pozycja o tej samej treści
    /// albo — po zmianie kwoty lub kategorii — jedyna o tej nazwie przed zmianą i po niej. Gdy nie da się jej rozpoznać, program pyta ponownie.</summary>
    public static (int Line, decimal Rate)[] Missing(IReadOnlyList<KpirSourceLine> before, IEnumerable<(int Line, decimal Rate)> approved,
        IReadOnlyList<KpirSourceLine> after, IEnumerable<(int Line, decimal Rate)> defaulted)
    {
        var known = approved.ToList();
        var open = new List<(int Line, decimal Rate)>();
        foreach (var item in defaulted)
        {
            var same = known.FindIndex(x => x.Rate == item.Rate && before[x.Line] == after[item.Line]);
            if (same >= 0) known.RemoveAt(same);
            else open.Add(item);
        }
        static (string, bool) Key(KpirSourceLine x) => (x.Name?.Trim() ?? "", x.IsBeforeCorrection);
        static bool Only(IReadOnlyList<KpirSourceLine> lines, KpirSourceLine line) => lines.Count(x => Key(x) == Key(line)) == 1;
        return [.. open.Where(item => !(Only(after, after[item.Line]) &&
            known.Any(x => x.Rate == item.Rate && Key(before[x.Line]) == Key(after[item.Line]) && Only(before, before[x.Line]))))];
    }
}

// ADR-085 §3.1: Lp. ewidencji przychodów — od 1 w każdym roku, kolejność: miesiąc, data uzyskania przychodu, Id. Jedyne miejsce liczenia Lp.
public static class RevenueOrder
{
    public static Dictionary<int, KpirPosition> Positions(IEnumerable<KpirOrderRow> rows) => KpirOrder.Positions(rows);
}
