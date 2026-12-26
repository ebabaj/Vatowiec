using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-099 §2: certyfikat KSeF wskazany przez użytkownika — plik .p12/.pfx albo para .crt i .key z Aplikacji Podatnika.
// Po sprawdzeniu zostaje sam certyfikat i klucz, zaszyfrowane razem kluczem usługi Operations; hasła pliku program nie zapisuje.
public sealed record KsefCertificateFile(X509Certificate2 Certificate, byte[] PrivateKey) : IDisposable
{
    public const int MaxFileLength = 64 * 1024, MaxPasswordLength = 200;

    public string Name => Certificate.GetNameInfo(X509NameType.SimpleName, false);
    public DateTimeOffset ValidTo => new(Certificate.NotAfter.ToUniversalTime());

    public static KsefCertificateFile Read(byte[] certificate, byte[]? key, string? password, DateTimeOffset now)
    {
        var found = key is null ? FromContainer(certificate, password) ?? FromParts(certificate, certificate, password) : FromParts(certificate, key, password);
        try
        {
            if (now >= found.ValidTo) throw new KsefException("ksef_certificate_expired", $"Certyfikat stracił ważność {found.ValidTo:yyyy-MM-dd}. Pobierz nowy w Aplikacji Podatnika KSeF.");
            // MF wydaje osobne certyfikaty: „Uwierzytelnienie” (podpis cyfrowy) i „Offline” (niezaprzeczalność, tylko kod QR faktury offline).
            if (found.Certificate.Extensions.OfType<X509KeyUsageExtension>().FirstOrDefault() is { } usage && !usage.KeyUsages.HasFlag(X509KeyUsageFlags.DigitalSignature))
                throw new KsefException("ksef_certificate_offline", "To certyfikat do wystawiania faktur offline — nie służy do logowania. Wskaż certyfikat KSeF typu „Uwierzytelnienie”.");
            using var rsa = found.Certificate.GetRSAPublicKey();
            using var ec = found.Certificate.GetECDsaPublicKey();
            if (rsa is { KeySize: < 2048 } || ec is { KeySize: < 256 } || (rsa is null && ec is null))
                throw new KsefException("ksef_certificate_key", "KSeF nie przyjmuje certyfikatu z takim kluczem. Potrzebny jest klucz RSA (co najmniej 2048 bitów) albo EC (co najmniej 256 bitów).");
            return found;
        }
        catch { found.Dispose(); throw; }
    }

    // Do zaszyfrowania kluczem usługi: [4 bajty długości certyfikatu][certyfikat DER][klucz PKCS#8].
    public byte[] Pack()
    {
        var raw = Certificate.RawData;
        return [.. BitConverter.GetBytes(raw.Length), .. raw, .. PrivateKey];
    }

    public static X509Certificate2 Unpack(byte[] packed)
    {
        var length = BitConverter.ToInt32(packed);
        using var certificate = X509CertificateLoader.LoadCertificate(packed.AsSpan(4, length));
        return WithKey(certificate, packed.AsSpan(4 + length)) ?? throw new CryptographicException("Klucz nie pasuje do certyfikatu.");
    }

    public void Dispose() { CryptographicOperations.ZeroMemory(PrivateKey); Certificate.Dispose(); }

