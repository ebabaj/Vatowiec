using System.Globalization;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Zapisany wiersz ewidencji dokumentu w postaci potrzebnej do korekt §7.11. BuyerSide — wiersz sprzedaży z VAT należnym
// nabywcy na dokumencie zakupu (WNT, import usług, odwrotne obciążenie).
public sealed record VatAdjustmentEntry(int Id, string Register, string EventKind, int VatRegisterId, int Period, int? RelatedEntryId,
    IReadOnlyList<VatRegisterAmountItem> Amounts, bool BuyerSide);

// ADR-069 §7.11 — ulga na złe długi (art. 89a i 89b): propozycja jednego wiersza korekty tej samej faktury. Podstawą są
// wiersze ewidencji dokumentu (to, co ujęto i odliczono), nie sama stopka; kwotę brutto program rozkłada na stawki
// proporcjonalnie, z różnicą groszową w ostatniej stawce. Nic nie zapisuje.
public static class VatBadDebtCalculator
{
    private const string Sale = VatRegisterKind.Sale, Purchase = VatRegisterKind.Purchase;
    private const string BasisMarker = JpkV7Fields.BasisCorrection;
    private static readonly IReadOnlyList<(string Net, string Vat)> SalePairs = JpkV7Fields.DomesticRatePairs;
    private static readonly IReadOnlyList<string> Deducted = JpkV7Fields.DeductedTax;

    // Kwoty w komunikatach zawsze po polsku — także na serwerze z innym językiem systemu.
    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    public static readonly IReadOnlySet<string> Kinds = new HashSet<string>(StringComparer.Ordinal)
        { VatEntryEventKind.BadDebt, VatEntryEventKind.BadDebtPaid, VatEntryEventKind.DebtorCorr, VatEntryEventKind.DebtorPaid };

    // 90. dzień od upływu terminu płatności (art. 89a ust. 1a, art. 89b ust. 1).
    public static DateOnly Day90(DateOnly due) => due.AddDays(90);

    // Ile zmniejszenia każdego pola zostaje do ujęcia: podstawa z ewidencji bez wcześniejszych zmniejszeń (§7.11). Część zapłacona po uldze
    // nie wraca do limitu — zapłaconej należności nie da się drugi raz uznać za nieściągalną.
    private static Dictionary<string, decimal> Reducible(IEnumerable<VatAdjustmentEntry> entries, bool sale)
    {
        var side = sale ? Sale : Purchase;
        var own = entries.Where(x => x.Register == side && !x.BuyerSide).ToList();
        decimal Sum(IEnumerable<VatAdjustmentEntry> rows, string field) => rows.SelectMany(x => x.Amounts).Where(x => x.Field == field).Sum(x => x.Amount);
        var basis = own.Where(x => x.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction or VatEntryEventKind.Imported).ToList();
        var reductions = own.Where(x => x.EventKind == (sale ? VatEntryEventKind.BadDebt : VatEntryEventKind.DebtorCorr)).ToList();
        return sale ? SalePairs.SelectMany(p => new[] { p.Net, p.Vat }).ToDictionary(f => f, f => Sum(basis, f) + Sum(reductions, f))
            : new() { [JpkV7Fields.DebtorReduction] = Deducted.Sum(f => Sum(basis, f)) + Sum(reductions, JpkV7Fields.DebtorReduction) };
    }

    /// <summary>O ile zmniejszenia faktury przekraczają kwoty ujęte w ewidencji (grosz zaokrąglenia na wiersz jest dozwolony).</summary>
    private static decimal Over(IReadOnlyList<VatAdjustmentEntry> entries, bool sale)
    {
        var count = entries.Count(x => x.EventKind == (sale ? VatEntryEventKind.BadDebt : VatEntryEventKind.DebtorCorr));
        return count == 0 ? 0 : Reducible(entries, sale).Where(x => x.Value < -0.01m * count).Sum(x => -x.Value);
    }

