using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Printing;

// ADR-083 §3.1: dane wydruku księgi — miesiące jednego roku (Lp. i sumy jak na ekranie księgi, KpirEntryService),
// przeniesienie od 1 stycznia i dane firmy (kontrahent 0) na ostatni dzień okresu.
public sealed class KpirPrintService(CompanyDbContext db, TimeProvider clock)
{
    public async Task<PrintModel> Book(int from, int to, CancellationToken ct)
    {
        if (!ClosedPeriodAreas.IsPeriod(from) || !ClosedPeriodAreas.IsPeriod(to) || to < from || from / 100 != to / 100)
            throw new VatEntryException(400, "validation_failed", "Wydruk księgi obejmuje miesiące jednego roku (RRRRMM–RRRRMM).",
                new() { ["Period"] = ["Miesiące jednego roku."] });
        if (IncomeTaxRules.KpirLayoutFor(from / 100) is null)
            throw new VatEntryException(400, "kpir_layout_missing", $"Program nie zna wzoru księgi na rok {from / 100}.");
        var month = await new KpirEntryService(db, clock).Month(from, to, ct);
        var before = KpirPrintModel.Subtract(month.YearToDate, month.Month);
        var company = await Company(db, new DateOnly(to / 100, to % 100, 1).AddMonths(1).AddDays(-1), ct);
        return KpirPrintModel.Build(new KpirPrintData(company, from, to, month.Entries, before, month.Notice, clock.GetUtcNow()));
    }

    public static async Task<PrintCompany> Company(CompanyDbContext db, DateOnly day, CancellationToken ct)
    {
        var view = (await DocumentStore.PartyViews(db, [0], day, ct)).FirstOrDefault();
        var taxId = await db.Contractors.AsNoTracking().Where(x => x.Id == 0).Select(x => x.TaxId).SingleOrDefaultAsync(ct);
        return new PrintCompany(view?.Name, view?.Address, taxId);
    }
}
