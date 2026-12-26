using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-103 §4: dane zeznania z tych samych obliczeń co ekrany zaliczek i ryczałtu — rok ze spisem na 31 grudnia, kwoty od początku roku.
// Program niczego nie zakłada: okres wstrzymany albo brak ustawień trafia do Problems i wstrzymuje plik.
internal sealed class TaxReturnReader(CompanyDbContext db, TimeProvider clock, TaxRuleBook book)
{
    public async Task<(IncomeTaxOwner[] Owners, int? ContactId, string? Form)> Taxpayer(int year, int? contactId, string? form, CancellationToken ct)
    {
        var store = new TaxItemStore(db, clock);
        var owners = await store.Owners(ct);
        if (TaxItemStore.Taxpayer(year, contactId, owners) is not { } id) return (owners, null, form);
        return (owners, id, form ?? TaxReturnForms.FormOf(Forms(year, owners.Single(x => x.ContactId == id), await store.Firm(ct)).LastOrDefault()));
    }

    // Formy opodatkowania właściciela w kolejnych miesiącach roku.
    private static string[] Forms(int year, IncomeTaxOwner owner, IncomeTaxFirmTerms[] firm) => [.. Enumerable.Range(1, 12).Select(x => year * 100 + x).Select(month =>
        TaxYearSettingRules.EffectiveFor(firm, x => x.FromPeriod, month)?.Form is { } form
            ? IncomeTaxForms.KeepsKpir(form) ? OwnerTaxRules.EffectiveFor(owner.Terms, month)?.IncomeTaxForm ?? form : form : null).OfType<string>()];

    private static decimal Column(TaxStepResult[]? steps, string column) => (steps ?? [])
        .Where(x => x.Place == TaxRulePlaces.Base && x.Action == TaxRuleActions.Deduct && x.Column == column).Sum(x => Math.Min(x.Amount, x.Limit ?? x.Amount));

    // Żądane zmniejszenie za niezapłacone faktury (przed ograniczeniem): krok zapisuje zwiększenie minus zmniejszenie.
    private static decimal Decrease(TaxStepResult[]? steps, decimal increase, decimal used) =>
        (steps ?? []).FirstOrDefault(x => x.Action == TaxRuleActions.Unpaid) is { } step ? increase - step.Amount : used;

    public async Task<TaxReturnLedger> Read(int year, string form, int contactId, IncomeTaxOwner[] owners, CancellationToken ct)
    {
        var taxForm = form switch { TaxReturnForms.LumpSum => IncomeTaxForms.LumpSum, TaxReturnForms.Linear => IncomeTaxForms.Linear, _ => IncomeTaxForms.Scale };
        var (person, firm) = await Person(year, contactId, owners, ct);
        var active = Forms(year, owners.Single(x => x.ContactId == contactId), await new TaxItemStore(db, clock).Firm(ct)).Contains(taxForm);
        var ledger = new TaxReturnLedger(year, person, firm, Rules: book.For(taxForm, year * 100 + 12), HasLedger: false);
        return form == TaxReturnForms.LumpSum ? await LumpSum(ledger, contactId, active, ct) : await IncomeTax(ledger, contactId, active, taxForm, ct);
    }

    private async Task<(TaxReturnPerson, TaxReturnFirm)> Person(int year, int contactId, IncomeTaxOwner[] owners, CancellationToken ct)
    {
        var lastDay = new DateOnly(year, 12, 31);
        var company = await db.Contractors.AsNoTracking().Where(x => x.Id == 0)
            .Select(x => new { x.TaxId, x.LegalFormId, Name = CompanyDbContext.ContractorNameOn(x.Id, lastDay) }).SingleOrDefaultAsync(ct);
        var x = await db.ContractorContacts.AsNoTracking().SingleAsync(c => c.Id == contactId, ct);
        var office = x.TaxOfficeCode ?? await db.CompanyProfiles.AsNoTracking().Select(p => p.IncomeTaxOfficeCode).SingleAsync(ct);
        var sole = owners.Length <= 1 && company?.LegalFormId is null or LegalForm.NaturalPersonId;
        // Własny NIP podatnika; numer firmy jest jego numerem tylko w firmie jednej osoby fizycznej (jak w ADR-101).
        var taxId = PolishNip.Digits(x.TaxId) ?? (sole ? PolishNip.Digits(company?.TaxId) : null);
        var owner = owners.Single(o => o.ContactId == contactId);
        var shares = Enumerable.Range(1, 12).Select(m => OwnerTaxRules.ShareFor(owner.Terms, owners.Length, year * 100 + m)).Where(s => s.Numerator > 0).Distinct().ToArray();
        return (new(taxId, Text(x.FirstName), Text(x.Name), x.BirthDate, new(Text(x.Street), Text(x.BuildingNo), Text(x.ApartmentNo), Text(x.PostalCode), Text(x.City), Text(x.CountryCode)),
                Text(x.Email), Text(x.Phone), Text(office)),
            new(company?.Name, PolishNip.Digits(company?.TaxId), sole, shares is [var share] ? decimal.Round(share.Numerator * 100m / share.Denominator, 2, MidpointRounding.AwayFromZero) : null));
    }

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // Kwoty miesięcy: okres wstrzymany jest nieznany (null), a miesiąc bez okresu (np. w środku kwartału) — zerem.
    private static decimal?[] Due(IEnumerable<(int Period, decimal? Due)> periods)
    {
        var known = periods.ToDictionary(x => x.Period % 100, x => x.Due);
        return [.. Enumerable.Range(1, 12).Select(x => known.TryGetValue(x, out var due) ? due : 0)];
    }

