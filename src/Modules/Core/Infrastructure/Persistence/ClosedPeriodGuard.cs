using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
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

    public static string Snapshot(ClosedPeriod row) => JsonSerializer.Serialize(new { row.Area, row.Period, row.Notes, row.ActorName, row.ClosedAtUtc });

    // Jedyny zapis zamknięcia (w transakcji wywołującego): okresy już zamknięte zostają bez zmian, każdy nowy ma wpis w historii.
    public static async Task Close(CompanyDbContext db, string area, int[] periods, string? notes, VatEntryActor actor, DateTimeOffset now, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
        var wanted = periods.Distinct().ToArray();
        var existing = await db.ClosedPeriods.Where(x => x.Area == area && wanted.Contains(x.Period)).Select(x => x.Period).ToListAsync(ct);
        var added = wanted.Except(existing).Order().Select(period => new ClosedPeriod
        {
            Area = area,
            Period = period,
            Notes = string.IsNullOrWhiteSpace(notes) ? null : notes.Trim(),
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            ClosedAtUtc = now
        }).ToList();
        db.ClosedPeriods.AddRange(added);
        await db.SaveChangesAsync(ct);
        foreach (var row in added)
            db.DocumentChanges.Add(new DocumentChange("ClosedPeriod", row.Id, actor.Id, actor.Issuer, actor.Name, now, actor.CorrelationId, null, Snapshot(row)));
        await db.SaveChangesAsync(ct);
    }
}
