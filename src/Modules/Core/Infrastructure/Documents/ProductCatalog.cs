using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §4.7 B: wartości domyślne z kartoteki towarów i usług (towar, jego grupa, grupy nadrzędne) i propozycje powiązań pozycji.
public static class ProductCatalog
{
    public static async Task<Dictionary<int, ProductDefaults>> Load(CompanyDbContext db, IReadOnlyCollection<int> productIds, CancellationToken ct)
    {
        if (productIds.Count == 0) return [];
        var products = await db.Products.AsNoTracking().Where(x => productIds.Contains(x.Id)).ToListAsync(ct);
        var groups = products.Any(x => x.ProductGroupId is not null) ? await db.ProductGroups.AsNoTracking().ToDictionaryAsync(x => x.Id, ct) : [];
        var rates = await Active(db.VatRates.Where(x => x.IsActive).Select(x => x.Id));
        var vat = await Active(db.VatCategories.Where(x => x.IsActive).Select(x => x.Id));
        var accounting = await Active(db.AccountingCategories.Where(x => x.IsActive).Select(x => x.Id));
        var gtu = await Active(db.GtuCodes.Where(x => x.IsActive).Select(x => x.Id));
        return products.ToDictionary(x => x.Id, x =>
        {
            var chain = Chain(x.ProductGroupId, groups);
            // Wyłączona wartość towaru nie sięga po wartość grupy — użytkownik wskazał co innego.
            int? First(int? own, Func<ProductGroup, int?> inherited, HashSet<int> active) =>
                (own ?? chain.Select(inherited).FirstOrDefault(v => v is not null)) is { } id && active.Contains(id) ? id : null;
            return new ProductDefaults(x.Id, x.Code, x.Name, x.Unit, x.Gtin, x.Pkwiu, x.Cn, x.Pkob,
                First(x.VatRateId, g => g.VatRateId, rates), First(x.VatCategoryId, g => g.VatCategoryId, vat),
                First(x.SaleAccountingCategoryId, g => g.SaleAccountingCategoryId, accounting),
                First(x.PurchaseAccountingCategoryId, g => g.PurchaseAccountingCategoryId, accounting), First(x.GtuCodeId, g => g.GtuCodeId, gtu));
        });

        async Task<HashSet<int>> Active(IQueryable<int> ids) => [.. await ids.ToListAsync(ct)];
    }

    // Grupy od najbliższej; pętla w grupach nadrzędnych (A → B → A) kończy odczyt.
    private static List<ProductGroup> Chain(int? id, Dictionary<int, ProductGroup> groups)
    {
        List<ProductGroup> chain = [];
        while (id is { } next && groups.TryGetValue(next, out var group) && !chain.Contains(group)) { chain.Add(group); id = group.ParentId; }
        return chain;
    }

    public static async Task<DocumentProductView[]> Views(CompanyDbContext db, IEnumerable<int?> productIds, CancellationToken ct)
    {
        var ids = productIds.OfType<int>().Distinct().ToArray();
        return ids.Length == 0 ? [] : await db.Products.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new DocumentProductView(x.Id, x.Code, x.Name)).ToArrayAsync(ct);
    }

    public static async Task<DocumentCatalogLine[]> Report(CompanyDbContext db, int[] documentIds, CancellationToken ct)
    {
        var documents = (await db.Documents.AsNoTracking().Where(x => documentIds.Contains(x.Id)).Select(x => new { x.Id, x.RowVersion }).ToListAsync(ct))
            .ToDictionary(x => x.Id, x => Convert.ToBase64String(x.RowVersion));
        // Kolejność pozycji jak w DocumentStore.Load — z niej wynika miejsce pozycji.
        var lines = await db.DocumentLines.AsNoTracking().Where(x => documentIds.Contains(x.DocumentId)).OrderBy(x => x.DocumentId).ThenBy(x => x.LineNumber).ThenBy(x => x.Id)
            .Select(x => new { x.DocumentId, x.Name, x.Gtin, x.ProductId, x.VatRateId }).ToListAsync(ct);
        var open = lines.Where(x => x.ProductId is null).ToList();
        string[] names = [.. open.Select(x => x.Name?.Trim()).OfType<string>().Where(x => x.Length > 0).Distinct()];
        string[] codes = [.. open.Select(x => ProductMatching.Gtin(x.Gtin)).OfType<string>().Distinct().SelectMany(ProductMatching.GtinForms)];
        var candidates = open.Count == 0 ? [] : await db.Products.AsNoTracking().Where(x => x.IsActive && (names.Contains(x.Name.Trim()) || x.Gtin != null && codes.Contains(x.Gtin.Trim())))
            .Select(x => new ProductCandidate(x.Id, x.Name, x.Gtin)).ToListAsync(ct);
        var found = lines.GroupBy(x => x.DocumentId).SelectMany(g => g.Select((x, i) =>
            (Line: x, Place: i + 1, Match: x.ProductId is { } id ? (id, (string?)null) : ProductMatching.Find(x.Name, x.Gtin, candidates) is { } match ? match : ((int ProductId, string? Match)?)null)))
            .Where(x => x.Match is not null && documents.ContainsKey(x.Line.DocumentId)).ToList();
        var products = await Load(db, [.. found.Select(x => x.Match!.Value.ProductId).Distinct()], ct);
        var rates = await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Id, x => string.IsNullOrEmpty(x.Name) ? x.Code : x.Name, ct);
        return [.. found.Select(x =>
        {
            var (id, match) = x.Match!.Value;
            var product = products[id];
            var differs = x.Line.VatRateId is { } rate && product.VatRateId is { } expected && rate != expected;
            return new DocumentCatalogLine(x.Line.DocumentId, documents[x.Line.DocumentId], x.Place, x.Line.Name, id, product.Label, match,
                differs ? rates[x.Line.VatRateId!.Value] : null, differs ? rates[product.VatRateId!.Value] : null);
        })];
    }
}