    private static decimal[] Paid(IEnumerable<IncomeTaxPaymentItem> payments)
    {
        var known = payments.ToLookup(x => x.Value.Period % 100, x => x.Value.Amount ?? 0);
        return [.. Enumerable.Range(1, 12).Select(x => known[x].Sum())];
    }

    private static string Outside(string form) => $"Działalności tej firmy nie ma w zeznaniu, bo podatnik nie rozlicza jej według formy z {form}. Uzupełnij zeznanie samodzielnie.";

    private static string[] Blocked(IEnumerable<(int Period, string[] Blocking)> periods, string what) =>
        periods.FirstOrDefault(x => x.Blocking.Length > 0) is { Blocking: { } reasons } first ? [.. reasons.Select(x => $"{what} ({ClosedPeriodAreas.Month(first.Period)}): {x}")] : [];

    private async Task<TaxReturnLedger> IncomeTax(TaxReturnLedger ledger, int contactId, bool active, string taxForm, CancellationToken ct)
    {
        if (!active) return ledger with { Notes = [Outside(TaxReturnForms.FormOf(taxForm)!)] };
        var data = await new IncomeTaxService(db, clock, book).Year(ledger.Year, contactId, true, ct);
        if (data.Periods.LastOrDefault()?.Values is not { } last) return ledger with { Problems = [data.Problem ?? "Nie ma obliczenia zaliczek za ten rok."] };
        var (january, december) = (ledger.Year * 100 + 1, ledger.Year * 100 + 12);
        var firm = await db.KpirEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december).GroupBy(_ => 1).Select(g => new
        {
            Revenue = g.Sum(x => (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0)),
            Costs = g.Sum(x => (x.PurchaseGoods ?? 0) + (x.IncidentalCosts ?? 0) + (x.Salaries ?? 0) + (x.OtherExpenses ?? 0))
        }).SingleOrDefaultAsync(ct);
        var inventories = await new KpirInventoryService(db, clock).List(ledger.Year, ledger.Year, ct);
        var closing = inventories.Where(x => x.Date == new DateOnly(ledger.Year, 12, 31) && x.Reason is KpirInventoryReasons.YearEnd or KpirInventoryReasons.Monthly or KpirInventoryReasons.TaxOffice)
            .OrderBy(x => x.Id).LastOrDefault();
        var difference = closing is not null && IncomeTaxSetup.Opening(ledger.Year, inventories) is { } opening ? closing.Total - opening.Total : 0;
        decimal Sum(string kind) => data.Adjustments.Where(x => x.Value.Kind == kind).Sum(x => x.Value.Amount ?? 0);
        var notes = new List<string>();
        if (closing is null) notes.Add($"Nie ma spisu z natury na 31 grudnia {ledger.Year} r., więc koszty są bez różnicy remanentów. Dodaj spis w księdze (Spis z natury), także zerowy.");
        if (TaxStepResult.TaxDeduction(last.Steps) > 0) notes.Add("W zaliczkach są odliczenia od podatku. Zeznanie wymaga wskazania ulgi — wpisz ją w załączniku PIT/O.");
        return ledger with
        {
            HasLedger = true,
            IsQuarterly = data.Mode == AdvancePaymentModes.Quarterly,
            IsSimplified = data.Mode == AdvancePaymentModes.Simplified,
            FirmRevenue = firm?.Revenue ?? 0,
            FirmCosts = (firm?.Costs ?? 0) - difference,
            OwnRevenue = last.Revenue,
            OwnCosts = last.Costs - last.InventoryDifference,
            OpeningRevenue = Sum(TaxAdjustmentKinds.OpeningRevenue),
            OpeningCosts = Sum(TaxAdjustmentKinds.OpeningCosts),
            OtherRevenue = Sum(TaxAdjustmentKinds.OtherRevenue),
            OtherCosts = Sum(TaxAdjustmentKinds.OtherCosts),
            Loss = Column(last.Steps, TaxRuleColumns.Loss),
            Social = Column(last.Steps, TaxRuleColumns.Social),
            Health = Column(last.Steps, TaxRuleColumns.Health),
            OtherDeduction = Column(last.Steps, TaxRuleColumns.Other),
            UnpaidIncrease = last.UnpaidIncrease,
            UnpaidDecrease = Decrease(last.Steps, last.UnpaidIncrease, last.UnpaidDecrease),
            Due = Due(data.Periods.Select(x => (x.Values.Period, x.Values.Due))),
            Paid = Paid(data.Payments),
            OpeningAdvance = Sum(TaxAdjustmentKinds.OpeningAdvance),
            AdvanceTax = last.Period == december ? last.Tax : null,
            Problems = Blocked(data.Periods.Select(x => (x.Values.Period, x.Values.Blocking)), "Zaliczki"),
            Notes = [.. notes]
        };
    }

    private async Task<TaxReturnLedger> LumpSum(TaxReturnLedger ledger, int contactId, bool active, CancellationToken ct)
    {
        var data = await new LumpSumService(db, clock, book).Year(ledger.Year, contactId, ct);
        if ((data.Annual ?? data.Periods.LastOrDefault()?.Values) is not { } last)
            return active ? ledger with { Problems = [data.Problem ?? "Nie ma obliczenia ryczałtu za ten rok."] } : ledger with { Notes = [Outside(TaxReturnForms.LumpSum)] };
        var (january, december) = (ledger.Year * 100 + 1, ledger.Year * 100 + 12);
        var firm = (await db.RevenueEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december).SelectMany(x => x.Amounts).GroupBy(x => x.Rate)
            .Select(g => new { g.Key, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct)).ToDictionary(x => x.Key, x => x.Amount);
        decimal Sum(string kind) => data.Adjustments.Where(x => x.Value.Kind == kind).Sum(x => x.Value.Amount ?? 0);
        var other = data.Adjustments.Where(x => x.Value.Kind == LumpSumAdjustmentKinds.OtherRevenue).ToLookup(x => x.Value.Rate ?? 0, x => x.Value.Amount ?? 0);
        var own = last.Rows.Where(x => x.Source == LumpSumSources.Business).ToDictionary(x => x.Rate, x => x.Revenue - other[x.Rate].Sum());
        var notes = new List<string>();
        if (!active && own.Count == 0) notes.Add("Zeznanie obejmuje najem prywatny. Działalność tej firmy podatnik rozlicza w innym zeznaniu.");
        if (!ledger.Firm.IsSole && Sum(LumpSumAdjustmentKinds.OpeningRevenue) > 0) notes.Add("Przychody sprzed pracy w programie są wpisane tylko dla podatnika. Dopisz przychody całej spółki w załączniku PIT-28/B.");
        if (last.TaxDeduction > 0) notes.Add("W rozliczeniu ryczałtu są odliczenia od podatku. Zeznanie wymaga wskazania ulgi — wpisz ją w załączniku PIT/O.");
        return ledger with
        {
            HasLedger = active,
            IsQuarterly = data.Mode == AdvancePaymentModes.Quarterly,
            Rates = [.. own.Keys.Union(firm.Keys).OrderByDescending(x => x).Select(x => new TaxReturnRate(x, active ? firm.GetValueOrDefault(x) : 0, own.GetValueOrDefault(x)))],
            Rents = [.. last.Rows.Where(x => x.Source == LumpSumSources.Rent).Select(x => new LumpSumAmount(x.Rate, x.Revenue))],
            OtherRevenue = Sum(LumpSumAdjustmentKinds.OtherRevenue),
            Loss = Column(last.Steps, TaxRuleColumns.Loss),
            Social = Column(last.Steps, TaxRuleColumns.Social),
            Health = Column(last.Steps, TaxRuleColumns.Health),
            OtherDeduction = Column(last.Steps, TaxRuleColumns.Other),
            UnpaidIncrease = last.UnpaidIncrease,
            UnpaidDecrease = Decrease(last.Steps, last.UnpaidIncrease, last.UnpaidDecrease),
            Due = Due(data.Periods.Select(x => (x.Values.Period, x.Values.Due))),
            Paid = Paid(data.Payments),
            OpeningAdvance = Sum(LumpSumAdjustmentKinds.OpeningDue),
            AdvanceTax = last.Period == december ? last.Tax : null,
            Problems = Blocked(data.Periods.Select(x => (x.Values.Period, x.Values.Blocking)), "Ryczałt"),
            Notes = [.. notes]
        };
    }
}