    /// <summary>Zmiana albo wycofanie wiersza, od którego policzono ulgę: podstawa nie może spaść poniżej ujętych zmniejszeń. Przekroczenie
    /// sprzed zmiany (np. z importu) nie wstrzymuje zapisu, który go nie powiększa.</summary>
    public static string? BasisProblem(IReadOnlyList<VatAdjustmentEntry> before, IReadOnlyList<VatAdjustmentEntry> after)
    {
        foreach (var sale in new[] { true, false })
            if (Over(after, sale) is var over && over > Over(before, sale))
                return string.Create(Polish, $"Od tego wiersza policzono {(sale ? "ulgę na złe długi" : "korektę za niezapłaconą fakturę")}, która po zmianie przekraczałaby kwoty ujęte w ewidencji VAT o {over:0.00} — najpierw ją wycofaj albo zmniejsz.");
        return null;
    }

    /// <summary>Limity wszystkich korekt dokumentu po zapisie (§7.11): suma zmniejszeń najwyżej do kwot ujętych w ewidencji, suma zwiększeń —
    /// do kwot wskazanego zmniejszenia. Kwoty wpisane ręcznie mogą się różnić o grosz zaokrąglenia na wiersz.</summary>
    public static string? Exceeded(IReadOnlyList<VatAdjustmentEntry> entries)
    {
        foreach (var (kind, paid) in new[] { (VatEntryEventKind.BadDebt, VatEntryEventKind.BadDebtPaid), (VatEntryEventKind.DebtorCorr, VatEntryEventKind.DebtorPaid) })
        {
            var sale = kind == VatEntryEventKind.BadDebt;
            var reductions = entries.Where(x => x.EventKind == kind).ToList();
            if (reductions.Count == 0) continue;
            if (Over(entries, sale) is > 0 and var over) return string.Create(Polish, $"Korekty tej faktury przekraczają razem kwoty ujęte w ewidencji VAT o {over:0.00} — zmniejsz kwotę korekty.");
            foreach (var reduction in reductions.Where(x => x.Id != 0))
            {
                var increases = entries.Where(x => x.EventKind == paid && x.RelatedEntryId == reduction.Id).ToList();
                foreach (var field in increases.SelectMany(x => x.Amounts).Select(x => x.Field).Distinct())
                {
                    var limit = -reduction.Amounts.Where(x => x.Field == (sale ? field : JpkV7Fields.DebtorReduction)).Sum(x => x.Amount);
                    var excess = increases.SelectMany(x => x.Amounts).Where(x => x.Field == field).Sum(x => x.Amount) - limit;
                    if (excess > 0.01m * increases.Count) return string.Create(Polish, $"Zwiększenia po zapłacie przekraczają kwotę zmniejszenia o {excess:0.00} — sprawdź kwotę zapłaty.");
                }
            }
        }
        return null;
    }

