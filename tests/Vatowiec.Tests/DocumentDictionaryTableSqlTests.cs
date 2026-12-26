using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-057 krok 6: słowniki dokumentów i towary na wspólnej tabeli — prawdziwy SQL Server, transakcje wycofywane.
[Collection("LocalSql")]
[Trait("Category", "SqlIntegration")]
public sealed class DocumentDictionaryTableSqlTests
{
    private static readonly Guid A = Guid.Parse("aaaaaaaa-0000-4000-8000-000000000001");

    [PreservedVatSqlFact]
    public async Task Products_SortAndFilterByReferenceAndChoiceLabels()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        var tag = "FXT" + Guid.NewGuid().ToString("N")[..6];
        var zeta = new ProductGroup { Code = tag + "Z", Name = "Zeta" };
        var alfa = new ProductGroup { Code = tag + "A", Name = "Alfa" };
        db.ProductGroups.AddRange(zeta, alfa); await db.SaveChangesAsync();
        db.Products.AddRange(
            new Product { Code = tag + "1", Name = tag + " usługa", ProductType = "Service", ProductGroupId = zeta.Id },
            new Product { Code = tag + "2", Name = tag + " towar", ProductType = "Goods", ProductGroupId = alfa.Id },
            new Product { Code = tag + "3", Name = tag + " bez grupy" });
        await db.SaveChangesAsync();
        var products = DocumentDictionaries.Find("Products")!;

        async Task<string?[]> Codes(TableSort[]? sort = null, TableFilter[]? filters = null)
        {
            var (rows, key) = DocumentDictionaryTableQuery.Search<Product>(db, products, new(tag, Sort: sort, Filters: filters), null)!.Value;
            return await TableSorting.Apply(rows, sort ?? [], key, DocumentDictionaryTableQuery.UniqueKey<Product>()).Select(x => x.Code).ToArrayAsync();
        }

        // Grupa sortuje się po „symbol · nazwa” wskazanego wpisu; bez grupy — na końcu.
        Assert.Equal(new[] { tag + "2", tag + "1", tag + "3" }, await Codes([new("ProductGroupId")]));
        Assert.Equal(new[] { tag + "1", tag + "2", tag + "3" }, await Codes([new("ProductGroupId", true)]));
        Assert.Equal(new[] { tag + "2" }, await Codes(filters: [new("ProductGroupId", [tag + "A · Alfa"])]));
        // Rodzaj — polska etykieta kodu (sortowanie i filtr).
        Assert.Equal(new[] { tag + "1" }, await Codes(filters: [new("ProductType", ["Usługa"])]));
        Assert.Equal(new[] { tag + "2", tag + "1", tag + "3" }, await Codes([new("ProductType")]));
        var (all, keys) = DocumentDictionaryTableQuery.Search<Product>(db, products, new(tag), "ProductGroupId")!.Value;
        var groups = await TableFiltering.Values(all, "ProductGroupId", keys("ProductGroupId"), null, default);
        Assert.Equal(new[] { tag + "A · Alfa", tag + "Z · Zeta", null }, groups.Values.Select(v => v.Value));
        (await db.Products.SingleAsync(x => x.Code == tag + "3")).IsActive = false; await db.SaveChangesAsync();
        Assert.Equal(2, await DocumentDictionaryTableQuery.Search<Product>(db, products, new(tag, OnlyActive: true), null)!.Value.Rows.CountAsync());
        Assert.Equal(["towary i usługi (1)"], await Vatowiec.Core.Infrastructure.Documents.DictionaryUsage.Of(db, typeof(ProductGroup), zeta.Id, default));
        Assert.Null(DocumentDictionaryTableQuery.Search<Product>(db, products, new(Sort: [new("RowVersion")]), null));
        Assert.Null(DocumentDictionaryTableQuery.Search<Product>(db, products, new(Limit: 500), null));
    }

    // Każdy słownik, każda kolumna: sortowanie w obu kierunkach i lista wartości tłumaczą się na SQL.
    [PreservedVatSqlFact]
    public async Task EveryDictionaryColumn_SortsAndListsValues()
    {
        await using var transaction = await PreservedSystemTransaction.Open("Vatowiec_Company_A_Dev");
        await using var db = new CompanyDbContext(transaction.CompanyOptions, new CompanyContext(A));
        foreach (var definition in DocumentDictionaries.All)
        {
            var type = DocumentDictionaryTableQuery.Types[definition.Name];
            // ADR-092 §11.25: miejsca użycia każdego słownika tłumaczą się na SQL, a nieistniejący wpis nie jest nigdzie używany.
            Assert.Empty(await Vatowiec.Core.Infrastructure.Documents.DictionaryUsage.Of(db, type, int.MaxValue, default));
            await (Task)typeof(DocumentDictionaryTableSqlTests).GetMethod(nameof(Columns), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(type).Invoke(null, [db, definition])!;
        }
    }

    private static async Task Columns<T>(CompanyDbContext db, DocumentDictionaryDefinition definition) where T : class
    {
        var count = await db.Set<T>().CountAsync();
        foreach (var column in definition.Columns)
        {
            foreach (var descending in new[] { false, true })
            {
                TableSort[] sort = [new(column.Name, descending)];
                var (rows, key) = DocumentDictionaryTableQuery.Search<T>(db, definition, new(Sort: sort, Limit: 201), null)!.Value;
                Assert.Equal(Math.Min(count, 201), await TableSorting.Apply(rows, sort, key, DocumentDictionaryTableQuery.UniqueKey<T>()).Take(201).CountAsync());
            }
            var (all, keys) = DocumentDictionaryTableQuery.Search<T>(db, definition, new(), column.Name)!.Value;
            TableColumnValuesResponse values;
            try { values = await TableFiltering.Values(all, column.Name, keys(column.Name), null, default); }
            catch (Exception ex) { throw new InvalidOperationException($"{definition.Name}.{column.Name}: {ex.Message}"); }
            if (!values.More) Assert.Equal(count, values.Values.Sum(v => v.Count));
        }
    }
}
