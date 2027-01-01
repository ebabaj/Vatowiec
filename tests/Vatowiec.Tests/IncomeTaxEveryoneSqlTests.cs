using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-084 §11.8: rozliczenia wszystkich wspólników jednym odczytem z prawdziwej bazy — takie same jak odczytane osobno, zgodne z sumami księgi, także
// przy udziałach zmienionych w trakcie roku, różnych formach i sposobach wpłat. Rok 2027, kwoty fikcyjne; wszystko w transakcji wycofywanej na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class IncomeTaxEveryoneSqlTests
{
    [PreservedVatSqlFact]
    public async Task ThreePartners_AreTheSameAsReadOneByOne_AllRolledBack()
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

        var tax = new IncomeTaxService(db, TimeProvider.System, TaxRuleBook.BuiltIn);
        // Bez podatnika — jedna odpowiedź z przyczyną, jak na ekranie jednego podatnika.
        Assert.Contains("Właściciel", Assert.Single(await tax.Everyone(2027, null, ct)).Problem);

        ContractorContact Partner(string name, int before, int after, string? form = null, string? mode = null)
        {
            var contact = new ContractorContact(0, name) { FirstName = "Osoba", PositionId = ContactPosition.OwnerId };
            contact.OwnerTerms.Add(new() { FromPeriod = 202701, ShareNumerator = before, ShareDenominator = 4, IncomeTaxForm = form, AdvancePayments = mode });
            contact.OwnerTerms.Add(new() { FromPeriod = 202705, ShareNumerator = after, ShareDenominator = 4, IncomeTaxForm = form, AdvancePayments = mode });
            db.ContractorContacts.Add(contact);
            return contact;
        }
        ContractorContact[] partners = [Partner("Pierwsza", 2, 1), Partner("Druga", 1, 1, mode: AdvancePaymentModes.Quarterly), Partner("Trzecia", 1, 2, IncomeTaxForms.Linear)];
        db.TaxYearSettings.Add(new() { Year = 2027, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.Scale, AdvancePayments = AdvancePaymentModes.Monthly });
        var kind = (await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Symbol == "FS")).Id;
        foreach (var (month, revenue, costs) in new[] { (1, 90_000.01m, 9_999.99m), (3, 5_000.55m, 17_000.10m), (4, 80_000.07m, 20_000.02m), (5, 41_000.01m, 1_000m), (9, 60_000.05m, 15_000.01m), (12, 31_000.03m, 0m) })
        {
            var document = new Document { DocumentKindId = kind, Number = $"FIX-ADR084-W/{month}", IssueDate = new(2027, month, 10) };
            db.Documents.Add(document);
            await db.SaveChangesAsync(ct);
            db.KpirEntries.Add(new KpirEntry { DocumentId = document.Id, Period = 202700 + month, EventDate = new(2027, month, 10), ProofNumber = document.Number, SalesRevenue = revenue, OtherExpenses = costs });
        }
        var opening = new KpirInventory { Date = new(2027, 1, 1), Reason = KpirInventoryReasons.YearStart };
        var inventory = new KpirInventory { Date = new(2027, 12, 31), Reason = KpirInventoryReasons.YearEnd };
        db.KpirInventories.AddRange(opening, inventory);
        await db.SaveChangesAsync(ct);
        db.KpirInventoryItems.Add(new() { InventoryId = opening.Id, Ordinal = 1, Name = "Towar fikcyjny", Quantity = 1, UnitPrice = 2_000m });
        db.KpirInventoryItems.Add(new() { InventoryId = inventory.Id, Ordinal = 1, Name = "Towar fikcyjny", Quantity = 1, UnitPrice = 10_000m });
        foreach (var (partner, amount) in partners.Zip([1_000m, 2_000m, 3_000m]))
        {
            db.SocialContributions.Add(new() { Period = 202701, PaidOn = new(2027, 2, 10), Kind = SocialContributionKinds.Social, Amount = amount, ContactId = partner.Id });
            db.IncomeTaxPayments.Add(new() { ContactId = partner.Id, Period = 202703, PaidOn = new(2027, 4, 20), Amount = amount / 10 });
        }
        await db.SaveChangesAsync(ct);

        var everyone = await tax.Everyone(2027, null, ct);
        Assert.Equal(partners.Select(x => (int?)x.Id), everyone.Select(x => x.ContactId));
        foreach (var one in everyone) Assert.Equal(Json(await tax.Year(2027, one.ContactId, null, ct)), Json(one));
        Assert.All(everyone, x => Assert.Null(x.Problem));
        Assert.Equal([(IncomeTaxForms.Scale, AdvancePaymentModes.Monthly, 12), (IncomeTaxForms.Scale, AdvancePaymentModes.Quarterly, 4), (IncomeTaxForms.Linear, AdvancePaymentModes.Monthly, 12)],
            everyone.Select(x => (x.Form!, x.Mode!, x.Periods.Length)));
        Assert.Equal([1_000m, 2_000m, 3_000m], everyone.Select(x => x.Periods[^1].Values.SocialDeduction));
        Assert.Equal([100m, 200m, 300m], everyone.Select(x => x.Payments.Single().Value.Amount!.Value));

        // Udziały zmieniły się w maju; wspólnicy razem mają całą księgę (zaokrąglenia trzech udziałów — najwyżej grosze).
        var ledger = new KpirEntryService(db, TimeProvider.System);
        for (var month = 202701; month <= 202712; month++)
        {
            var book = (await ledger.Month(month, null, ct)).YearToDate;
            var rows = everyone.Select(x => x.Months.Single(m => m.Period == month)).ToArray();
            Assert.Equal(month < 202705 ? [2, 1, 1] : [1, 1, 2], rows.Select(x => x.ShareNumerator * 4 / x.ShareDenominator));
            Assert.InRange(rows.Sum(x => x.ToDate!.Revenue) - book.TotalRevenue, -0.02m, 0.02m);
            Assert.InRange(rows.Sum(x => x.ToDate!.Costs) - (book.PurchaseGoods + book.IncidentalCosts + book.TotalExpenses), -0.02m, 0.02m);
        }
        // Kwartały wspólnika to suma jego miesięcy — dlatego w zestawieniu liczy się albo miesiące, albo kwartały.
        Assert.Equal(everyone[1].Months.Sum(x => x.Values!.Revenue), everyone[1].Periods[^1].Values.Revenue);

        // „Cała firma” (§11.9): kwoty wprost z księgi, co do grosza, a zaliczki — suma rozliczeń osób; kwartalne dopiero w kwartale.
        var company = await new CompanyTaxService(db, TimeProvider.System, TaxRuleBook.BuiltIn, new FakeRates()).IncomeTax(2027, null, ct);
        Assert.Equal((17, null, 3), (company.Rows.Length, company.Problem, company.Owners.Length));
        foreach (var row in company.Rows)
        {
            var book = (await ledger.Month(row.Period, null, ct)).YearToDate;
            Assert.Equal((book.TotalRevenue, book.PurchaseGoods + book.IncidentalCosts + book.TotalExpenses), (row.RevenueToDate!.Value, row.CostsToDate!.Value));
        }
        var firm = company.Rows[^1];
        Assert.Equal((CompanyTaxRowKinds.Year, 307_000.72m, 63_000.12m), (firm.Kind, firm.Revenue, firm.Costs));
        Assert.Equal(everyone.Sum(x => x.Periods.Sum(p => p.Values.Due)), firm.Due);
        Assert.Equal(everyone.Sum(x => x.Periods[^1].Values.Remaining), firm.Remaining);
        Assert.Equal((600m, 400m), (firm.Paid, company.Rows.Single(x => x is { Period: 202703, Kind: CompanyTaxRowKinds.Month }).Paid!.Value));
        Assert.Equal(-11_999.55m, company.Rows.Single(x => x is { Period: 202703, Kind: CompanyTaxRowKinds.Month }).Income);
        Assert.Empty(company.Info); // spis na 31 grudnia nikomu nie wchodzi do zaliczki, dopóki go nie wybierze
        Assert.Equal((TurnoverLimitKinds.Books, 307_000.72m), (Assert.Single(company.Limits).Kind, company.Limits[0].Revenue));

        // Spis na 31 grudnia wybiera się osobno dla każdego: zmienia się tylko rozliczenie wskazanego wspólnika.
        var chosen = await tax.Everyone(2027, new Dictionary<int, bool> { [partners[1].Id] = true }, ct);
        Assert.Equal([false, true, false], chosen.Select(x => x.Periods[^1].Values.YearEndInventory));
        Assert.Equal([Json(everyone[0]), Json(everyone[2])], new[] { chosen[0], chosen[2] }.Select(Json));
        var counted = await new CompanyTaxService(db, TimeProvider.System, TaxRuleBook.BuiltIn, new FakeRates()).IncomeTax(2027, new Dictionary<int, bool> { [partners[1].Id] = true }, ct);
        Assert.Contains("spisów z natury", Assert.Single(counted.Info));
        Assert.Equal((firm.Revenue, firm.Costs, chosen.Sum(x => x.Periods.Sum(p => p.Values.Due))), (counted.Rows[^1].Revenue, counted.Rows[^1].Costs, counted.Rows[^1].Due));
        Assert.Equal(2_000m, chosen[1].Periods[^1].Values.Income - everyone[1].Periods[^1].Values.Income); // jedna czwarta różnicy spisów (10 000 − 2 000)

        static string Json(IncomeTaxYearResponse x) => JsonSerializer.Serialize(x);
    }
}
