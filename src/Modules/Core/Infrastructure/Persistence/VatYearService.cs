using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence.Files;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-108: czyta ewidencję VAT i deklaracje roku dla zestawienia rocznego (układa je VatYearSummary). Niczego nie zapisuje.
public sealed class VatYearService(CompanyDbContext db, CompanyFileStorage files, TimeProvider clock, JpkDefinitionBook definitions)
{
    public async Task<VatYearResponse> Read(int year, CancellationToken ct)
    {
        if (year is < 2000 or > 9998) throw new VatEntryException(400, "validation_failed", "Podaj rok od 2000.");
        var (from, to) = (year * 100 + 1, year * 100 + 12);
        var today = PolishTime.Today(clock);
        var entries = db.VatRegisterEntries.AsNoTracking().Where(x => x.Period >= from && x.Period <= to);
        // Faktura do paragonu jest w ewidencji, ale nie w jej sumach (art. 109 ust. 3d ustawy o VAT) — jak na ekranie Rejestry VAT i w deklaracji.
        var receipts = entries.Where(x => db.VatRegisterMarkers.Any(m => m.EntryId == x.Id && m.Code == JpkV7Fields.InvoiceToReceipt));
        var counted = entries.Where(x => x.ExportToJpk && !db.VatRegisterMarkers.Any(m => m.EntryId == x.Id && m.Code == JpkV7Fields.InvoiceToReceipt));
        var sums = await (from a in db.VatRegisterAmounts.AsNoTracking()
                          join e in counted on a.EntryId equals e.Id
                          group a.Amount by new { e.Period, e.Register, a.Field } into g
                          select new VatYearSum(g.Key.Period, g.Key.Register, g.Key.Field, g.Sum())).ToListAsync(ct);
        var fp = await receipts.Where(x => x.ExportToJpk).GroupBy(x => x.Period).Select(g => new { g.Key, Count = g.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        var counts = (await entries.GroupBy(x => x.Period).Select(g => new { g.Key, All = g.Count(), Outside = g.Count(x => !x.ExportToJpk) }).ToListAsync(ct))
            .Select(x => new VatYearCount(x.Key, x.All, fp.GetValueOrDefault(x.Key), x.Outside)).ToArray();

        var declarations = await db.Declarations.AsNoTracking()
            .Where(x => x.Period >= from && x.Period <= to && !x.IsOnDemand && (x.FormCode == JpkV7Forms.Monthly || x.FormCode == JpkV7Forms.Quarterly))
            .Select(x => new VatYearFile(x.Id, x.FormCode, x.Period!.Value, x.Status, x.DocumentNumber, x.IsExternal, x.TaxDue, x.Surplus, x.CarryForward, x.PreviousSurplus)).ToListAsync(ct);
        var jpk = new JpkVatFileService(db, files, clock, definitions);
        int[] shown = [.. declarations.GroupBy(x => (x.Form, x.Period)).Select(VatYearSummary.WithDeclaration).OfType<VatYearFile>().Select(x => x.Id)];
        var declared = await jpk.DeclaredAmounts(shown, ct);
        var changed = await jpk.ChangedSinceSent(from, to, ct);
        var legacy = await db.LegacyVatSettlements.AsNoTracking().Where(x => x.Period >= from && x.Period <= to)
            .Select(x => new VatYearLegacy(x.Period, x.IsQuarterly, x.OutputTax, x.InputTax, x.CarryForward)).ToListAsync(ct);

        // Rok jest smallint — okres RRRRMM liczymy po odczycie.
        var settings = (await db.TaxYearSettings.AsNoTracking().Where(x => x.VatStatus != null).Select(x => new { x.Year, x.FromMonth, x.VatStatus }).ToListAsync(ct))
            .Select(x => new { Period = x.Year * 100 + x.FromMonth, x.VatStatus }).ToList();
        var exempt = Enumerable.Range(from, 12).Where(m => TaxYearSettingRules.EffectiveFor(settings, x => x.Period, m)?.VatStatus == VatStatuses.Exempt).ToHashSet();
        var form = await db.CompanyProfiles.AsNoTracking().Select(x => x.JpkVatForm).SingleAsync(ct);
        int[] years = [.. (await db.VatRegisterEntries.AsNoTracking().Select(x => x.Period / 100).Distinct().ToListAsync(ct))
            .Concat(await db.Declarations.AsNoTracking().Where(x => x.Period != null && x.FormCode.StartsWith("JPK_V7")).Select(x => x.Period!.Value / 100).Distinct().ToListAsync(ct))
            .Concat(await db.LegacyVatSettlements.AsNoTracking().Select(x => x.Period / 100).Distinct().ToListAsync(ct)).Append(year).Append(today.Year).Distinct().Order()];
        return VatYearSummary.Build(new(year, TablePeriods.Of(today), JpkV7Forms.FromProfile(form is { } value ? (byte)value : null), exempt, sums, counts, declarations, declared,
            changed.ToHashSet(), legacy), years);
    }
}
