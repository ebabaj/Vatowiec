using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

public sealed record LedgerVatIncome(int Period, decimal Amount);

public sealed record LedgerVatEntry(int Period, DateOnly? SaleDate, string EventKind, bool ExportToJpk, string? ExclusionReason, IReadOnlyDictionary<string, decimal> Amounts,
    IReadOnlySet<string> Markers, decimal? MarginPurchaseValue = null);

// Dokument ze wszystkimi wpisami przychodu i wierszami sprzedaży ewidencji VAT, ze wszystkich miesięcy. OutsideNet — netto grup, które nie wchodzą do JPK_V7
// (OSS, ryczałt taksówkowy), w walucie dokumentu. AdvanceBase — podstawa VAT powiązanych faktur zaliczkowych; null — brak powiązania.
public sealed record LedgerVatDocument(int Id, string? Number, DateOnly? IssueDate, DateOnly? SaleDate, DateOnly? PeriodTo, string? Counterparty, string? InvoiceKind, bool IsCashMethod,
    int LineCount, string? CurrencyCode, decimal? VatRate, decimal? IncomeRate, decimal OutsideNet, decimal? AdvanceBase, IReadOnlyList<LedgerVatIncome> Income, IReadOnlyList<LedgerVatEntry> Entries);

/// <summary>ADR-102: zestawia przychód z podstawą sprzedaży dokument po dokumencie. Różnicę uznaje za wyjaśnioną tylko wtedy, gdy znana przyczyna
/// tłumaczy ją co do kwoty; każda inna zostaje „do sprawdzenia”. Jedyne miejsce tych reguł.</summary>
public static class LedgerVatComparison
{
    private static readonly CultureInfo Pl = CultureInfo.GetCultureInfo("pl-PL");
    // Podstawa sprzedaży własnej: K_12 mieści się w K_11, a K_14 w K_13.
    public static readonly IReadOnlyList<string> SaleBase = ["K_10", "K_11", "K_13", "K_15", "K_17", "K_19", "K_21", "K_22"];
    private static readonly string[] SaleVat = [.. JpkV7Fields.SellerVat];

    public static decimal Base(LedgerVatEntry entry) => InJpk(entry) ? Sum(entry, SaleBase) : 0;

    // Faktura do paragonu jest w ewidencji, ale jej kwoty nie wchodzą do sum (art. 109 ust. 3d ustawy o VAT).
    private static bool InJpk(LedgerVatEntry x) => x.ExportToJpk && !x.Markers.Contains(JpkV7Fields.InvoiceToReceipt);
    private static bool IsBadDebt(LedgerVatEntry x) => x.EventKind is VatEntryEventKind.BadDebt or VatEntryEventKind.BadDebtPaid;
    private static decimal Sum(LedgerVatEntry entry, IEnumerable<string> fields) => fields.Sum(x => entry.Amounts.GetValueOrDefault(x));
    private static bool HasMargin(LedgerVatEntry x) => x.MarginPurchaseValue is not null || x.Amounts.ContainsKey(JpkV7Fields.SaleMargin);

    // Przychód wynikający z wiersza ewidencji: bez ulgi na złe długi, a przy marży — cała sprzedaż bez VAT od marży.
    private static decimal Expected(LedgerVatEntry x) => !InJpk(x) || IsBadDebt(x) ? 0
        : x.MarginPurchaseValue is { } purchase ? Sum(x, SaleBase) + purchase
        : x.Amounts.TryGetValue(JpkV7Fields.SaleMargin, out var gross) ? gross - Sum(x, SaleVat)
        : Sum(x, SaleBase);

    public static LedgerVatRow? Compare(LedgerVatDocument document, int period)
    {
        var ledger = document.Income.Where(x => x.Period == period).Sum(x => x.Amount);
        var vat = document.Entries.Where(x => x.Period == period).Sum(Base);
        if (ledger == 0 && vat == 0) return null;
        var (state, reason) = Explain(document, period, ledger, vat);
        return new($"d{document.Id}", document.Id, document.Number, document.IssueDate, document.Counterparty, ledger, vat, state, reason);
    }

