using System.Security.Cryptography;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Operations;

// ADR-099 §3: jedno logowanie do KSeF dla pobierania i wysyłki. Zapisany certyfikat ma pierwszeństwo; gdy jest nieważny, program mówi o tym
// i nie przechodzi po cichu na token.
public static class KsefLogin
{
    public static async Task<KsefSession> Open(CompanyDbContext db, KsefConfiguration config, IKsefClient client, KsefTokenKeyStore keys, TimeProvider clock, CancellationToken ct, string? environment = null)
    {
        if (!config.CanLogIn) throw new KsefException("ksef_token_missing", "Brak certyfikatu i tokenu KSeF. Dodaj certyfikat albo token w ustawieniach firmy.");
        var nip = await KsefSubmissions.CompanyNip(db, ct) ?? throw new KsefException("ksef_nip_missing", "Firma nie ma wpisanego NIP — KSeF wymaga NIP jako kontekstu logowania.");
        if (config.ProtectedCertificate is { } certificate)
        {
            if (config.CertificateValidToUtc <= clock.GetUtcNow())
                throw new KsefException("ksef_certificate_expired", $"Certyfikat KSeF stracił ważność {config.CertificateValidToUtc:yyyy-MM-dd}. Wczytaj nowy w ustawieniach firmy.");
            byte[]? packed = null;
            try
            {
                packed = keys.UnsealLarge(certificate);
                using var own = KsefCertificateFile.Unpack(packed);
                return await client.Authenticate(environment ?? config.Environment, nip, own, ct);
            }
            catch (Exception error) when (error is CryptographicException or ArgumentException)
            {
                throw new KsefException("ksef_certificate_unreadable", "Nie można odczytać zapisanego certyfikatu KSeF (zmienił się klucz usługi Operations albo zapis jest uszkodzony). Wczytaj certyfikat ponownie w ustawieniach firmy.");
            }
            finally { if (packed is not null) CryptographicOperations.ZeroMemory(packed); }
        }
        string token;
        try { token = keys.Unseal(config.ProtectedToken!); }
        catch (Exception error) when (error is CryptographicException or FormatException or ArgumentException)
        {
            throw new KsefException("ksef_token_unreadable", "Nie można odczytać zapisanego tokenu KSeF (zmienił się klucz usługi Operations albo zapis jest uszkodzony). Wpisz token ponownie w ustawieniach firmy.");
        }
        // Token zapisany przed wprowadzeniem daty ważności: datę zapisze pobieranie razem ze swoim wynikiem.
        config.TokenValidTo ??= KsefTokenValidity.ValidTo(token, config.Environment);
        return await client.Authenticate(environment ?? config.Environment, nip, token, ct);
    }
}