    public static VatEntryCalculation Propose(VatEntrySource doc, IReadOnlyList<VatAdjustmentEntry> entries, VatBadDebtRequest request,
        IReadOnlyList<DateOnly> dueDates, DateOnly today)
    {
        var warnings = new List<string>();
        var blocking = new List<string>();
        void Note(string text) => warnings.Add(text);
        void Block(string text) { warnings.Add(text); blocking.Add(text); }
        VatEntryCalculation Result(VatEntryDraft? draft = null) => new(draft is null ? [] : [draft], [], [.. warnings], [.. blocking]);

        if (!Kinds.Contains(request.Kind)) { Block("Nieznany rodzaj korekty."); return Result(); }
        var sale = request.Kind is VatEntryEventKind.BadDebt or VatEntryEventKind.BadDebtPaid;
        var reduction = request.Kind is VatEntryEventKind.BadDebt or VatEntryEventKind.DebtorCorr;
        var side = sale ? Sale : Purchase;
        if (sale && doc.Direction == DocumentDirection.Purchase)
        {
            Block("Ulga na złe długi (art. 89a) dotyczy faktur sprzedaży.");
            return Result();
        }
        if (!sale && entries.Any(x => x.BuyerSide))
        {
            Block("Korekta dłużnika (art. 89b) dotyczy tylko faktur krajowych z VAT od sprzedawcy — nie WNT, importu usług ani odwrotnego obciążenia.");
            return Result();
        }
        var basis = entries.Where(x => x.Register == side && !x.BuyerSide &&
            x.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction or VatEntryEventKind.Imported).ToList();
        if (basis.Count == 0)
        {
            Block($"Dokument nie ma wierszy w ewidencji {(sale ? "sprzedaży" : "zakupu")} — najpierw ujmij go w ewidencji.");
            return Result();
        }
        decimal Sum(IEnumerable<VatAdjustmentEntry> rows, string field) => rows.SelectMany(x => x.Amounts).Where(x => x.Field == field).Sum(x => x.Amount);
        var basisTax = sale ? SalePairs.Sum(p => Sum(basis, p.Vat)) : Deducted.Sum(f => Sum(basis, f));
        if (basisTax == 0)
        {
            Block(sale ? "W ewidencji faktura nie ma VAT według stawek (K_16, K_18, K_20) — ulga jej nie dotyczy."
                : "Z faktury nie odliczono VAT (K_41, K_43) — korekty nie ma z czego zrobić.");
            return Result();
        }
        var summaries = doc.Summaries.Count > 0 ? doc.Summaries.Select(x => (x.Net ?? 0) + (x.Vat ?? 0))
            : doc.Lines.Where(x => x.CategoryId is not null).Select(x => (x.IsBeforeCorrection ? -1 : 1) * ((x.Net ?? 0) + (x.Vat ?? 0)));
        var gross = summaries.Sum();
        if (gross <= 0) { Block("Dokument nie ma dodatniej kwoty brutto — kwoty korekty wpisz ręcznie."); return Result(); }

        // Zapłata dotyczy wcześniejszego zmniejszenia; zwiększenia są ograniczone pozostałą kwotą (§7.11).
        VatAdjustmentEntry? related = null;
        var paidBefore = 0;
        var remaining = new Dictionary<string, decimal>();
        if (!reduction)
        {
            var reductionKind = sale ? VatEntryEventKind.BadDebt : VatEntryEventKind.DebtorCorr;
            var reductions = entries.Where(x => x.EventKind == reductionKind).ToList();
            related = request.RelatedEntryId is { } id ? reductions.FirstOrDefault(x => x.Id == id) : reductions.Count == 1 ? reductions[0] : null;
            if (related is null)
            {
                Block(reductions.Count == 0 ? $"Nie ma wiersza {(sale ? "ulgi na złe długi" : "korekty niezapłaconego zakupu")} — zapłata nie ma czego zwiększyć."
                    : "Dokument ma kilka korekt — wskaż, której dotyczy zapłata.");
                return Result();
            }
            var increases = entries.Where(x => x.RelatedEntryId == related.Id).ToList();
            paidBefore = increases.Count;
            foreach (var amount in related.Amounts)
            {
                var up = sale ? amount.Field : JpkV7Fields.DebtorPaidIncrease;
                remaining[up] = -amount.Amount - Sum(increases, up);
            }
        }

        // Kolejne zmniejszenie (np. następna rata) obejmuje najwyżej to, czego nie objęły wcześniejsze.
        var before = reduction ? entries.Count(x => x.EventKind == request.Kind) : 0;
        var open = gross;
        if (before > 0)
        {
            remaining = Reducible(entries, sale);
            var whole = sale ? SalePairs.Sum(p => Sum(basis, p.Net) + Sum(basis, p.Vat)) : basisTax;
            open = VatEntryCalculator.Round(gross * remaining.Values.Sum() / whole);
            if (open <= 0) { Block("Wcześniejsze korekty objęły już całą fakturę — nie ma czego zmniejszyć."); return Result(); }
        }

        var remainingTax = sale ? SalePairs.Sum(p => remaining.GetValueOrDefault(p.Vat)) : remaining.GetValueOrDefault(JpkV7Fields.DebtorPaidIncrease);
        var left = sale ? remaining.Values.Sum() : 0; // sprzedaż: pola netto i VAT razem dają brutto
        var value = request.Amount ?? (reduction ? open : sale ? left : VatEntryCalculator.Round(gross * remainingTax / basisTax));
        if (value <= 0) { Block("Kwota korekty musi być większa od zera."); return Result(); }
        if (value > gross) Block(string.Create(Polish, $"Kwota {value:0.00} przekracza brutto faktury {gross:0.00}."));
        var factor = value / gross;
        var sign = reduction ? -1 : 1;

        var amounts = new List<VatRegisterAmountItem>();
        if (sale)
        {
            var parts = SalePairs.Select(p => (NetField: p.Net, VatField: p.Vat, Net: Sum(basis, p.Net), Vat: Sum(basis, p.Vat)))
                .Where(x => x.Net != 0 || x.Vat != 0).ToList();
            var computed = parts.Select(x => (x.NetField, x.VatField, NetAmount: VatEntryCalculator.Round(x.Net * factor),
                VatAmount: VatEntryCalculator.Round(x.Vat * factor))).ToList();
            var target = VatEntryCalculator.Round(parts.Sum(x => x.Net + x.Vat) * factor);
            var difference = target - computed.Sum(x => x.NetAmount + x.VatAmount);
            if (difference != 0 && computed.Count > 0) computed[^1] = computed[^1] with { NetAmount = computed[^1].NetAmount + difference };
            foreach (var x in computed)
            {
                amounts.Add(new(x.NetField, sign * x.NetAmount));
                amounts.Add(new(x.VatField, sign * x.VatAmount));
            }
        }
        else amounts.Add(new(reduction ? JpkV7Fields.DebtorReduction : JpkV7Fields.DebtorPaidIncrease, sign * VatEntryCalculator.Round(basisTax * factor)));
        amounts = [.. amounts.Where(x => x.Amount != 0)];
        if (before > 0)
        {
            amounts = [.. amounts.Select(x => x with { Amount = -x.Amount })];
            Settle(amounts, remaining, value == open, 0.01m * (before + 1));
            var excess = amounts.Sum(x => Math.Max(0, x.Amount - remaining.GetValueOrDefault(x.Field)));
            if (excess > 0) Block(string.Create(Polish, $"Zmniejszenie przekracza o {excess:0.00} kwoty, których nie objęły wcześniejsze korekty tej faktury — zostało {open:0.00} brutto."));
            amounts = [.. amounts.Select(x => x with { Amount = -x.Amount })];
        }
        if (!reduction)
        {
            Settle(amounts, remaining, sale && value == left, 0.01m * (paidBefore + 1));
            var excess = amounts.Sum(x => Math.Max(0, x.Amount - remaining.GetValueOrDefault(x.Field)));
            if (excess > 0) Block(string.Create(Polish, $"Zwiększenie przekracza pozostałą kwotę zmniejszenia o {excess:0.00} — sprawdź kwotę zapłaty."));
        }

        int period;
        DateOnly? due = null, paid = null;
        if (reduction)
        {
            due = request.PaymentDueDate;
            if (due is null && dueDates.Count > 1) Block("Faktura ma kilka terminów płatności (raty) — wskaż termin raty, której dotyczy korekta.");
            if (blocking.Count > 0) return Result();
            due ??= dueDates.Count == 1 ? dueDates[0] : null;
            if (due is null)
            {
                Block("Podaj termin płatności — korekta przysługuje po 90 dniach od jego upływu (art. 89a ust. 1a, art. 89b ust. 1).");
                return Result();
            }
            else
            {
                var day90 = Day90(due.Value);
                var suggested = VatEntryCalculator.Period(day90);
                if (today < day90) Block($"90. dzień od terminu płatności mija {day90:dd.MM.yyyy} — korekta jeszcze nie przysługuje.");
                period = request.Period ?? suggested;
                if (period != suggested)
                    Note(sale ? $"Ulgę ujmuje się wyłącznie w miesiącu 90. dnia ({VatRegisterText.Period(suggested)}); późniejsza ulga to korekta pliku JPK za ten miesiąc (KIS 0112-KDIL1-1.4012.147.2025.2.AR)."
                        : $"Korekta dłużnika należy do miesiąca 90. dnia ({VatRegisterText.Period(suggested)}, art. 89b ust. 1).");
            }
            if (sale && doc.IssueDate is { } issued && period / 100 > issued.Year + 3)
                Block("Minęły 3 lata od końca roku wystawienia faktury — ulga nie przysługuje (art. 89a ust. 2 pkt 5).");
            if (sale)
                Note("Ulga przysługuje przy warunkach art. 89a ust. 2, 2a i 3 (m.in. należność niezapłacona i niezbyta do dnia złożenia JPK) — program ich nie sprawdza.");
            else Note("Nie koryguj, jeśli faktura została zapłacona do końca miesiąca 90. dnia (art. 89b ust. 1a); przy zapłacie części — kwota niezapłacona.");
        }
        else
        {
            paid = request.PaidDate;
            if (paid is null)
            {
                Block("Podaj datę zapłaty — zwiększenie ujmuje się w miesiącu zapłaty (art. 89a ust. 4, art. 89b ust. 4).");
                return Result();
            }
            period = request.Period ?? VatEntryCalculator.Period(paid.Value);
        }

        if (blocking.Count > 0) return Result();
        var draft = new VatEntryDraft(side, basis[0].VatRegisterId, period, doc.SaleDate ?? doc.IssueDate, doc.IssueDate, doc.ReceivedDate, false,
            [.. amounts.OrderBy(x => JpkV7Fields.Order(x.Field))], sale ? [BasisMarker] : [], [], [],
            EventKind: request.Kind, RelatedEntryId: related?.Id, PaymentDueDate: due, PaidDate: paid,
            Notes: string.Create(Polish, $"Kwota {(reduction ? "niezapłacona" : "zapłacona")}: {value:0.00} z {gross:0.00} brutto."));
        return Result(draft);
    }

