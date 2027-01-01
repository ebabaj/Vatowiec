using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-085 §5.1: ryczałt wszystkich wspólników jednym odczytem z prawdziwej bazy — taki sam jak odczytany osobno, zgodny z ewidencją przychodów, także przy
// udziałach zmienionych w trakcie roku, różnych sposobach wpłat i liczenia oraz najmie jednej osoby. Rok 2027, kwoty fikcyjne; transakcja wycofywana na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class LumpSumEveryoneSqlTests
{
    [PreservedVatSqlFact]
    public async Task ThreePartners_AreTheSameAsReadOneByOne_AllRolledBack()
    {
        var ct = CancellationToken.None;
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>(transaction.CompanyOptions).Options,
            new CompanyContext(Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001")));
        await db.RevenueEntries.ExecuteDeleteAsync();
        await db.SocialContributions.Where(x => x.PaidOn >= new DateOnly(2027, 1, 1) && x.PaidOn <= new DateOnly(2027, 12, 31)).ExecuteDeleteAsync();
        await db.TaxYearSettings.ExecuteDeleteAsync();
        await db.ContractorContacts.Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).ExecuteDeleteAsync();

        var tax = new LumpSumService(db, TimeProvider.System, TaxRuleBook.BuiltIn);
        // Bez podatnika — jedna odpowiedź z przyczyną, jak na ekranie jednej osoby.
        Assert.Contains("Właściciel", Assert.Single(await tax.Everyone(2027, ct)).Problem);

        ContractorContact Partner(string name, int before, int after)
        {
            var contact = new ContractorContact(0, name) { FirstName = "Osoba", PositionId = ContactPosition.OwnerId };
            contact.OwnerTerms.Add(new() { FromPeriod = 202701, ShareNumerator = before, ShareDenominator = 6 });
            contact.OwnerTerms.Add(new() { FromPeriod = 202705, ShareNumerator = after, ShareDenominator = 6 });
            db.ContractorContacts.Add(contact);
            return contact;
        }
        ContractorContact[] partners = [Partner("Pierwsza", 3, 1), Partner("Druga", 2, 2), Partner("Trzecia", 1, 3)];
        db.TaxYearSettings.Add(new() { Year = 2027, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.LumpSum, AdvancePayments = AdvancePaymentModes.Monthly, LumpSumRate = 8.5m });
        await db.SaveChangesAsync(ct);
        db.LumpSumYears.Add(new() { ContactId = partners[1].Id, Year = 2027, Mode = AdvancePaymentModes.Quarterly, JointRent = true });
        db.LumpSumYears.Add(new() { ContactId = partners[2].Id, Year = 2027, Method = LumpSumMethods.SeparateCarry });
        db.PrivateRentRevenues.Add(new() { ContactId = partners[1].Id, ReceivedOn = new(2027, 5, 5), Amount = 150_000m });
        // Ewidencja: dwie stawki, kwoty z groszami i korekta ujemna w czerwcu.
        foreach (var (month, high, low) in new[] { (1, 10_000.01m, 3_000.02m), (2, 0m, 5_000.55m), (4, 80_000.07m, 0m), (5, 41_000.01m, 1_000m), (6, 0m, -700.10m), (12, 31_000.03m, 20.05m) })
        {
            var entry = new RevenueEntry { Period = 202700 + month, EntryDate = new(2027, month, 10), RevenueDate = new(2027, month, 10), ProofNumber = $"FIX-ADR085-W/{month}" };
            if (high != 0) entry.Amounts.Add(new() { Rate = 12m, Amount = high });
            if (low != 0) entry.Amounts.Add(new() { Rate = 8.5m, Amount = low });
            db.RevenueEntries.Add(entry);
        }
        foreach (var (partner, amount) in partners.Zip([1_000m, 2_000m, 3_000m]))
        {
            db.SocialContributions.Add(new() { Period = 202701, PaidOn = new(2027, 2, 10), Kind = SocialContributionKinds.Social, Amount = amount, ContactId = partner.Id });
            db.LumpSumPayments.Add(new() { ContactId = partner.Id, Period = 202703, PaidOn = new(2027, 4, 20), Amount = amount / 10 });
        }
        await db.SaveChangesAsync(ct);

        var everyone = await tax.Everyone(2027, ct);
        Assert.Equal(partners.Select(x => (int?)x.Id), everyone.Select(x => x.ContactId));
        foreach (var one in everyone) Assert.Equal(JsonSerializer.Serialize(await tax.Year(2027, one.ContactId, ct)), JsonSerializer.Serialize(one));
        Assert.All(everyone, x => Assert.Null(x.Problem));
        Assert.Equal([(AdvancePaymentModes.Monthly, (string?)null, 12), (AdvancePaymentModes.Quarterly, null, 4), (AdvancePaymentModes.Monthly, LumpSumMethods.SeparateCarry, 12)],
            everyone.Select(x => (x.Mode!, x.Method, x.Periods.Length)));
        Assert.Equal([100m, 200m, 300m], everyone.Select(x => x.Payments.Single().Value.Amount!.Value));
        Assert.Equal([0, 1, 0], everyone.Select(x => x.Rents.Length)); // najem jednej osoby nie przechodzi na pozostałe

        // Przychody okresów wszystkich razem to ewidencja firmy (zaokrąglenia trzech udziałów — najwyżej grosze), a u każdego — jego kwota roku.
        var records = await db.RevenueEntries.Where(x => x.Period >= 202701 && x.Period <= 202712).SelectMany(x => x.Amounts).SumAsync(x => x.Amount, ct);
        Assert.InRange(everyone.Sum(x => x.Periods.Sum(p => p.PeriodRevenue!.Business)) - records, -0.03m, 0.03m);
        foreach (var one in everyone)
        {
            var year = (one.Annual ?? one.Periods[^1].Values);
            Assert.Equal((year.BusinessRevenue, year.RentRevenue), (one.Periods.Sum(x => x.PeriodRevenue!.Business), one.Periods.Sum(x => x.PeriodRevenue!.Rent)));
        }
        // Udziały zmieniły się w maju, w środku drugiego kwartału.
        Assert.Equal([3, 1], new[] { 3, 4 }.Select(x => everyone[0].Periods[x].PeriodRevenue!.Shares.Single().Numerator * 6 / everyone[0].Periods[x].PeriodRevenue!.Shares.Single().Denominator));
        Assert.Equal((150_000m, 1), (everyone[1].Periods[1].PeriodRevenue!.Rent, everyone[1].Periods[1].PeriodRevenue!.Shares.Length));

        // „Cała firma” (§5.2): ewidencja co do grosza, a ryczałt i wpłaty — suma rozliczeń osób; najem prywatny nie jest przychodem firmy.
        var company = await new CompanyTaxService(db, TimeProvider.System, TaxRuleBook.BuiltIn, new FakeRates()).LumpSum(2027, ct);
        var firm = company.Rows[^1];
        Assert.Equal((17, CompanyTaxRowKinds.Year, records, null), (company.Rows.Length, firm.Kind, firm.Revenue, firm.Costs));
        Assert.Equal((records, everyone.Sum(x => x.Periods.Sum(p => p.Values.Due)), 600m), (firm.Rates.Sum(x => x.Amount), firm.Due, firm.Paid));
        Assert.Equal(everyone.Sum(x => x.Periods[^1].Values.Remaining), firm.Remaining);
        Assert.Contains("najem prywatny", Assert.Single(company.Info));
        Assert.Equal([TurnoverLimitKinds.LumpSum, TurnoverLimitKinds.Books], company.Limits.Select(x => x.Kind));

        // Drugi rok bez danych i ustawień — żadna osoba nie dostaje kwot z innego roku.
        Assert.All(await tax.Everyone(2026, ct), x => Assert.NotNull(x.Problem));
    }
}
