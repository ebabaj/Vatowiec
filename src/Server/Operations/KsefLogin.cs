using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Operations;

// ADR-099 §3: jedno logowanie do KSeF dla pobierania i wysyłki. Zapisany certyfikat ma pierwszeństwo; gdy jest nieważny, program mówi o tym
// i nie przechodzi po cichu na token.
public static class KsefLogin
{
    public static async Task<KsefSession> Open(CompanyDbContext db, KsefConfiguration config, IKsefClient client, KsefTokenKeyStore keys, TimeProvider clock, CancellationToken ct)
    {
        if (!config.CanLogIn) throw new KsefException("ksef_token_missing", "Brak certyfikatu i tokenu KSeF. Dodaj certyfikat albo token w ustawieniach firmy.");
        var nip = KsefSync.Nip(await db.CompanyProfiles.AsNoTracking().Select(x => x.Nip).SingleOrDefaultAsync(ct))
            ?? KsefSync.Nip(await db.Contractors.AsNoTracking().Where(x => x.Id == Contractor.OwnCompanyId).Select(x => x.TaxId).SingleOrDefaultAsync(ct))
            ?? throw new KsefException("ksef_nip_missing", "Firma nie ma wpisanego NIP — KSeF wymaga NIP jako kontekstu logowania.");
        if (config.ProtectedCertificate is { } certificate)
        {
            if (config.CertificateValidToUtc <= clock.GetUtcNow())
                throw new KsefException("ksef_certificate_expired", $"Certyfikat KSeF stracił ważność {config.CertificateValidToUtc:yyyy-MM-dd}. Wczytaj nowy w ustawieniach firmy.");
            byte[]? packed = null;
            try
            {
                packed = keys.UnsealLarge(certificate);
                using var own = KsefCertificateFile.Unpack(packed);
                return await client.Authenticate(config.Environment, nip, own, ct);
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
        return await client.Authenticate(config.Environment, nip, token, ct);
    }
}