    private static (string State, string Reason) Explain(LedgerVatDocument d, int period, decimal ledger, decimal vat)
    {
        static (string, string) Fine(string text) => (LedgerVatStates.Explained, text);
        static (string, string) Check(string text) => (LedgerVatStates.Check, text);
        var isForeign = d.CurrencyCode is { Length: > 0 } and not "PLN";
        var tolerance = Math.Max(0.05m, 0.01m * d.LineCount) * (isForeign ? 2 : 1);
        bool Same(decimal a, decimal b) => Math.Abs(a - b) <= tolerance;
        if (Same(ledger, vat)) return (LedgerVatStates.Consistent, "");

        var income = d.Income.Sum(x => x.Amount);
        if (d.Entries.Any(x => x.Markers.Contains(JpkV7Fields.InvoiceToReceipt)))
            return Check("Faktura do paragonu ma własny przychód, a ta sprzedaż jest już w raporcie kasy — przychód może być wpisany dwa razy.");
        if (d.InvoiceKind is "ZAL" or "KOR_ZAL" && income == 0)
            return Fine("Zaliczka: VAT płaci się od otrzymanej wpłaty, a przychód powstaje dopiero przy dostawie towaru albo wykonaniu usługi (art. 14 ust. 3 pkt 1 ustawy o PIT).");

        // Przyczyny liczone z danych dokumentu; razem mają dać dokładnie przychód z księgi.
        var reasons = new List<string>();
        var rate = 1m;
        if (isForeign && d is { VatRate: > 0, IncomeRate: > 0 } && d.VatRate != d.IncomeRate)
        {
            rate = d.IncomeRate.Value / d.VatRate.Value;
            reasons.Add($"Faktura w walucie {d.CurrencyCode}: kurs do VAT {ExchangeRateRules.Text(d.VatRate.Value)}, kurs do podatku dochodowego {ExchangeRateRules.Text(d.IncomeRate.Value)}.");
        }
        var relief = d.Entries.Where(x => x.Period == period && IsBadDebt(x)).Sum(Base);
        if (relief != 0) reasons.Add($"Ulga na złe długi zmienia tylko VAT ({Money(relief)}) — wpisu przychodu nie zmienia.");
        if (d.Entries.Any(x => InJpk(x) && HasMargin(x))) reasons.Add("Procedura marży: w VAT podstawą jest marża, a przychodem cała sprzedaż bez VAT od marży.");
        decimal? outside = d.OutsideNet == 0 ? 0 : isForeign ? d.IncomeRate is { } r ? decimal.Round(d.OutsideNet * r, 2, MidpointRounding.AwayFromZero) : null : d.OutsideNet;
        if (d.OutsideNet != 0) reasons.Add($"Sprzedaż poza JPK_V7 (OSS albo ryczałt taksówkowy){(outside is { } o ? $": {Money(o)}" : "")}.");
        var isFinal = d.InvoiceKind is "ROZ" or "KOR_ROZ";
        var advance = isFinal ? d.AdvanceBase ?? 0 : 0;
        if (advance != 0) reasons.Add($"Faktura końcowa: przychodem jest cała wartość, a VAT od zaliczek ({Money(advance)}) rozliczono wcześniej.");

        var expected = d.Entries.Sum(Expected) * rate + (outside ?? 0) + advance * rate;
        if (outside is not null && Same(income, expected))
        {
            // Dokument zgadza się w całości. Zostaje pytanie, czy zgadza się też w tym miesiącu.
            var own = d.Entries.Where(x => x.Period == period).Sum(Expected) * rate;
            var extra = d.Income.Where(x => x.Amount != 0).Select(x => x.Period).DefaultIfEmpty(period).Max() == period ? (outside ?? 0) + advance * rate : 0;
            if (Same(ledger, own + extra)) return Fine(string.Join(" ", reasons));
            var (isKnown, shift) = Shift(d);
            reasons.Add(shift);
            var text = string.Join(" ", reasons);
            return isKnown ? Fine(text) : Check(text);
        }

        if (income == 0)
            return Check(d.Entries.Any(x => x.Markers.Contains(JpkV7Fields.Internal))
                ? "Dowód wewnętrzny jest w ewidencji VAT, a nie ma go w przychodach. Tak ma być przy nieodpłatnym przekazaniu; sprzedaż bez faktury wymaga wpisu przychodu."
                : "Sprzedaż jest w ewidencji VAT, a nie ma jej w przychodach — ujmij dokument w księdze albo ewidencji przychodów.");
        if (d.Entries.Count == 0)
            return Check(d.OutsideNet != 0 ? string.Join(" ", reasons) + $" Przychód ({Money(income)}) jest inny niż kwota dokumentu."
                : "Przychód jest w księdze, a dokumentu nie ma w ewidencji VAT sprzedaży. Tak ma być, gdy kwota nie podlega VAT, np. odsetki, odszkodowanie albo dotacja.");
        if (d.Entries.All(x => !x.ExportToJpk))
            return Check("Wiersz ewidencji VAT wyłączono z JPK, więc tej sprzedaży nie ma w pliku.");
        if (d.IsCashMethod && Math.Abs(expected) < Math.Abs(income) && Math.Sign(expected) * Math.Sign(income) >= 0)
            return Fine($"Metoda kasowa: VAT rozlicza się po zapłacie. Do ewidencji VAT nie weszło jeszcze {Money(income - expected)}.");
        var tax = d.Entries.Where(x => InJpk(x) && !IsBadDebt(x)).Sum(x => Sum(x, SaleVat)) * rate;
        if (tax != 0 && Same(income, expected + tax)) return Check($"W przychodach jest kwota razem z VAT ({Money(income)}) — przychodem jest kwota bez VAT ({Money(expected)}).");
        if (Same(income, 2 * expected)) return Check($"Przychód jest dwa razy większy niż sprzedaż w ewidencji VAT ({Money(income)} i {Money(expected)}) — wpis może być podwójny.");
        if (isFinal && d.AdvanceBase is null)
            return Check($"Faktura końcowa bez powiązanej faktury zaliczkowej. Różnica {Money(income - expected)} powinna być równa zaliczkom rozliczonym wcześniej w VAT — wskaż je w dokumencie.");
        if (isForeign && (d.VatRate is null || d.IncomeRate is null))
            return Check($"Faktura w walucie {d.CurrencyCode} nie ma obu kursów (do VAT i do podatku dochodowego) — różnicy nie da się wyjaśnić, dopóki ich nie uzupełnisz.");
        return Check($"Kwoty się różnią: przychód {Money(income)}, według ewidencji VAT {Money(expected)}, różnica {Money(income - expected)}." + (reasons.Count == 0 ? "" : " Uwzględniono: " + string.Join(" ", reasons)));
    }

