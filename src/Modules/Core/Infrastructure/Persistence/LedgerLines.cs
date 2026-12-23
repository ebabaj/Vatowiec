using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;

namespace Vatowiec.Core.Infrastructure.Persistence;

// Pozycje dokumentów dla księgi i ewidencji przychodów, z kwotami uzupełnionymi według stopki VAT (DocumentLineAmounts, ADR-069 §7.13).
internal static class LedgerLines
{
    internal static async Task<ILookup<int, KpirSourceLine>> Read(CompanyDbContext db, IReadOnlyCollection<int> documentIds, CancellationToken ct)
    {
        var lines = await db.DocumentLines.AsNoTracking().Where(x => documentIds.Contains(x.DocumentId)).OrderBy(x => x.Id)
            .Select(x => new
            {
                x.DocumentId,
                x.Name,
                x.AccountingCategoryId,
                x.LineSaleDate,
                Amounts = new DocumentLineAmounts.Line(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.GrossAmount, x.IsBeforeCorrection)
            }).ToListAsync(ct);
        var summaries = (await db.DocumentVatSummaries.AsNoTracking().Where(x => documentIds.Contains(x.DocumentId))
            .Select(x => new { x.DocumentId, Item = new VatSourceSummary(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.VatAmountPLN) }).ToListAsync(ct))
            .ToLookup(x => x.DocumentId, x => x.Item);
        var rates = await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Rate, ct);
        return lines.GroupBy(x => x.DocumentId).SelectMany(document =>
        {
            var own = document.ToList();
            var amounts = DocumentLineAmounts.Complete([.. own.Select(x => x.Amounts)], [.. summaries[document.Key]], rates);
            return own.Select((x, i) => (document.Key, Line: new KpirSourceLine(x.Name, amounts[i].Net, amounts[i].Vat, x.Amounts.Gross, x.AccountingCategoryId,
                x.Amounts.IsBeforeCorrection, x.LineSaleDate)));
        }).ToLookup(x => x.Key, x => x.Line);
    }
}