    private static KsefCertificateFile? FromContainer(byte[] file, string? password)
    {
        if (file.AsSpan().IndexOf("-----BEGIN"u8) >= 0) return null;
        X509Certificate2Collection list;
        try { list = X509CertificateLoader.LoadPkcs12Collection(file, password, X509KeyStorageFlags.EphemeralKeySet | X509KeyStorageFlags.Exportable); }
        catch (CryptographicException) when (IsCertificate(file)) { throw KeyMissing(); }
        catch (CryptographicException) { throw WrongPassword(); }
        try
        {
            var own = list.Where(x => x.HasPrivateKey).ToList();
            if (own.Count == 0) throw KeyMissing();
            if (own.Count > 1) throw new KsefException("ksef_certificate_format", "Plik zawiera więcej niż jeden certyfikat z kluczem. Wskaż plik z jednym certyfikatem KSeF.");
            // Klucz wczytany z pliku .p12 Windows pozwala wyeksportować tylko w postaci zaszyfrowanej — stąd jednorazowe hasło.
            using AsymmetricAlgorithm key = (AsymmetricAlgorithm?)own[0].GetRSAPrivateKey() ?? own[0].GetECDsaPrivateKey() ?? throw KeyMissing();
            var once = Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
            var wrapped = key.ExportEncryptedPkcs8PrivateKey(once, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1));
            return new(X509CertificateLoader.LoadCertificate(own[0].RawData), Decrypted(wrapped, once));
        }
        finally { foreach (var item in list) item.Dispose(); }
    }

    private static KsefCertificateFile FromParts(byte[] certificate, byte[] key, string? password)
    {
        X509Certificate2 loaded;
        try
        {
            loaded = certificate.AsSpan().IndexOf("-----BEGIN"u8) >= 0 ? X509Certificate2.CreateFromPem(Encoding.ASCII.GetString(certificate)) : X509CertificateLoader.LoadCertificate(certificate);
        }
        catch (CryptographicException) { throw new KsefException("ksef_certificate_format", "Wskazany plik nie jest certyfikatem. Wskaż plik .p12 albo plik .crt i pasujący do niego plik .key."); }
        try
        {
            var plain = PrivateKeyOf(key, password);
            using var pair = WithKey(loaded, plain) ?? throw new KsefException("ksef_certificate_mismatch", "Plik klucza nie pasuje do certyfikatu. Wskaż plik .key pobrany razem z tym certyfikatem.");
            return new(loaded, plain);
        }
        catch { loaded.Dispose(); throw; }
    }

    // PEM (także zaszyfrowany hasłem) albo DER; zwraca klucz PKCS#8 bez hasła.
    private static byte[] PrivateKeyOf(byte[] file, string? password)
    {
        var text = Encoding.ASCII.GetString(file);
        for (var rest = text.AsSpan(); PemEncoding.TryFind(rest, out var found); rest = rest[found.Location.End..])
        {
            var label = rest[found.Label];
            if (!label.EndsWith("PRIVATE KEY")) continue;
            var data = Convert.FromBase64String(rest[found.Base64Data].ToString());
            if (label.SequenceEqual("ENCRYPTED PRIVATE KEY")) return Decrypted(data, password);
            using AsymmetricAlgorithm key = label.StartsWith("EC") ? ECDsa.Create() : RSA.Create();
            try
            {
                if (label.SequenceEqual("PRIVATE KEY")) return data;
                if (key is ECDsa ec) ec.ImportECPrivateKey(data, out _); else ((RSA)key).ImportRSAPrivateKey(data, out _);
                return key.ExportPkcs8PrivateKey();
            }
            catch (CryptographicException) { throw new KsefException("ksef_certificate_format", "Plik klucza jest zapisany w postaci, której program nie odczyta. Wskaż plik .key pobrany z Aplikacji Podatnika KSeF."); }
        }
        if (text.Contains("-----BEGIN", StringComparison.Ordinal)) throw KeyMissing();
        return Decrypted(file, password);
    }

    private static byte[] Decrypted(byte[] encrypted, string? password)
    {
        try { return System.Security.Cryptography.Pkcs.Pkcs8PrivateKeyInfo.DecryptAndDecode(password ?? "", encrypted, out _).Encode(); }
        catch (CryptographicException) { throw WrongPassword(); }
    }

    private static X509Certificate2? WithKey(X509Certificate2 certificate, ReadOnlySpan<byte> pkcs8)
    {
        try
        {
            using var rsaPublic = certificate.GetRSAPublicKey();
            if (rsaPublic is not null)
            {
                using var rsa = RSA.Create(); rsa.ImportPkcs8PrivateKey(pkcs8, out _);
                return certificate.CopyWithPrivateKey(rsa);
            }
            using var ec = ECDsa.Create(); ec.ImportPkcs8PrivateKey(pkcs8, out _);
            return certificate.CopyWithPrivateKey(ec);
        }
        catch (Exception error) when (error is CryptographicException or ArgumentException or InvalidOperationException) { return null; }
    }

    private static bool IsCertificate(byte[] file)
    {
        try { X509CertificateLoader.LoadCertificate(file).Dispose(); return true; }
        catch (CryptographicException) { return false; }
    }

    private static KsefException KeyMissing() => new("ksef_certificate_key_missing", "Plik nie zawiera klucza prywatnego. Wskaż plik .p12 albo certyfikat .crt razem z plikiem .key.");
    private static KsefException WrongPassword() => new("ksef_certificate_password", "Nie otwarto pliku — hasło jest niepoprawne albo plik jest uszkodzony. Wpisz hasło ustawione przy pobieraniu certyfikatu.");
}
