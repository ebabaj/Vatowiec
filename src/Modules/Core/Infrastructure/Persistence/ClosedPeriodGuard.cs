using Microsoft.EntityFrameworkCore;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-081 §2.2: zapis ewidencji w zamkniętym okresie jest wstrzymany. Jedno miejsce sprawdzenia dla ewidencji VAT,
// importu JPK_V7, KPiR i składek — każda ścieżka zapisu wywołuje je pod własną blokadą, przed zmianą danych.
public static class ClosedPeriodGuard
{
    public const string Code = "period_closed";

    // Pierwszy zamknięty miesiąc spośród podanych (RRRRMM) albo null.
    public static async Task<int?> FirstClosed(CompanyDbContext db, string area, IEnumerable<int> periods, CancellationToken ct)
    {
        var wanted = periods.Distinct().ToArray();
        if (wanted.Length == 0) return null;
        var closed = await db.ClosedPeriods.AsNoTracking().Where(x => x.Area == area && wanted.Contains(x.Period))
            .Select(x => x.Period).OrderBy(x => x).ToListAsync(ct);
        return closed.Count == 0 ? null : closed[0];
    }

    public static async Task<string?> Problem(CompanyDbContext db, string area, IEnumerable<int> periods, CancellationToken ct) =>
        await FirstClosed(db, area, periods, ct) is { } period ? ClosedPeriodAreas.Message(area, period) : null;
}
