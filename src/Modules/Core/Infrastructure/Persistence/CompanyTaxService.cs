using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-084 §11.9 i ADR-085 §5.2: odczyt „Cała firma”. Rozliczenia osób podaje ten sam odczyt co „Wszyscy podatnicy” (Everyone), a kwoty firmy — księga albo ewidencja
// przychodów, bez przeliczania przez udziały. Niczego nie zapisuje.
public sealed class CompanyTaxService(CompanyDbContext db, TimeProvider clock, TaxRuleBook book, IExchangeRateReader rates)
{
    private readonly TaxItemStore _store = new(db, clock);

    public async Task<CompanyTaxYearResponse> IncomeTax(int year, IReadOnlyDictionary<int, bool>? yearEndInventory, CancellationToken ct)
    {
        var people = await new IncomeTaxService(db, clock, book).Everyone(year, yearEndInventory, ct);
        var (ledger, records) = (await Ledger(year, ct), await Records(year, ct));
        // Miesiąc, w którym nikt nie rozlicza się na tym ekranie (np. ryczałt do zmiany formy).
        string? Outside(int period)
        {
            IncomeTaxMonthSummary[] months = [.. people.SelectMany(x => x.Months).Where(x => x.Period == period)];
            return months.Length == 0 || !months.All(x => x.State is IncomeTaxMonthStates.OtherForm or IncomeTaxMonthStates.NoForm) ? null
                : months.FirstOrDefault(x => x.Form is not null)?.Form is { } form ? $"poza zaliczkami: {IncomeTaxForms.Label(form)}" : "nie ustalono formy opodatkowania";
        }
        CompanyTaxMonth[] amounts = [.. Enumerable.Range(1, 12).Select(x => year * 100 + x).Select(x => new CompanyTaxMonth(x, ledger.GetValueOrDefault(x).Revenue, ledger.GetValueOrDefault(x).Costs, Outside: Outside(x)))];
        string[] info = people.SelectMany(x => x.Months).Any(x => x.ToDate is { InventoryDifference: not 0 })
            ? ["Zaliczki wspólników uwzględniają różnicę spisów z natury. W przychodach i kosztach firmy jej nie ma."] : [];
        return await Response(year, people[0].Owners, [.. ledger.Keys], amounts,
            [.. people.Where(x => x.ContactId is not null).Select(x => new CompanyTaxPerson(Name(x.Owners, x.ContactId), x.Mode, x.Problem,
                [.. x.Periods.Select(p => new CompanyTaxSettlement(p.Values.Period, p.Values.Due, p.Values.Remaining, p.Values.Blocking))], Payments(x.Payments)))],
            people[0].Problem, info, [TurnoverLimitKinds.Books], people.Select(x => x.Form).FirstOrDefault(x => x is not null) ?? IncomeTaxForms.Scale,
            ledger.Values.Sum(x => x.Revenue) + records.Values.Sum(x => x.Sum(a => a.Amount)), people[0].Years, ct);
    }

    public async Task<CompanyTaxYearResponse> LumpSum(int year, CancellationToken ct)
    {
        var people = await new LumpSumService(db, clock, book).Everyone(year, ct);
        var (ledger, records) = (await Ledger(year, ct), await Records(year, ct));
        CompanyTaxMonth[] amounts = [.. Enumerable.Range(1, 12).Select(x => year * 100 + x).Select(x => records.TryGetValue(x, out var own) ? new CompanyTaxMonth(x, own.Sum(a => a.Amount), null, own) : new(x, 0, null))];
        string[] info = people.Any(x => x.Rents.Length > 0) ? ["Ryczałt wspólników obejmuje także ich najem prywatny. W przychodach firmy go nie ma."] : [];
        return await Response(year, people[0].Owners, [.. records.Keys], amounts,
            [.. people.Where(x => x.ContactId is not null).Select(x => new CompanyTaxPerson(Name(x.Owners, x.ContactId), x.Mode, x.Problem,
                [.. x.Periods.Select(p => new CompanyTaxSettlement(p.Values.Period, p.Values.Due, p.Values.Remaining, p.Values.Blocking))], Payments(x.Payments)))],
            people[0].Problem, info, [TurnoverLimitKinds.LumpSum, TurnoverLimitKinds.Books], IncomeTaxForms.LumpSum,
            ledger.Values.Sum(x => x.Revenue) + records.Values.Sum(x => x.Sum(a => a.Amount)), people[0].Years, ct);
    }

    private static string Name(IncomeTaxOwner[] owners, int? contactId) => owners.First(x => x.ContactId == contactId).Name;

    private static IncomeTaxPaymentAmount[] Payments(IncomeTaxPaymentItem[] items) => [.. items.Select(x => new IncomeTaxPaymentAmount(x.Value.Period, x.Value.Amount ?? 0))];

    private async Task<CompanyTaxYearResponse> Response(int year, IncomeTaxOwner[] owners, int[] withData, CompanyTaxMonth[] amounts, CompanyTaxPerson[] people, string? withoutOwners,
        string[] info, string[] limits, string form, decimal revenue, int[] years, CancellationToken ct)
    {
        var rules = book.For(form, year * 100 + 12);
        var (exact, earlier) = (await rates.OnDate("EUR", "A", TurnoverLimits.RateDay(year), ct), await rates.OnDate("EUR", "A", TurnoverLimits.RateDay(year - 1), ct));
        // Kurs poprzedniego października tylko przed ogłoszeniem właściwego — brak kursu z dnia, który już minął, jest brakiem danych.
        var today = PolishTime.Today(clock);
        if (TurnoverLimits.RateDay(year) < today) earlier = null;
        return new(year, owners, CompanyTaxYear.Build(year, _store.LastPeriod(year, withData), amounts, people), owners.Length == 0 ? withoutOwners : CompanyTaxYear.Problems(people), info,
            [.. limits.Select(x => TurnoverLimits.Build(x, year, revenue, rules, exact, earlier, today))])
        { Years = years };
    }

    private async Task<Dictionary<int, (decimal Revenue, decimal Costs)>> Ledger(int year, CancellationToken ct)
    {
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        return (await db.KpirEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december).GroupBy(x => x.Period)
            .Select(g => new
            {
                g.Key,
                Revenue = g.Sum(x => (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0)),
                Costs = g.Sum(x => (x.PurchaseGoods ?? 0) + (x.IncidentalCosts ?? 0) + (x.Salaries ?? 0) + (x.OtherExpenses ?? 0))
            }).ToListAsync(ct)).ToDictionary(x => x.Key, x => (x.Revenue, x.Costs));
    }

    private async Task<Dictionary<int, LumpSumAmount[]>> Records(int year, CancellationToken ct)
    {
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        return (await db.RevenueEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december).SelectMany(x => x.Amounts, (x, a) => new { x.Period, a.Rate, a.Amount })
            .GroupBy(x => new { x.Period, x.Rate }).Select(g => new { g.Key.Period, g.Key.Rate, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct))
            .GroupBy(x => x.Period).ToDictionary(g => g.Key, g => g.Select(x => new LumpSumAmount(x.Rate, x.Amount)).ToArray());
    }
}
