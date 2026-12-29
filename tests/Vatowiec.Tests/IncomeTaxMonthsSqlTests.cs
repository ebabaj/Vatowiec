using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §11.7: zestawienie 12 miesięcy z prawdziwej bazy — zgodne z sumami księgi (KpirEntryService) i z zaliczkami miesięcznymi oraz
// kwartalnymi dwojga wspólników. Rok 2027, kwoty fikcyjne; wszystko w transakcji wycofywanej na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class IncomeTaxMonthsSqlTests
{
    [PreservedVatSqlFact]
    public async Task TwelveMonths_AgreeWithLedgerAndAdvances_AllRolledBack()
    {
        var ct = CancellationToken.None;
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>(transaction.CompanyOptions).Options,
            new CompanyContext(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001")));
        await db.KpirEntries.Where(x => x.Period >= 202701 && x.Period <= 202712).ExecuteDeleteAsync();
        await db.SocialContributions.Where(x => x.PaidOn >= new DateOnly(2027, 1, 1) && x.PaidOn <= new DateOnly(2027, 12, 31)).ExecuteDeleteAsync();
        await db.TaxYearSettings.ExecuteDeleteAsync();
        await db.KpirInventories.ExecuteDeleteAsync();
        await db.ContractorContacts.Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).ExecuteDeleteAsync();

        ContractorContact Partner(string name, int before, int after)
        {
            var contact = new ContractorContact(0, name) { FirstName = "Osoba", PositionId = ContactPosition.OwnerId };
            contact.OwnerTerms.Add(new() { FromPeriod = 202701, ShareNumerator = before, ShareDenominator = 3 });
            contact.OwnerTerms.Add(new() { FromPeriod = 202705, ShareNumerator = after, ShareDenominator = 3 });
            db.ContractorContacts.Add(contact);
            return contact;
        }
        ContractorContact[] partners = [Partner("Pierwsza", 1, 2), Partner("Druga", 2, 1)];
        var setting = new TaxYearSetting { Year = 2027, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.Scale, AdvancePayments = AdvancePaymentModes.Quarterly };
        db.TaxYearSettings.Add(setting);
        var kind = (await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS")).Id;
        // Każdy miesiąc do sierpnia oprócz lutego i czerwca (bez obrotów); w marcu strata.
        foreach (var (month, revenue, costs) in new[] { (1, 30_000.01m, 9_999.99m), (3, 5_000.55m, 17_000.10m), (4, 80_000.07m, 20_000.02m), (5, 41_000.01m, 1_000m), (7, 60_000.05m, 15_000.01m), (8, 1_000.01m, 0m) })
        {
            var document = new Document { DocumentKindId = kind, Number = $"FIX-ADR084-M/{month}", IssueDate = new(2027, month, 10) };
            db.Documents.Add(document);
            await db.SaveChangesAsync(ct);
            db.KpirEntries.Add(new KpirEntry { DocumentId = document.Id, Period = 202700 + month, EventDate = new(2027, month, 10), ProofNumber = document.Number, SalesRevenue = revenue - 0.01m, OtherRevenue = 0.01m, PurchaseGoods = costs / 2, OtherExpenses = costs - costs / 2 });
        }
        await db.SaveChangesAsync(ct);

        var tax = new IncomeTaxService(db, TimeProvider.System, TaxRuleBook.BuiltIn);
        var ledger = new KpirEntryService(db, TimeProvider.System);
        var years = new List<IncomeTaxYearResponse>();
        foreach (var partner in partners) years.Add(await tax.Year(2027, partner.Id, null, ct));
        Assert.All(years, x => Assert.Equal((null, AdvancePaymentModes.Quarterly, 12), (x.Problem, x.Mode, x.Months.Length)));
        Assert.All(years, x => Assert.Equal([202703, 202706, 202709], x.Periods.Select(p => p.Values.Period)));

        for (var month = 202701; month <= 202708; month++)
        {
            // Wspólnicy razem mają całą księgę; zaokrąglenia dwóch udziałów różnią się od niej najwyżej o grosz na sumie od początku roku.
            var book = await ledger.Month(month, null, ct);
            var rows = years.Select(x => x.Months.Single(m => m.Period == month)).ToArray();
            Assert.InRange(rows.Sum(x => x.ToDate!.Revenue) - book.YearToDate.TotalRevenue, -0.01m, 0.01m);
            Assert.InRange(rows.Sum(x => x.ToDate!.Costs) - Costs(book.YearToDate), -0.01m, 0.01m);
            Assert.InRange(rows.Sum(x => x.Values!.Revenue) - book.Month.TotalRevenue, -0.02m, 0.02m);
            Assert.InRange(rows.Sum(x => x.Values!.Income) - (book.Month.TotalRevenue - Costs(book.Month)), -0.04m, 0.04m);
            Assert.All(rows, x => Assert.Equal(book.Entries.Length == 0 ? IncomeTaxMonthStates.NoTurnover : IncomeTaxMonthStates.Counted, x.State));
        }
        foreach (var year in years)
            foreach (var quarter in year.Periods)
                Assert.Equal((quarter.Values.Revenue, quarter.Values.Costs, quarter.Values.Income), (Sum(year, quarter.Values.Period, x => x.Revenue), Sum(year, quarter.Values.Period, x => x.Costs), Sum(year, quarter.Values.Period, x => x.Income)));

        // Te same dane rozliczane co miesiąc: te same miesiące, a podatek od początku roku na końcu kwartału jest taki sam.
        setting.AdvancePayments = AdvancePaymentModes.Monthly;
        await db.SaveChangesAsync(ct);
        for (var i = 0; i < partners.Length; i++)
        {
            var monthly = await tax.Year(2027, partners[i].Id, null, ct);
            Assert.Equal(years[i].Months, monthly.Months);
            Assert.Equal(8, monthly.Periods.Length);
            Assert.All(monthly.Periods, x => Assert.Equal(monthly.Months.Single(m => m.Period == x.Values.Period).ToDate!.Income, x.Values.Income));
            foreach (var end in new[] { 202703, 202706 })
            {
                var quarter = years[i].Periods.Single(x => x.Values.Period == end).Values;
                Assert.Equal((quarter.Tax, quarter.TaxBase), monthly.Periods.Where(x => x.Values.Period == end).Select(x => (x.Values.Tax, x.Values.TaxBase)).Single());
            }
        }

        // „Razem wydatki” księgi nie obejmuje zakupu towarów i kosztów ubocznych — do dochodu wchodzą wszystkie.
        static decimal Costs(KpirTotals x) => x.PurchaseGoods + x.IncidentalCosts + x.TotalExpenses;
        static decimal Sum(IncomeTaxYearResponse year, int to, Func<IncomeTaxMonthAmounts, decimal> amount) => year.Months.Where(x => x.Period <= to && x.Values is not null).Sum(x => amount(x.Values!));
    }
}
