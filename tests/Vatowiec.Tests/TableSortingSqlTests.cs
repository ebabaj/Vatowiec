using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-057 krok 2: sortowanie po każdej kolumnie kartoteki na prawdziwym SQL Server, w transakcji
// wycofywanej po teście (bez zmian w developerskiej bazie firmy).
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class TableSortingSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task EveryContractorColumnSortsInSql_EmptyLast_PolishCollation_StableChunks()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        var prefix = "SORT" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var rows = new[] { ("Żaba", "PL"), ("Ąbecadło", "PL"), ("Zebra", "DE"), ("Ala", "CZ") }
            .Select((x, i) => new Contractor($"{prefix}{i}", x.Item1, x.Item2, taxId: i == 1 ? null : "52" + i)).ToArray();
        db.Contractors.AddRange(rows); await db.SaveChangesAsync();
        IQueryable<ContractorTableRow> Mine() => ContractorTableQuery.Rows(db).Where(x => x.Contractor.Code.StartsWith(prefix));

        foreach (var column in TableCatalog.Contractors.Columns)
            foreach (var descending in new[] { false, true })
                Assert.Equal(rows.Length, await TableSorting.Apply(Mine(), [new(column.Id, descending)], ContractorTableQuery.SortKey, ContractorTableQuery.UniqueKey).CountAsync());

        var byName = await TableSorting.Apply(Mine(), [new("Name")], ContractorTableQuery.SortKey, ContractorTableQuery.UniqueKey)
            .Select(x => x.Contractor.Name).ToArrayAsync();
        Assert.Equal(new[] { "Ala", "Ąbecadło", "Zebra", "Żaba" }, byName); // kolacja bazy: polskie litery na swoich miejscach
        var byTaxDesc = await TableSorting.Apply(Mine(), [new("TaxId", true)], ContractorTableQuery.SortKey, ContractorTableQuery.UniqueKey)
            .Select(x => x.Contractor.TaxId).ToArrayAsync();
        Assert.Null(byTaxDesc[^1]); // brak NIP na końcu także przy sortowaniu malejącym
        var twoLevels = TableSorting.Apply(Mine(), [new("CountryCode"), new("Name", true)], ContractorTableQuery.SortKey, ContractorTableQuery.UniqueKey);
        var whole = await twoLevels.Select(x => x.Contractor.Id).ToArrayAsync();
        var chunks = (await twoLevels.Skip(0).Take(2).Select(x => x.Contractor.Id).ToArrayAsync())
            .Concat(await twoLevels.Skip(2).Take(2).Select(x => x.Contractor.Id).ToArrayAsync());
        Assert.Equal(whole, chunks);
        Assert.Equal(new[] { "CZ", "DE", "PL", "PL" }, await twoLevels.Select(x => x.Contractor.CountryCode).ToArrayAsync());
    }

    [PreservedVatSqlFact]
    public async Task EveryRateColumnSortsInSql_OnlyReads()
    {
        await using var transaction = await PreservedSystemTransaction.Open();
        await using var db = transaction.Context();
        foreach (var column in TableCatalog.CurrencyRates.Columns)
            foreach (var descending in new[] { false, true })
            {
                var page = await TableSorting.Apply(db.ExchangeRates.AsNoTracking(), [new(column.Id, descending)], ExchangeRateTableQuery.SortKey, ExchangeRateTableQuery.UniqueKey)
                    .Skip(0).Take(101).ToArrayAsync();
                Assert.True(page.Length <= 101);
            }
        var trading = await TableSorting.Apply(db.ExchangeRates.AsNoTracking().Where(x => x.TableType == "A" || x.TableType == "C"), [new("TradingDate", true)],
            ExchangeRateTableQuery.SortKey, ExchangeRateTableQuery.UniqueKey).Select(x => x.TradingDate).ToArrayAsync();
        // Puste daty notowania (tabele A) zawsze za wypełnionymi.
        Assert.DoesNotContain(trading.SkipWhile(x => x != null), x => x != null);
    }
}