    // Ta sama kwota w różnych miesiącach. Znane jest tylko przesunięcie wynikające z przepisu albo z dat dokumentu.
    private static (bool IsKnown, string Text) Shift(LedgerVatDocument d)
    {
        int[] income = [.. d.Income.Where(x => x.Amount != 0).Select(x => x.Period).Distinct().Order()];
        var sales = d.Entries.Where(x => !IsBadDebt(x) && Base(x) != 0).ToArray();
        int[] vat = [.. sales.Select(x => x.Period).Distinct().Order()];
        var where = $"Ta sama kwota w innym miesiącu: przychód — {Months(income)}, VAT — {Months(vat)}.";
        if (d.InvoiceKind?.StartsWith("KOR", StringComparison.Ordinal) == true)
            return (true, where + " Korekta wchodzi do przychodów w miesiącu wystawienia, a do VAT według uzgodnienia z nabywcą albo numeru KSeF.");
        if (d.IsCashMethod) return (true, where + " Metoda kasowa: VAT rozlicza się w miesiącu zapłaty.");
        DateOnly[] days = [.. new[] { d.SaleDate }.Concat(sales.Select(x => x.SaleDate)).OfType<DateOnly>().Distinct()];
        // Przychód: dzień sprzedaży, nie później niż wystawienie faktury (art. 14 ust. 1c), albo ostatni dzień okresu rozliczeniowego (ust. 1e).
        HashSet<int> incomeMonths = [.. (days.Length == 0 ? d.IssueDate is { } only ? [only] : [] : days.Select(x => d.IssueDate is { } issued && issued < x ? issued : x)).Select(TablePeriods.Of)];
        if (d.PeriodTo is { } end) incomeMonths.Add(TablePeriods.Of(end));
        if (!income.All(incomeMonths.Contains))
            return (false, where + $" Miesiąc przychodu nie wynika z dat dokumentu ({Days(d)}) — przychód powstaje w dniu sprzedaży, nie później niż w dniu wystawienia faktury.");
        if (sales.Any(x => x.Amounts.ContainsKey("K_21") || x.Amounts.ContainsKey("K_22")))
            return (true, where + " Dostawa do UE i eksport mają w VAT własny termin.");
        HashSet<int> vatMonths = [.. days.Select(TablePeriods.Of)];
        if (vat.All(vatMonths.Contains)) return (true, where + $" Wynika to z dat sprzedaży ({Days(d)}).");
        if (d.IssueDate is { } day && vat.All(x => vatMonths.Contains(x) || x == TablePeriods.Of(day)))
            return (true, where + $" VAT w miesiącu wystawienia faktury ({day:dd.MM.yyyy}) dotyczy m.in. najmu, mediów i robót budowlanych (art. 19a ust. 5 ustawy o VAT); przy zwykłej sprzedaży liczy się dzień sprzedaży.");
        return (false, where + $" Miesiąc w ewidencji VAT nie wynika z dat dokumentu ({Days(d)}).");
    }

    private static string Days(LedgerVatDocument d) => string.Join(", ", new[] { d.SaleDate is { } s ? $"sprzedaż {s:dd.MM.yyyy}" : null, d.IssueDate is { } i ? $"wystawienie {i:dd.MM.yyyy}" : null }.OfType<string>()) is { Length: > 0 } text ? text : "brak dat";
    private static string Months(int[] periods) => periods.Length == 0 ? "brak" : string.Join(", ", periods.Select(ClosedPeriodAreas.Month));
    private static string Money(decimal value) => value.ToString("N2", Pl) + " zł";
}
