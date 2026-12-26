using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-102: czyta przychody i sprzedaż z ewidencji VAT dla kontroli zgodności (reguły ma LedgerVatComparison). Niczego nie zapisuje.
public sealed class LedgerVatService(CompanyDbContext db)
{
    private static readonly string[] SaleBase = [.. LedgerVatComparison.SaleBase], BuyerNet = [.. JpkV7Fields.BuyerNet];

    public async Task<LedgerVatResponse> Read(int period, CancellationToken ct)
    {
        Validate(period, period);
        var rows = (await Compare(period, period, ct)).Select(x => x.Row).OrderBy(x => x.State switch { LedgerVatStates.Check => 0, LedgerVatStates.Explained => 1, _ => 2 })
            .ThenBy(x => x.IssueDate).ThenBy(x => x.DocumentId).ToArray();
        var purchases = await (from a in db.VatRegisterAmounts.AsNoTracking()
                               join e in db.VatRegisterEntries.AsNoTracking() on a.EntryId equals e.Id
                               where e.Period == period && e.Register == VatRegisterKind.Sale && e.ExportToJpk && BuyerNet.Contains(a.Field)
                               select (decimal?)a.Amount).SumAsync(ct) ?? 0;
        List<string> remarks = [];
        if (await IsExempt(period, ct)) remarks.Add($"W miesiącu {ClosedPeriodAreas.Month(period)} firma jest zwolniona z VAT, więc nie ma czego porównywać.");
        return new(period, rows, purchases, [.. remarks]);
    }

    /// <summary>Liczba dokumentów w każdym miesiącu zakresu (najwyżej rok) i ile z nich wymaga sprawdzenia.</summary>
    public async Task<DocumentMonthCount[]> Months(int from, int to, CancellationToken ct)
    {
        Validate(from, to);
        return [.. (await Compare(from, to, ct)).GroupBy(x => x.Period).OrderBy(x => x.Key).Select(x => new DocumentMonthCount(x.Key, x.Count(), x.Count(r => r.Row.State == LedgerVatStates.Check)))];
    }

    private static void Validate(int from, int to)
    {
        if (!TablePeriods.ValidMonth(from) || !TablePeriods.ValidMonth(to) || to < from || TablePeriods.Months(from, to) > 12)
            throw new VatEntryException(400, "validation_failed", "Podaj miesiąc albo zakres najwyżej 12 miesięcy.");
    }

    private async Task<bool> IsExempt(int period, CancellationToken ct) => (await ExemptMonths(ct))(period);

    private async Task<Func<int, bool>> ExemptMonths(CancellationToken ct)
    {
        // Rok jest smallint — okres RRRRMM liczymy po odczycie.
        var settings = (await db.TaxYearSettings.AsNoTracking().Where(x => x.VatStatus != null).Select(x => new { x.Year, x.FromMonth, x.VatStatus }).ToListAsync(ct))
            .Select(x => new { Period = x.Year * 100 + x.FromMonth, x.VatStatus }).ToList();
        return period => TaxYearSettingRules.EffectiveFor(settings, x => x.Period, period)?.VatStatus == VatStatuses.Exempt;
    }

