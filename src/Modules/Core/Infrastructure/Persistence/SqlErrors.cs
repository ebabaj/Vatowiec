using Microsoft.Data.SqlClient;

namespace Vatowiec.Core.Infrastructure.Persistence;

/// <summary>
/// Rozpoznanie błędów rzucanych przez kod SQL VATowca (stabilizacja 3, przegląd §5.3).
/// Numery 51000 i 51002 oznaczają historycznie dwie różne rzeczy: nieuzyskaną blokadę operacji
/// (<c>sp_getapplock</c>, np. <see cref="CompanyWriteLock"/> i blokada hierarchii kontrahentów w wyzwalaczu)
/// oraz odrzucenie zmiany niezmiennej historii przez wyzwalacz audytu. Wyzwalacze są w migracjach
/// (schematu nie zmieniamy), więc rozróżniamy je po komunikacie: każdy wyzwalacz niezmienności VATowca
/// mówi „niezmienn…” albo „immutable”. Tylko blokada jest „spróbuj za chwilę”; naruszenie historii
/// to błąd programu, którego ponawianie nic nie da.
/// </summary>
public static class SqlErrors
{
    /// <summary>Numer z <see cref="CompanyWriteLock"/> (blokada operacji w bazie firmy).</summary>
    public const int CompanyLockUnavailable = 51002;

    /// <summary>Numer blokad konfiguracji i operacji w bazie systemowej (<c>sp_getapplock</c> w kodzie).</summary>
    public const int SystemLockUnavailable = 51000;

    /// <summary>Nie uzyskano blokady operacji — nic nie zapisano, można ponowić za chwilę.</summary>
    public static bool IsLockUnavailable(SqlException error) =>
        error.Number is SystemLockUnavailable or CompanyLockUnavailable && !IsImmutableHistory(error);

    /// <summary>Nie uzyskano blokady <see cref="CompanyWriteLock"/> w bazie firmy.</summary>
    public static bool IsCompanyLockUnavailable(SqlException error) =>
        error.Number == CompanyLockUnavailable && !IsImmutableHistory(error);

    /// <summary>Wyzwalacz odrzucił zmianę albo usunięcie niezmiennej historii (audyt, oryginały).</summary>
    public static bool IsImmutableHistory(SqlException error) =>
        error.Number is >= 51000 and < 52000 &&
        (error.Message.Contains("niezmienn", StringComparison.OrdinalIgnoreCase) ||
         error.Message.Contains("immutable", StringComparison.OrdinalIgnoreCase));
}
