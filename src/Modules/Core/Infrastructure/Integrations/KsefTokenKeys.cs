using System.Security;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-055: token KSeF zapisuje API, odczytuje wyłącznie usługa Operations.
// Format: [1 bajt wersji][32 bajty SHA-256 klucza publicznego][RSA-OAEP-SHA256(token UTF-8)].
public static class KsefTokenSeal
{
    private const byte Version = 1;
    public const int MaxTokenLength = 512;

    public static string KeyId(byte[] publicKey) => Convert.ToBase64String(SHA256.HashData(publicKey));

    public static byte[] Seal(ServiceKey key, string token)
    {
        var plain = Encoding.UTF8.GetBytes(token.Trim());
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(key.PublicKey, out _);
            var cipher = rsa.Encrypt(plain, RSAEncryptionPadding.OaepSHA256);
            return [Version, .. SHA256.HashData(key.PublicKey), .. cipher];
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    // ADR-099: certyfikat z kluczem jest za długi dla samego RSA — treść szyfruje jednorazowy klucz AES-GCM, a ten klucz RSA usługi.
    // Format: [1 bajt wersji = 2][32 bajty SHA-256 klucza publicznego][2 bajty długości][RSA(klucz AES)][12 nonce][16 znacznik][treść].
    public const byte LargeVersion = 2;

    public static byte[] SealLarge(ServiceKey key, byte[] plain)
    {
        var secret = RandomNumberGenerator.GetBytes(32);
        try
        {
            using var rsa = RSA.Create();
            rsa.ImportSubjectPublicKeyInfo(key.PublicKey, out _);
            var wrapped = rsa.Encrypt(secret, RSAEncryptionPadding.OaepSHA256);
            byte[] nonce = RandomNumberGenerator.GetBytes(12), tag = new byte[16], cipher = new byte[plain.Length];
            using var aes = new AesGcm(secret, tag.Length);
            aes.Encrypt(nonce, plain, cipher, tag);
            return [LargeVersion, .. SHA256.HashData(key.PublicKey), .. BitConverter.GetBytes((ushort)wrapped.Length), .. wrapped, .. nonce, .. tag, .. cipher];
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    // API: klucz usługi Operations z bazy System; brak = usługa jeszcze nie uruchomiona po aktualizacji.
    public static Task<ServiceKey?> CurrentKey(SystemDbContext system, CancellationToken ct) =>
        system.ServiceKeys.AsNoTracking().SingleOrDefaultAsync(x => x.Purpose == ServiceKey.KsefToken, ct);
}

// Usługa Operations: para kluczy RSA 3072; klucz prywatny w pliku chronionym Data Protection + DPAPI
// konta usługi, poza repozytorium i bazą. Klucz publiczny publikowany w ops.ServiceKeys.
public sealed class KsefTokenKeyStore(IConfiguration config, IHostEnvironment host)
{
    private const string FileName = "ksef-token.key.protected";
    private readonly object sync = new();
    private RSA? rsa;
    private byte[]? publicKey;

    public byte[] PublicKey { get { Load(); return publicKey!; } }

    public async Task Publish(SystemDbContext system, TimeProvider clock, CancellationToken ct)
    {
        var key = PublicKey;
        var id = KsefTokenSeal.KeyId(key);
        var row = await system.ServiceKeys.SingleOrDefaultAsync(x => x.Purpose == ServiceKey.KsefToken, ct);
        if (row?.KeyId == id) return;
        if (row is null) system.ServiceKeys.Add(row = new ServiceKey { Purpose = ServiceKey.KsefToken });
        row.PublicKey = key; row.KeyId = id; row.CreatedAtUtc = clock.GetUtcNow();
        await system.SaveChangesAsync(ct);
    }

    public string Unseal(byte[] sealedToken)
    {
        Load();
        if (sealedToken.Length < 34 || sealedToken[0] != 1)
            throw new KsefException("ksef_token_format", "Zapisany token KSeF jest nieczytelny. Wpisz token ponownie w ustawieniach firmy.");
        if (!sealedToken.AsSpan(1, 32).SequenceEqual(SHA256.HashData(publicKey!)))
            throw new KsefException("ksef_token_key", "Token KSeF zapisano przed zmianą klucza usługi. Wpisz token ponownie w ustawieniach firmy.");
        byte[] plain;
        try { plain = rsa!.Decrypt(sealedToken.AsSpan(33).ToArray(), RSAEncryptionPadding.OaepSHA256); }
        catch (CryptographicException) { throw new KsefException("ksef_token_format", "Zapisany token KSeF jest nieczytelny. Wpisz token ponownie w ustawieniach firmy."); }
        try { return Encoding.UTF8.GetString(plain); }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }

    public byte[] UnsealLarge(byte[] value)
    {
        Load();
        if (value.Length < 65 || value[0] != KsefTokenSeal.LargeVersion) throw new CryptographicException("Nieznany format zapisu.");
        if (!value.AsSpan(1, 32).SequenceEqual(SHA256.HashData(publicKey!))) throw new CryptographicException("Zapis zaszyfrowano innym kluczem usługi.");
        var wrapped = BitConverter.ToUInt16(value, 33);
        if (value.Length < 35 + wrapped + 28) throw new CryptographicException("Zapis jest niepełny.");
        var secret = rsa!.Decrypt(value.AsSpan(35, wrapped).ToArray(), RSAEncryptionPadding.OaepSHA256);
        try
        {
            var rest = value.AsSpan(35 + wrapped);
            var plain = new byte[rest.Length - 28];
            using var aes = new AesGcm(secret, 16);
            aes.Decrypt(rest[..12], rest[28..], rest[12..28], plain);
            return plain;
        }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    private void Load()
    {
        if (rsa != null) return;
        lock (sync)
        {
            if (rsa != null) return;
            var directory = Directory();
            var file = Path.Combine(directory, FileName);
            var protector = Protector(directory);
            var created = RSA.Create(3072);
            if (File.Exists(file))
            {
                var privateKey = protector.Unprotect(File.ReadAllBytes(file));
                try { created.ImportPkcs8PrivateKey(privateKey, out _); }
                finally { CryptographicOperations.ZeroMemory(privateKey); }
            }
            else
            {
                var privateKey = created.ExportPkcs8PrivateKey();
                try
                {
                    var temporary = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    File.WriteAllBytes(temporary, protector.Protect(privateKey));
                    File.Move(temporary, file);
                }
                finally { CryptographicOperations.ZeroMemory(privateKey); }
            }
            publicKey = created.ExportSubjectPublicKeyInfo();
            rsa = created;
        }
    }

    private string Directory()
    {
        var path = Path.GetFullPath(config["Ksef:KeyDirectory"] ?? Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "VATowiec", "ServerKeys", "KsefOperations"));
        var root = new DirectoryInfo(host.ContentRootPath);
        while (root.Parent != null && !File.Exists(Path.Combine(root.FullName, "AGENTS.md"))) root = root.Parent;
        if (path.Equals(root.FullName, StringComparison.OrdinalIgnoreCase) || path.StartsWith(root.FullName + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new SecurityException("Klucz tokenów KSeF musi znajdować się poza repozytorium.");
        System.IO.Directory.CreateDirectory(path);
        return path;
    }

    private static IDataProtector Protector(string directory)
    {
        if (!OperatingSystem.IsWindows()) throw new InvalidOperationException("Ochrona klucza tokenów KSeF wymaga Windows DPAPI.");
        var provider = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "keyring")), builder =>
        {
            builder.SetApplicationName("VATowiec.KsefOperations");
            if (OperatingSystem.IsWindows()) builder.ProtectKeysWithDpapi(protectToLocalMachine: false);
        });
        return provider.CreateProtector("VATowiec.KsefTokenKey.v1");
    }
}
