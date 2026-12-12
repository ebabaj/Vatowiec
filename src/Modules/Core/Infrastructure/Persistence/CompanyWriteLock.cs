namespace Vatowiec.Core.Infrastructure.Persistence;

public static class CompanyWriteLock
{
    // Blokada SQL związana z transakcją, także przy wielu procesach API (numer 51002 — SqlErrors).
    public static Task Acquire(CompanyDbContext db, string resource, CancellationToken ct = default) =>
        SqlAppLock.Acquire(db.Database, resource, SqlErrors.CompanyLockUnavailable, "Nie uzyskano blokady operacji.", 10000, ct);
}
