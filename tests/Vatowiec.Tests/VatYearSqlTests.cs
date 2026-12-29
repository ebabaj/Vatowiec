using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-108: zestawienie roczne zgodne z sumami ekranu Rejestry VAT i z podglądem pliku JPK_V7 każdego miesiąca i kwartału. Rok 2098, dane fikcyjne, wszystko wycofane na końcu.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class VatYearSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task Year_AgreesWithRegistersAndJpk_AllRolledBack()
    {
        var ct = CancellationToken.None;
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(new DbContextOptionsBuilder<CompanyDbContext>(transaction.CompanyOptions).Options, new CompanyContext(A));
        await using var system = transaction.Context();
        var clock = new Clock(new(2098, 12, 20, 12, 0, 0, TimeSpan.Zero));
        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Symbol, x => x.Id);
        var registers = new Dictionary<string, int> { [VatRegisterKind.Sale] = VatRegister.SaleId, [VatRegisterKind.Purchase] = VatRegister.PurchaseId };

        async Task Entry(int month, string side, (string Field, decimal Amount)[] amounts, string[]? markers = null, string kind = VatEntryEventKind.Regular, string? exclusion = null)
        {
            var date = new DateOnly(2098, month, 10);
            var document = new Document { DocumentKindId = kinds[side == VatRegisterKind.Sale ? "FS" : "FZ"], Number = $"FIX-108/{Guid.NewGuid():N}"[..20], IssueDate = date, SaleDate = date, CurrencyCode = "PLN" };
            db.Documents.Add(document);
            await db.SaveChangesAsync(ct);
            var entry = new VatRegisterEntry
            {
                DocumentId = document.Id,
                Register = side,
                Period = 209800 + month,
                VatRegisterId = registers[side],
                SaleDate = date,
                IssueDate = date,
                EventKind = kind,
                ExportToJpk = exclusion is null,
                ExclusionReason = exclusion
            };
            db.VatRegisterEntries.Add(entry);
            await db.SaveChangesAsync(ct);
            db.VatRegisterAmounts.AddRange(amounts.Select(x => new VatRegisterAmount { EntryId = entry.Id, Field = x.Field, Amount = x.Amount }));
            db.VatRegisterMarkers.AddRange((markers ?? []).Select(x => new VatRegisterMarker { EntryId = entry.Id, Code = x }));
            await db.SaveChangesAsync(ct);
        }
        const string sale = VatRegisterKind.Sale, purchase = VatRegisterKind.Purchase;
        // Styczeń: sprzedaż kilku stawek z polem „w tym”, faktura do paragonu, korekta zmniejszająca.
        await Entry(1, sale, [("K_19", 1000.55m), ("K_20", 230.13m), ("K_15", 99.99m), ("K_16", 5.00m), ("K_11", 400m), ("K_12", 400m)]);
        await Entry(1, sale, [("K_19", 5000m), ("K_20", 1150m)], [JpkV7Fields.InvoiceToReceipt]);
        await Entry(1, sale, [("K_19", -100.05m), ("K_20", -23.01m)], kind: VatEntryEventKind.Correction);
        // Luty: WNT i import usług — podatek należny i naliczony; samochód 50%; zakup bez prawa do odliczenia.
        await Entry(2, sale, [("K_23", 2000.49m), ("K_24", 460.11m)]);
        await Entry(2, purchase, [("K_42", 2000.49m), ("K_43", 460.11m)]);
        await Entry(2, sale, [("K_29", 300m), ("K_30", 69m)]);
        await Entry(2, purchase, [("K_42", 300m), ("K_43", 69m)]);
        await Entry(2, purchase, [("K_42", 50.25m), ("K_43", 11.56m)]);
        await Entry(2, purchase, [("K_42", 700m), ("K_43", 161m)], exclusion: VatEntryExclusion.NoDeduction);
        // Marzec: marża, środek trwały, ulga na złe długi obu stron. Maj: eksport, WDT i odwrotne obciążenie.
        await Entry(3, sale, [("K_19", 81.30m), ("K_20", 18.70m), (JpkV7Fields.SaleMargin, 1100m)], [JpkV7Fields.MarginUsedGoods]);
        await Entry(3, sale, [("K_19", -200m), ("K_20", -46m)], kind: VatEntryEventKind.BadDebt);
        await Entry(3, purchase, [("K_40", 10_000m), ("K_41", 2300m)]);
        await Entry(3, purchase, [("K_46", -34.50m)], kind: VatEntryEventKind.DebtorCorr);
        await Entry(3, purchase, [(JpkV7Fields.PurchaseMargin, 1000m)]);
        await Entry(5, sale, [("K_22", 900m), ("K_21", 800m), ("K_31", 150m), ("K_32", 34.50m)]);
        await Entry(11, sale, [("K_17", 1000m), ("K_18", 80m), ("K_36", 12.34m)]);
        db.ChangeTracker.Clear();

        var files = new CompanyFileStorage(db, system, A, clock);
        var years = new VatYearService(db, files, clock, JpkDefinitionBook.BuiltIn);
        var query = new VatEntryTableQuery(db);
        foreach (var form in new[] { JpkVatForm.Monthly, JpkVatForm.Quarterly })
        {
            await db.CompanyProfiles.ExecuteUpdateAsync(x => x.SetProperty(p => p.JpkVatForm, form), ct);
            var year = await years.Read(2098, ct);
            Assert.Equal(form == JpkVatForm.Monthly ? 12 : 16, year.Rows.Length);
            Assert.Contains(2098, year.Years);
            foreach (var row in year.Rows)
            {
                // Ekran Rejestry VAT, do którego prowadzi zestawienie: ten sam okres, tylko wiersze do JPK.
                var from = row.IsQuarter ? row.Period - 2 : row.Period;
                Task<VatEntryTotals> Totals(string side) => query.Totals(new(side, null, new(TablePeriods.VatPeriod, from, row.Period), OnlyJpk: true), ct);
                var (sales, purchases) = (await Totals(sale), await Totals(purchase));
                decimal Sum(VatEntryTotals x, params string[] fields) => x.Amounts.Where(a => fields.Contains(a.Field)).Sum(a => a.Amount);
                if (row.Period == 209812 && !row.IsQuarter) { Assert.Equal(VatYearStates.Open, row.State); }
                var now = row.Current!;
                Assert.Equal((sales.TaxTotal, purchases.TaxTotal), (now.OutputTax, now.InputTax));
                Assert.Equal(Sum(sales, "K_10", "K_11", "K_13", "K_15", "K_17", "K_19", "K_21", "K_22"), now.SalesNet);
                Assert.Equal(Sum(sales, "K_23", "K_25", "K_27", "K_29", "K_31"), now.AcquisitionsNet);
                Assert.Equal(Sum(purchases, "K_40", "K_42"), now.PurchasesNet);
                if (!row.IsSettled) continue;
                // Podgląd pliku JPK_V7 tego samego okresu.
                var preview = await new JpkVatFileService(db, files, clock).Preview(new(row.Period, true, true, null, false), ct);
                long P(string field) => preview.Declaration.FirstOrDefault(x => x.Field == field)?.Amount ?? 0;
                if (!row.IsQuarter) Assert.Equal((preview.OutputTax, preview.InputTax), (now.OutputTax, now.InputTax));
                Assert.InRange(P("P_38") - now.OutputTax, -5m, 5m); // deklaracja zaokrągla każde pole do złotych
                Assert.InRange(P("P_48") - now.InputTax, -5m, 5m);
            }
            VatYearAmounts Month(int month) => year.Rows.Single(x => x.Period == 209800 + month && !x.IsQuarter).Current!;
            Assert.Equal(new VatYearAmounts(1400.49m, 0, 212.12m, 0, 0), Month(1)); // bez faktury do paragonu i bez podwójnego K_12
            Assert.Equal(new VatYearAmounts(0, 2300.49m, 529.11m, 2350.74m, 540.67m), Month(2)); // połowa VAT od samochodu, bez zakupu bez odliczenia
            Assert.Equal(new VatYearAmounts(-118.70m, 0, -27.30m, 10_000m, 2265.50m), Month(3));
            Assert.Equal((1, 0), (year.Rows[0].Receipts, year.Rows[0].Outside));
            Assert.Equal((0, 1), (year.Rows[1].Receipts, year.Rows[1].Outside));
            // Suma roku to suma rejestrów całego roku, także przy kwartałach.
            var whole = new TablePeriod(TablePeriods.VatPeriod, 209801, 209812);
            Assert.Equal((await query.Totals(new(sale, null, whole, OnlyJpk: true), ct)).TaxTotal, year.Total.Current!.OutputTax);
            Assert.Equal((await query.Totals(new(purchase, null, whole, OnlyJpk: true), ct)).TaxTotal, year.Total.Current.InputTax);
        }
        Assert.Equal(400, (await Assert.ThrowsAsync<VatEntryException>(() => years.Read(1999, ct))).Status);
    }

    private sealed class Clock(DateTimeOffset now) : TimeProvider { public override DateTimeOffset GetUtcNow() => now; }
}