    private async Task<List<(int Period, LedgerVatRow Row)>> Compare(int from, int to, CancellationToken ct)
    {
        // Przed październikiem 2020 ewidencja nie ma pól JPK_V7, a podatnik zwolniony nie ma ewidencji sprzedaży VAT.
        var isExempt = await ExemptMonths(ct);
        var months = Enumerable.Range(0, TablePeriods.Months(from, to)).Select(x => TablePeriods.Shift(from, x)).Where(x => x >= JpkV7Fields.FirstEntryPeriod && !isExempt(x)).ToArray();
        if (months.Length == 0) return [];
        // Dokumenty wskazuje podzapytanie, nie lista identyfikatorów — rok może mieć ich tysiące.
        var ids = db.KpirEntries.Where(x => x.Period >= from && x.Period <= to && ((x.SalesRevenue ?? 0) != 0 || (x.OtherRevenue ?? 0) != 0)).Select(x => x.DocumentId)
            .Union(db.RevenueEntries.Where(x => x.Period >= from && x.Period <= to && x.DocumentId != null).Select(x => x.DocumentId!.Value))
            .Union(db.VatRegisterEntries.Where(x => x.Period >= from && x.Period <= to && x.Register == VatRegisterKind.Sale && x.ExportToJpk
                && db.VatRegisterAmounts.Any(a => a.EntryId == x.Id && a.Amount != 0 && SaleBase.Contains(a.Field))).Select(x => x.DocumentId));
        var advanceKind = db.DocumentRelationKinds.Where(x => x.Code == "ADV").Select(x => x.Id);
        var relations = await db.DocumentRelations.AsNoTracking().Where(x => ids.Contains(x.DocumentId) && advanceKind.Contains(x.RelationKindId))
            .Select(x => new
            {
                x.DocumentId,
                // Faktura zaliczkowa bez powiązania z dokumentem — po numerze KSeF, który wskazuje tylko jeden dokument.
                Advance = x.RelatedDocumentId ?? (x.RelatedKsefNumber == null ? null : db.Documents.Where(d => d.KsefNumber == x.RelatedKsefNumber).Select(d => (int?)d.Id).FirstOrDefault())
            }).ToListAsync(ct);
        var advances = relations.Where(x => x.Advance is not null).Select(x => (x.DocumentId, Advance: x.Advance!.Value)).Distinct().ToLookup(x => x.DocumentId, x => x.Advance);
        var advanceIds = advances.SelectMany(x => x).Distinct().ToArray();

        var income = (await db.KpirEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId))
                .Select(x => new { x.DocumentId, x.Period, Amount = (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0) }).ToListAsync(ct))
            .Concat(await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value))
                .Select(x => new { DocumentId = x.DocumentId!.Value, x.Period, Amount = x.Amounts.Sum(a => a.Amount) }).ToListAsync(ct))
            .ToLookup(x => x.DocumentId, x => new LedgerVatIncome(x.Period, x.Amount));

        var sales = db.VatRegisterEntries.AsNoTracking().Where(x => x.Register == VatRegisterKind.Sale && (ids.Contains(x.DocumentId) || advanceIds.Contains(x.DocumentId)));
        var saleIds = sales.Select(x => x.Id);
        var amounts = (await db.VatRegisterAmounts.AsNoTracking().Where(x => saleIds.Contains(x.EntryId)).Select(x => new { x.EntryId, x.Field, x.Amount }).ToListAsync(ct)).ToLookup(x => x.EntryId);
        var markers = (await db.VatRegisterMarkers.AsNoTracking().Where(x => saleIds.Contains(x.EntryId)).Select(x => new { x.EntryId, x.Code }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => x.Code);
        var stored = await sales.Select(x => new { x.Id, x.DocumentId, x.Period, x.SaleDate, x.EventKind, x.ExportToJpk, x.ExclusionReason, x.MarginPurchaseValue, x.ExchangeRate }).ToListAsync(ct);
        var entries = stored.ToLookup(x => x.DocumentId, x => new LedgerVatEntry(x.Period, x.SaleDate, x.EventKind, x.ExportToJpk, x.ExclusionReason,
            amounts[x.Id].GroupBy(a => a.Field).ToDictionary(a => a.Key, a => a.Sum(v => v.Amount)), markers[x.Id].ToHashSet(StringComparer.Ordinal), x.MarginPurchaseValue));
        var entryRates = stored.Where(x => x.ExchangeRate is not null).ToLookup(x => x.DocumentId, x => x.ExchangeRate!.Value);

        var rates = (await (from r in db.DocumentExchangeRates.AsNoTracking()
                            join k in db.ExchangeRateKinds.AsNoTracking() on r.ExchangeRateKindId equals k.Id
                            where ids.Contains(r.DocumentId) && r.DocumentLineId == null && r.DocumentPaymentId == null && r.Rate != null
                                && (k.Code == DocumentRateKinds.Document || k.Code == DocumentRateKinds.Income)
                            orderby r.Id
                            select new { r.DocumentId, k.Code, r.Rate }).ToListAsync(ct)).ToLookup(x => (x.DocumentId, x.Code), x => x.Rate);
        var outsideMap = await db.VatFaMappings.AsNoTracking().Where(x => x.SchemaVersion == JpkV7Fields.SchemaVersion).Select(x => new { x.VatCategoryId, x.VatRateId, x.OutsideJpk }).ToListAsync(ct);
        bool IsOutside(int category, int? rate) => (outsideMap.FirstOrDefault(x => x.VatCategoryId == category && x.VatRateId == rate && rate is not null)
            ?? outsideMap.FirstOrDefault(x => x.VatCategoryId == category && x.VatRateId is null))?.OutsideJpk == true;
        var outside = (await db.DocumentVatSummaries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => new { x.DocumentId, x.VatCategoryId, x.VatRateId, x.NetAmount }).ToListAsync(ct))
            .Where(x => IsOutside(x.VatCategoryId, x.VatRateId)).GroupBy(x => x.DocumentId).ToDictionary(x => x.Key, x => x.Sum(s => s.NetAmount ?? 0));
        var cash = (await (from d in db.DocumentDescriptions.AsNoTracking()
                           join k in db.DocumentDescriptionKinds.AsNoTracking() on d.DescriptionKindId equals k.Id
                           where ids.Contains(d.DocumentId) && d.DocumentLineId == null && k.Code == "CASH"
                           select d.DocumentId).Distinct().ToListAsync(ct)).ToHashSet();
        var lines = await db.DocumentLines.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).GroupBy(x => x.DocumentId).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var documents = await (from d in db.Documents.AsNoTracking()
                               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                               where ids.Contains(d.Id)
                               select new
                               {
                                   d.Id,
                                   d.Number,
                                   d.IssueDate,
                                   d.SaleDate,
                                   d.PeriodTo,
                                   d.CurrencyCode,
                                   k.InvoiceKind,
                                   Counterparty = (from p in db.DocumentParties
                                                   join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                                   where p.DocumentId == d.Id && r.Code == (k.Direction == DocumentDirection.Purchase ? "Seller" : "Buyer") && k.Direction != DocumentDirection.Internal
                                                   orderby p.Id
                                                   select CompanyDbContext.ContractorNameOn(p.ContractorId, d.IssueDate)).FirstOrDefault()
                               }).ToListAsync(ct);

        List<(int, LedgerVatRow)> rows = [];
        foreach (var d in documents)
        {
            // Kurs, którym policzono ewidencję VAT; bez niego kurs całego dokumentu.
            decimal? vatRate = entryRates[d.Id].Distinct().ToArray() is [var one] ? one : rates[(d.Id, DocumentRateKinds.Document)].FirstOrDefault();
            var document = new LedgerVatDocument(d.Id, d.Number, d.IssueDate, d.SaleDate, d.PeriodTo, d.Counterparty, d.InvoiceKind, cash.Contains(d.Id), lines.GetValueOrDefault(d.Id), d.CurrencyCode,
                vatRate, rates[(d.Id, DocumentRateKinds.Income)].FirstOrDefault(), outside.GetValueOrDefault(d.Id),
                advances[d.Id].Any() ? advances[d.Id].SelectMany(x => entries[x]).Sum(LedgerVatComparison.Base) : null, [.. income[d.Id]], [.. entries[d.Id]]);
            foreach (var month in months)
                if (LedgerVatComparison.Compare(document, month) is { } row) rows.Add((month, row));
        }
        // Wpis ewidencji przychodów bez dokumentu (raport kasy, dowód wewnętrzny wpisany ręcznie) — ewidencja VAT wskazuje zawsze dokument.
        var loose = await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == null && x.Period >= from && x.Period <= to)
            .Select(x => new { x.Id, x.Period, x.ProofNumber, x.RevenueDate, Amount = x.Amounts.Sum(a => a.Amount) }).ToListAsync(ct);
        rows.AddRange(loose.Where(x => x.Amount != 0 && months.Contains(x.Period)).Select(x => (x.Period, new LedgerVatRow($"r{x.Id}", null, x.ProofNumber, x.RevenueDate, null, x.Amount, 0, LedgerVatStates.Check,
            "Wpis ewidencji przychodów bez dokumentu — program nie wie, któremu wierszowi ewidencji VAT odpowiada. Dodaj dokument (np. raport kasy) i ujmij go w obu ewidencjach."))));
        return rows;
    }
}