    // Kolejne zapłaty zaokrąglają się osobno. Zapłata reszty bierze dokładnie pozostałe kwoty pól, a przy zapłacie części grosze ponad
    // pozostałą kwotę jednego pola przechodzą do drugiego — inaczej ostatniej raty nie dałoby się ująć.
    private static void Settle(List<VatRegisterAmountItem> amounts, Dictionary<string, decimal> remaining, bool rest, decimal slack)
    {
        if (rest || (amounts.Count == 1 && remaining.Count == 1 && Math.Abs(remaining.GetValueOrDefault(amounts[0].Field) - amounts[0].Amount) <= slack))
        {
            amounts.Clear();
            amounts.AddRange(remaining.Where(x => x.Value != 0).Select(x => new VatRegisterAmountItem(x.Key, x.Value)));
            return;
        }
        for (var i = 0; i < amounts.Count; i++)
        {
            var over = amounts[i].Amount - remaining.GetValueOrDefault(amounts[i].Field);
            if (over <= 0 || over > slack) continue;
            var other = amounts.FindIndex(x => x.Field != amounts[i].Field && x.Amount + over <= remaining.GetValueOrDefault(x.Field));
            if (other < 0) continue;
            amounts[i] = amounts[i] with { Amount = amounts[i].Amount - over };
            amounts[other] = amounts[other] with { Amount = amounts[other].Amount + over };
        }
    }
}
