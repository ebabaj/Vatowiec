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
}
