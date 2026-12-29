using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// Ustawienie firmy od miesiąca (ADR-081): forma opodatkowania i sposób wpłacania zaliczek.
public sealed record IncomeTaxFirmTerms(int FromPeriod, string Form, string? AdvancePayments);

public sealed record IncomeTaxOwnedContribution(int? ContactId, IncomeTaxContribution Value);

// Dane firmy i podatnika odczytane z bazy — jeszcze bez rozstrzygnięć.
public sealed record IncomeTaxSource(int Year, int LastPeriod, int ContactId, IncomeTaxOwner[] Owners, IncomeTaxFirmTerms[] Firm,
    IncomeTaxMonth[] Ledger, IncomeTaxOwnedContribution[] Contributions, IncomeTaxAdjustmentAmount[] Adjustments, IncomeTaxPaymentAmount[] Payments,
    decimal LossDeduction, KpirInventorySummary[] Inventories, IncomeTaxSimplifiedBase[] SimplifiedBases, bool YearEndInventory,
    TaxOwnAmount[]? Own = null);

// ADR-084 §3 pkt 3 i §4: dane wejściowe kalkulatora z ustawień firmy, udziałów i składek. Brak albo niejednoznaczność danych
// daje Problem (nie ma czego liczyć) albo przeszkodę od miesiąca w danych wejściowych — program niczego nie zakłada.
public static class IncomeTaxSetup
{
    private static int Month(DateOnly date) => date.Year * 100 + date.Month;

    // Spis otwierający rok podatkowy: na początek roku albo na dzień rozpoczęcia działalności czy przejścia z ryczałtu.
    public static KpirInventorySummary? Opening(int year, KpirInventorySummary[] inventories) => KpirInventoryRules.Opening(year, inventories)
        ?? inventories.Where(x => x.Date.Year == year && x.Reason is KpirInventoryReasons.BusinessStart or KpirInventoryReasons.LumpSumLoss)
            .OrderBy(x => x.Date).ThenBy(x => x.Id).LastOrDefault(x => x.Date.Year == year);

    public static int[] MonthsOf(int year) => [.. Enumerable.Range(1, 12).Select(x => year * 100 + x)];

    // Forma i sposób wpłat właściciela w miesiącu: jego wpis, a bez niego ustawienie firmy.
    private static IncomeTaxFirmTerms? Firm(IncomeTaxSource source, int month) => TaxYearSettingRules.EffectiveFor(source.Firm, x => x.FromPeriod, month);

    public static string? FormFor(IncomeTaxSource source, IncomeTaxOwner owner, int month) => Firm(source, month)?.Form is { } firm
        ? IncomeTaxForms.KeepsKpir(firm) ? OwnerTaxRules.EffectiveFor(owner.Terms, month)?.IncomeTaxForm ?? firm : firm : null;

    // Miesiące, które obejmują zaliczki: pierwszy nieprzerwany ciąg miesięcy na skali albo podatku liniowym.
    public static int[] ActiveMonths(IncomeTaxSource source, IncomeTaxOwner owner) => [.. MonthsOf(source.Year)
        .SkipWhile(x => !IncomeTaxForms.KeepsKpir(FormFor(source, owner, x))).TakeWhile(x => IncomeTaxForms.KeepsKpir(FormFor(source, owner, x)))];

    // Kwoty księgi tych miesięcy z udziałem właściciela — także miesiące bez wpisów, do ostatniego rozliczanego.
    public static IncomeTaxMonth[] Ledger(IncomeTaxSource source, IncomeTaxOwner owner, int[] active) => [.. active.Where(x => x <= source.LastPeriod).Select(period =>
    {
        var row = source.Ledger.SingleOrDefault(x => x.Period == period);
        var (n, d) = OwnerTaxRules.ShareFor(owner.Terms, source.Owners.Length, period);
        return new IncomeTaxMonth(period, row?.Revenue ?? 0, row?.Costs ?? 0, n, d);
    })];

