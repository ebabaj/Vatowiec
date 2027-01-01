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
        IQueryable<ContractorTableRow> Mine() => ContractorTableQuery.Rows(db).Where(x => x.Contractor.Code!.StartsWith(prefix));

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
    public async Task ContractorFiltersAndValueCounts_RunInSql()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        var prefix = "FLT" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();
        var rows = new[] { ("Ala", "PL", "111"), ("Ola", "PL", null), ("Ela", "DE", "222"), ("Ula", "PL", "") }
            .Select((x, i) => new Contractor($"{prefix}{i}", x.Item1, x.Item2, taxId: x.Item3)).ToArray();
        db.Contractors.AddRange(rows); await db.SaveChangesAsync();
        IQueryable<ContractorTableRow> Mine() => ContractorTableQuery.Rows(db).Where(x => x.Contractor.Code!.StartsWith(prefix));
        async Task<string[]> Codes(params TableFilter[] filters) =>
            await TableFiltering.Apply(Mine(), filters, ContractorTableQuery.SortKey).OrderBy(x => x.Contractor.Code).Select(x => x.Contractor.Code!).ToArrayAsync();

        Assert.Equal(new[] { prefix + "0", prefix + "1", prefix + "3" }, await Codes(new TableFilter("CountryCode", ["PL"])));
        Assert.Equal(new[] { prefix + "1", prefix + "3" }, await Codes(new TableFilter("TaxId", Empty: true))); // NULL i pusty tekst
        Assert.Equal(new[] { prefix + "0", prefix + "1" }, await Codes(new TableFilter("TaxId", ["111"], Empty: true), new TableFilter("Name", ["Ala", "Ola"])));
        var today = PolishTime.Today(TimeProvider.System).ToString("yyyy-MM-dd");
        Assert.Equal(4, (await Codes(new TableFilter("CreatedAtUtc", From: today, To: today))).Length); // „do” obejmuje cały dzień
        Assert.Empty(await Codes(new TableFilter("CreatedAtUtc", To: DateTime.UtcNow.AddDays(-2).ToString("yyyy-MM-dd"))));

        var countries = await TableFiltering.Values(Mine(), "CountryCode", ContractorTableQuery.SortKey("CountryCode"), null, default);
        Assert.Equal(new[] { ("DE", 1), ("PL", 3) }, countries.Values.Select(v => (v.Value!, v.Count)));
        var taxes = await TableFiltering.Values(Mine(), "TaxId", ContractorTableQuery.SortKey("TaxId"), null, default);
        Assert.Equal((null, 2), (taxes.Values[^1].Value, taxes.Values[^1].Count)); // „(puste)” scala NULL i pusty tekst, na końcu
        var searched = await TableFiltering.Values(Mine(), "Name", ContractorTableQuery.SortKey("Name"), "la", default);
        Assert.Equal(new[] { "Ala", "Ela", "Ola", "Ula" }, searched.Values.Select(v => v.Value));
        var active = await TableFiltering.Values(Mine(), "IsActive", ContractorTableQuery.SortKey("IsActive"), null, default);
        Assert.Equal(("true", 4), (active.Values.Single().Value!, active.Values.Single().Count));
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
        // ADR-057 krok 3: filtry kolumn kursów i lista wartości z liczbami w SQL.
        var tables = await TableFiltering.Values(db.ExchangeRates.AsNoTracking(), "Table", ExchangeRateTableQuery.SortKey("Table"), null, default);
        Assert.All(tables.Values, v => Assert.Contains(v.Value, new[] { "A", "B", "C" }));
        var onlyC = TableFiltering.Apply(db.ExchangeRates.AsNoTracking(), [new("Table", ["C"]), new("Ask", From: "0.0001")], ExchangeRateTableQuery.SortKey);
        Assert.All(await onlyC.Take(50).ToArrayAsync(), x => { Assert.Equal("C", x.TableType); Assert.True(x.Ask >= 0.0001m); });
        if (tables.Values.FirstOrDefault(v => v.Value == "C") is { } c) Assert.Equal(c.Count, await TableFiltering.Apply(db.ExchangeRates.AsNoTracking(), [new("Table", ["C"])], ExchangeRateTableQuery.SortKey).CountAsync());
    }
}
