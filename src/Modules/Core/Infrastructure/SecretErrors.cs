using System.Security.Cryptography;

namespace Vatowiec.Core.Infrastructure;

/// <summary>
/// Klucz zapisany przez Data Protection + DPAPI (DataPort, GUS, FakturaXL) nie daje się odczytać: brak lub zmiana
/// pierścienia kluczy, brak dostępu do katalogu kluczy, uszkodzony szyfrogram. Taki stan oznacza „klucz niedostępny”
/// (NotConfigured), nie awarię programu. Stabilizacja 3 (przegląd §6.2): jedna lista zamiast kopii w endpointach.
/// </summary>
public static class SecretErrors
{
    public static bool IsUnreadable(Exception error) =>
        error is CryptographicException or InvalidOperationException or IOException or UnauthorizedAccessException;

    /// <summary>
    /// Zapis sekretu (szyfrowanie nowego klucza lub tokenu) się nie uda: jak <see cref="IsUnreadable"/> oraz odmowa
    /// pierścienia kluczy w niedozwolonym miejscu (<see cref="System.Security.SecurityException"/>, np. FakturaXL i KSeF
    /// w katalogu repozytorium). Odpowiedź: „nie można trwale zabezpieczyć”, bez zapisu.
    /// </summary>
    public static bool IsProtectionUnavailable(Exception error) => IsUnreadable(error) || error is System.Security.SecurityException;
}