    public static (string? Problem, IncomeTaxInput? Input) Build(TaxRuleBook book, IncomeTaxSource source)
    {
        var year = source.Year;
        if (!OwnerTaxRules.Forms.Any(x => book.Years(x).Contains(year)))
            return ($"Nie ma reguł podatkowych na {year} r. — program zaliczek nie oblicza. Zestaw dodaje administrator (Ustawienia instalacji → Reguły podatkowe).", null);
        if (source.Owners.SingleOrDefault(x => x.ContactId == source.ContactId) is not { } owner)
            return ("Nie ma podatnika. Na karcie własnej firmy (Kontakty) dodaj kontakt ze stanowiskiem „Właściciel”.", null);

        string? Form(int month) => FormFor(source, owner, month);
        string? Mode(int month) => OwnerTaxRules.EffectiveFor(owner.Terms, month)?.AdvancePayments ?? Firm(source, month)?.AdvancePayments;

        var active = ActiveMonths(source, owner);
        if (active.Length == 0)
            return (Form(year * 100 + 12) is { } other
                ? $"W {year} r. forma opodatkowania to „{IncomeTaxForms.Label(other)}”. Ten ekran liczy zaliczki na skali i podatku liniowym."
                : $"Nie ustalono formy opodatkowania na {year} r. (Ustawienia firmy → Podatki).", null);
        var first = active[0];
        var last = Math.Min(source.LastPeriod, active[^1]);
        if (last < first) return ($"Opodatkowanie na skali albo liniowo zaczyna się od {ClosedPeriodAreas.Month(first)} — nie ma jeszcze czego liczyć.", null);
        if (active.Select(Form).Distinct().Count() > 1)
            return ($"W {year} r. forma właściciela „{owner.Name}” zmienia się między skalą a podatkiem liniowym. Wybór formy dotyczy całego roku — popraw ustawienia.", null);
        var modes = active.Select(Mode).Distinct().ToArray();
        if (modes.Contains(null))
            return ($"Nie ustalono, jak właściciel „{owner.Name}” wpłaca zaliczki w {year} r. — miesięcznie, kwartalnie czy w formie uproszczonej (Ustawienia firmy → Podatki albo kontakt „Właściciel”).", null);
        if (modes.Length > 1)
            return ($"Sposób wpłacania zaliczek właściciela „{owner.Name}” zmienia się w trakcie {year} r. Powinien być jeden na cały rok — popraw ustawienia.", null);

        var problems = new List<IncomeTaxProblem>();
        // Księga w miesiącach bez ustalonej formy (przed pierwszym okresem) nie może po cichu wypaść z obliczenia.
        if (source.Ledger.Where(x => x.Period < first && Form(x.Period) is null && (x.Revenue != 0 || x.Costs != 0)).Select(x => x.Period).Order().ToArray() is { Length: > 0 } unset)
            problems.Add(new(first, $"Księga ma wpisy w miesiącach bez ustalonej formy opodatkowania ({string.Join(", ", unset.Select(ClosedPeriodAreas.Month))}) — uzupełnij Ustawienia firmy → Podatki."));
        // Tak samo wpisy w miesiącach innej formy (np. ryczałtu) — jak LumpSumSetup przy ewidencji przychodów.
        if (source.Ledger.Where(x => x.Period / 100 == year && !active.Contains(x.Period) && Form(x.Period) is not null && (x.Revenue != 0 || x.Costs != 0))
            .Select(x => x.Period).Order().ToArray() is { Length: > 0 } outside)
            problems.Add(new(Math.Max(first, outside[0]), $"Księga ma wpisy w miesiącach, w których forma opodatkowania to nie skala ani podatek liniowy ({string.Join(", ", outside.Select(ClosedPeriodAreas.Month))}) — popraw wpisy albo formę opodatkowania (Ustawienia firmy → Podatki)."));

        // Udziały: w każdym miesiącu razem 100 %.
        var all = source.Owners.Select(x => (OwnerTaxTerms[]?)x.Terms).ToList();
        if (active.Where(x => x <= last && !OwnerTaxRules.IsWhole(all, x)).Select(x => (int?)x).FirstOrDefault() is { } wrong)
            problems.Add(new(wrong, $"Udziały właścicieli w {ClosedPeriodAreas.Month(wrong)} nie dają razem 100% — uzupełnij je na karcie własnej firmy (Kontakty → Właściciel)."));
        (int Numerator, int Denominator) Share(IncomeTaxOwner person, int month) => OwnerTaxRules.ShareFor(person.Terms, source.Owners.Length, month);
        var ledger = Ledger(source, owner, active);

        // Składki: wskazany właściciel albo — gdy jest tylko jeden wspólnik — on; inaczej nie wiadomo, czyja.
        var form = Form(first)!;
        if (!book.Years(form).Contains(year))
            return ($"Nie ma reguł na {year} r. dla formy „{IncomeTaxForms.Label(form)}” — zestaw dodaje administrator (Ustawienia instalacji → Reguły podatkowe).", null);
        // Składka zdrowotna liczy się tylko tam, gdzie reguły któregoś okresu roku z niej korzystają (na skali do 2021 r.).
        var withHealth = active.Any(x => book.For(form, x)?.Uses(TaxRuleNames.Health) == true);
        var partners = source.Owners.Where(x => active.Any(m => Share(x, m).Numerator > 0)).Select(x => x.ContactId).ToArray();
        var contributions = new List<IncomeTaxContribution>();
        foreach (var (contactId, value) in source.Contributions.Where(x => x.Value.PaidOn.Year == year).OrderBy(x => x.Value.PaidOn))
        {
            if (value.Treatment == SocialContributionTreatments.Elsewhere || (value.Kind == SocialContributionKinds.Health && !withHealth)) continue;
            if (contactId == owner.ContactId || (contactId is null && partners.Length == 1 && partners[0] == owner.ContactId)) contributions.Add(value);
            else if (contactId is null && partners.Length != 1)
                problems.Add(new(Math.Max(first, Month(value.PaidOn)), "Są składki ZUS bez wskazanego właściciela — uzupełnij kolumnę „Właściciel” (Składki ZUS)."));
        }
        if (first % 100 > 1 && Form(first - 1) == IncomeTaxForms.LumpSum && contributions.Any(x => Month(x.PaidOn) < first && x.Treatment == SocialContributionTreatments.Deduct))
            problems.Add(new(first, $"Przed {ClosedPeriodAreas.Month(first)} był ryczałt. Składki odliczone od ryczałtu oznacz jako „Odliczona gdzie indziej”, inaczej odejmą się drugi raz.", false));

        // Spisy z natury na ostatni dzień miesiąca; początkowy — na 1 stycznia (31 grudnia) albo na dzień rozpoczęcia czy zmiany formy.
        var closing = new List<IncomeTaxInventory>();
        foreach (var item in source.Inventories.Where(x => x.Date.Year == year && x.Date.AddDays(1).Day == 1).OrderBy(x => x.Date).ThenBy(x => x.Id))
        {
            if (item.Reason is KpirInventoryReasons.Monthly or KpirInventoryReasons.TaxOffice or KpirInventoryReasons.YearEnd)
            {
                closing.Add(new(Month(item.Date), item.Reason, item.Total));
                if (KpirInventoryRules.UnpricedText(item) is { } missing) problems.Add(new(Month(item.Date), missing, false));
            }
            else if (item.Reason is KpirInventoryReasons.Liquidation or KpirInventoryReasons.PartnerChange or KpirInventoryReasons.ShareChange)
                problems.Add(new(Month(item.Date), $"Spis z natury z {item.Date:dd.MM.yyyy} ({KpirInventoryReasons.Label(item.Reason)}) nie wchodzi do zaliczki; program włącza spisy miesięczne i zarządzone przez urząd.", false));
        }
        var opening = Opening(year, source.Inventories);
        if (opening is not null && KpirInventoryRules.UnpricedText(opening) is { } unpriced) problems.Add(new(first, unpriced, false));

        return (null, new IncomeTaxInput(year, form, modes[0]!, first, last, ledger, [.. contributions], source.Adjustments, source.Payments,
            source.LossDeduction, opening?.Total, [.. closing], source.YearEndInventory, source.SimplifiedBases, [.. problems], source.Own));
    }
}
