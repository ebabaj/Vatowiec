using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace Vatowiec.Core.Infrastructure.Persistence;

/// <summary>
/// Jedna implementacja blokady <c>sp_getapplock</c> (stabilizacja 3, przegląd §5.3): wyłączna, związana
/// z bieżącą transakcją (zwalnia ją zatwierdzenie albo wycofanie), także między procesami API i usługi.
/// Nieuzyskana blokada kończy się <c>THROW</c> z numerem rozpoznawanym przez <see cref="SqlErrors"/>.
/// Wywołuj wewnątrz transakcji; nazwa zasobu jest parametrem SQL.
/// </summary>
public static class SqlAppLock
{
    public static Task Acquire(DatabaseFacade database, string resource, int errorNumber, string message, int timeoutMilliseconds,
        CancellationToken ct = default) =>
        database.ExecuteSqlInterpolatedAsync($"""
            DECLARE @result int;
            EXEC @result = sys.sp_getapplock @Resource={resource}, @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout={timeoutMilliseconds};
            IF @result < 0 THROW {errorNumber}, {message}, 1;
            """, ct);

    /// <summary>Blokada konfiguracji albo operacji w bazie systemowej lub firmy (numer 51000, jak dotąd).</summary>
    public static Task AcquireOperation(DatabaseFacade database, string resource, string message, int timeoutMilliseconds = 10000,
        CancellationToken ct = default) =>
        Acquire(database, resource, SqlErrors.SystemLockUnavailable, message, timeoutMilliseconds, ct);
}
