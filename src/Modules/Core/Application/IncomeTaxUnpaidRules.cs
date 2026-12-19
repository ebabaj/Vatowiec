using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Faktura ujęta w księdze z terminami płatności. Ledger — przychód (sprzedaż) albo koszt (zakup) z wpisów księgi według miesięcy;
// Adjusted — miesiące wcześniejszych korekt tego rodzaju dla tego dokumentu i podatnika.
public sealed record IncomeTaxUnpaidSource(int DocumentId, bool IsSale, string? KindSymbol, string? Number, DateOnly? IssueDate, string? CounterpartyName,
    string? CounterpartyTaxId, string? CounterpartyCountry, bool IsRelatedParty, decimal? TotalAmount, string? CurrencyCode,
    DateOnly[] DueDates, IncomeTaxLedgerAmount[] Ledger, int[] Adjusted, decimal Paid = 0);

public sealed record IncomeTaxLedgerAmount(int Period, decimal Amount);

// ADR-084 §9 krok 5: podpowiedzi korekt dochodu za niezapłacone faktury (art. 44 ust. 17–24 i art. 26i ustawy o PIT). Program nie
// wie, co zapłacono, więc tylko podpowiada: faktury wskazuje użytkownik. Wyłączenia z przepisu podaje jako Exclusion.
public static class IncomeTaxUnpaidRules
{
    // Dni liczy się od następnego dnia po terminie (art. 26i ust. 11) — 90. dzień to termin + 90.
    public static DateOnly Day90(DateOnly due) => due.AddDays(90);

    public static IEnumerable<IncomeTaxUnpaidCandidate> Candidates(int year, IncomeTaxOwner owner, int ownerCount, IncomeTaxUnpaidSource x)
    {
        var total = x.Ledger.Sum(e => e.Amount);
        if (total <= 0) yield break; // dokument bez przychodu albo kosztu w księdze nie wpłynął na dochód
        var own = x.Ledger.Sum(e => OwnerTaxRules.ShareFor(owner.Terms, ownerCount, e.Period) is var (n, d) ? e.Amount * n / d : 0);
        var share = decimal.Round(own, 2, MidpointRounding.AwayFromZero);
        if (share <= 0) yield break;
        var booked = x.Ledger.Min(e => e.Period);
        var dues = x.DueDates.Distinct().Order().ToArray();
        foreach (var due in dues)
        {
            var day90 = Day90(due);
            // Kwota wchodzi od okresu 90. dnia, ale nie wcześniej, niż była przychodem albo kosztem.
            var period = Math.Max(day90.Year * 100 + day90.Month, booked);
            if (period / 100 != year) continue;
            if (dues.Length == 1 ? x.Adjusted.Length > 0 : x.Adjusted.Contains(period)) continue;
            yield return new(x.DocumentId, x.IsSale ? TaxAdjustmentKinds.UnpaidReceivable : TaxAdjustmentKinds.UnpaidLiability, x.KindSymbol, x.Number, x.IssueDate,
                x.CounterpartyName, x.TotalAmount, x.CurrencyCode, due, day90, period, total, dues.Length == 1 && x.Paid <= 0 ? share : null,
                Exclusion(x, period), Note(x, dues.Length));
        }
    }

    private static string? Exclusion(IncomeTaxUnpaidSource x, int period) =>
        x.TotalAmount is { } amount && x.Paid > 0 && x.Paid >= amount ? "zapłacona według dokumentu"
        : x.IsRelatedParty ? "podmiot powiązany — przepis nie dotyczy (art. 26i ust. 18)"
        : x.IssueDate is { } issued && period / 100 > issued.Year + 2 ? "minęły 2 lata od końca roku wystawienia (art. 26i ust. 10 pkt 2)"
        : x.CounterpartyCountry is { Length: > 0 } country && country != "PL" ? "kontrahent zagraniczny — przepis wymaga dochodów opodatkowanych w Polsce (art. 26i ust. 10 pkt 3)"
        : string.IsNullOrWhiteSpace(x.CounterpartyTaxId) ? "kontrahent bez NIP — przepis dotyczy transakcji między przedsiębiorcami (art. 26i ust. 10 pkt 3)"
        : null;

    private static string? Note(IncomeTaxUnpaidSource x, int terms) =>
        x.Paid > 0 ? "zapłacona częściowo — wpisz kwotę niezapłaconej części"
        : terms > 1 ? "kilka terminów płatności — wpisz kwotę raty"
        : null;
}
