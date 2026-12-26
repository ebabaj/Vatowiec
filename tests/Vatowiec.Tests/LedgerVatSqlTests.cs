using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-102: odczyt przychodów, ewidencji VAT, kursów, zaliczek i sprzedaży poza JPK dla kontroli „Księga a VAT”. Rok 2099, dane fikcyjne, wszystko wycofane na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class LedgerVatSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task ComparesDocumentsOfMonth_AllRolledBack()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>(transaction.CompanyOptions).Options, new CompanyContext(A));
        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var categories = await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id);
        var rateKinds = await db.ExchangeRateKinds.AsNoTracking().ToDictionaryAsync(x => x.Code, x => x.Id);
        var register = await db.VatRegisters.AsNoTracking().Where(x => x.Kind == VatRegisterKind.Sale).Select(x => x.Id).FirstAsync();
        db.TaxYearSettings.Add(new TaxYearSetting { Year = 2099, FromMonth = 1, IncomeTaxForm = IncomeTaxForms.Scale, VatStatus = VatStatuses.Active });

        async Task<int> Document(string kind, string number, string currency = "PLN")
        {
            var row = new Document { DocumentKindId = kinds[kind], Number = number, IssueDate = new(2099, 11, 20), SaleDate = new(2099, 11, 20), CurrencyCode = currency };
            db.Documents.Add(row);
            await db.SaveChangesAsync();
            return row.Id;
        }
        async Task Vat(int document, decimal net, string field = "K_19", string register2 = VatRegisterKind.Sale, decimal? rate = null)
        {
            var entry = new VatRegisterEntry { DocumentId = document, Register = register2, Period = 209911, VatRegisterId = register, SaleDate = new(2099, 11, 20), ExchangeRate = rate };
            db.VatRegisterEntries.Add(entry);
            await db.SaveChangesAsync();
            db.VatRegisterAmounts.Add(new VatRegisterAmount { EntryId = entry.Id, Field = field, Amount = net });
        }
        void Income(int document, decimal amount) => db.KpirEntries.Add(new KpirEntry { DocumentId = document, Period = 209911, EventDate = new(2099, 11, 20), SalesRevenue = amount });

        var same = await Document("FS", "FIX-102/1"); await Vat(same, 100m); Income(same, 100m);
        var missing = await Document("FS", "FIX-102/2"); await Vat(missing, 200m);
        var euro = await Document("FS", "FIX-102/3", "EUR"); await Vat(euro, 425m, "K_22", rate: 4.25m); Income(euro, 430m);
        db.DocumentExchangeRates.Add(new DocumentExchangeRate { DocumentId = euro, ExchangeRateKindId = rateKinds["INCOME"], Rate = 4.30m });
        var advance = await Document("FZS", "FIX-102/4"); await Vat(advance, 300m);
        var final = await Document("FRS", "FIX-102/5"); await Vat(final, 700m); Income(final, 1000m);
        db.DocumentRelations.Add(new DocumentRelation { DocumentId = final, RelatedDocumentId = advance, RelationKindId = await db.DocumentRelationKinds.Where(x => x.Code == "ADV").Select(x => x.Id).SingleAsync() });
        var oss = await Document("FS", "FIX-102/6"); Income(oss, 500m);
        db.DocumentVatSummaries.Add(new DocumentVatSummary { DocumentId = oss, VatCategoryId = categories["OSS"], NetAmount = 500m });
        var purchase = await Document("FZ", "FIX-102/7"); await Vat(purchase, 50m, "K_29");
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var service = new LedgerVatService(db);
        var result = await service.Read(209911, CancellationToken.None);
        var rows = result.Rows.Where(x => x.Number?.StartsWith("FIX-102/", StringComparison.Ordinal) == true).ToDictionary(x => x.DocumentId!.Value);
        Assert.Equal([same, missing, euro, advance, final, oss], rows.Keys.Order());
        Assert.Equal((LedgerVatStates.Consistent, 100m, 100m), (rows[same].State, rows[same].Ledger, rows[same].Vat));
        Assert.Equal((LedgerVatStates.Check, 0m, 200m), (rows[missing].State, rows[missing].Ledger, rows[missing].Vat));
        Assert.All(new[] { euro, advance, final, oss }, x => Assert.True(rows[x].State == LedgerVatStates.Explained, rows[x].Reason));
        Assert.Contains("4,3000", rows[euro].Reason);
        Assert.Equal((50m, 0), (result.Purchases, result.Remarks.Length));
        Assert.Equal(LedgerVatStates.Check, result.Rows[0].State); // do sprawdzenia na początku

        var months = await service.Months(209901, 209912, CancellationToken.None);
        Assert.Equal((209911, result.Rows.Length, 1), (months.Single().Period!.Value, months.Single().Total, months.Single().Incomplete));
        Assert.Equal(400, (await Assert.ThrowsAsync<VatEntryException>(() => service.Months(209801, 209912, CancellationToken.None))).Status);

        // Miesiąc zwolnienia z VAT: nie ma czego porównywać.
        await db.TaxYearSettings.Where(x => x.Year == 2099).ExecuteUpdateAsync(x => x.SetProperty(s => s.VatStatus, VatStatuses.Exempt));
        var exempt = await service.Read(209911, CancellationToken.None);
        Assert.Empty(exempt.Rows); Assert.Contains("zwolniona z VAT", Assert.Single(exempt.Remarks));
    }
}
