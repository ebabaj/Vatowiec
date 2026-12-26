using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using Microsoft.Extensions.DependencyInjection;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Xunit;

namespace Vatowiec.Tests;

// ADR-099: logowanie certyfikatem KSeF. Certyfikaty są tworzone w teście (dane fikcyjne), KSeF to atrapa.
public sealed class KsefCertificateTests
{
    private const string Password = "hasło-fikcyjne ąę", Challenge = "20990101-CR-0123456789-0123456789-AB";
    private static readonly DateTimeOffset Now = DateTimeOffset.UtcNow;

    internal static X509Certificate2 Create(bool ec, X509KeyUsageFlags usage = X509KeyUsageFlags.DigitalSignature, string subject = "CN=Jan Fikcyjny, SERIALNUMBER=TINPL-4444444444, C=PL", int days = 30)
    {
        using AsymmetricAlgorithm key = ec ? ECDsa.Create(ECCurve.NamedCurves.nistP256) : RSA.Create(2048);
        var request = key is ECDsa e ? new CertificateRequest(subject, e, HashAlgorithmName.SHA256) : new CertificateRequest(subject, (RSA)key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        request.CertificateExtensions.Add(new X509KeyUsageExtension(usage, true));
        return request.CreateSelfSigned(Now.AddDays(-60), Now.AddDays(days));
    }

    internal static byte[] Key(X509Certificate2 certificate, string? password)
    {
        using AsymmetricAlgorithm key = (AsymmetricAlgorithm?)certificate.GetRSAPrivateKey() ?? certificate.GetECDsaPrivateKey()!;
        return Encoding.ASCII.GetBytes(password is null ? key.ExportPkcs8PrivateKeyPem()
            : key.ExportEncryptedPkcs8PrivateKeyPem(password, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Sign_ProducesVerifiableXadesOverWholeDocument(bool ec)
    {
        using var certificate = Create(ec);
        var document = new XmlDocument { PreserveWhitespace = true };
        document.LoadXml(Encoding.UTF8.GetString(KsefAuthDocument.Sign(Challenge, KsefTests.CompanyNip, certificate, Now)));
        var root = document.DocumentElement!;
        Assert.Equal((KsefAuthDocument.Namespace, "AuthTokenRequest"), (root.NamespaceURI, root.LocalName));
        Assert.Equal(["Challenge", "ContextIdentifier", "SubjectIdentifierType", "Signature"], root.ChildNodes.Cast<XmlNode>().Select(x => x.LocalName));
        Assert.Equal((Challenge, KsefTests.CompanyNip, "certificateSubject"), (root.ChildNodes[0]!.InnerText, root.ChildNodes[1]!.InnerText, root.ChildNodes[2]!.InnerText));

        // Podpis i oba skróty sprawdza biblioteka .NET, a nie kod, który je policzył.
        CryptoConfig.AddAlgorithm(typeof(EcdsaVerifier), "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256");
        var signature = (XmlElement)root.LastChild!;
        var signed = new SignedXml(document);
        signed.LoadXml(signature);
        Assert.Equal(["", "#SignedProperties"], signed.SignedInfo!.References.Cast<Reference>().Select(x => x.Uri));
        Assert.True(Verify(signed, certificate));

        root.ChildNodes[1]!.FirstChild!.InnerText = "1111111111";
        var changed = new SignedXml(document);
        changed.LoadXml(signature);
        Assert.False(Verify(changed, certificate));
    }

    private static bool Verify(SignedXml signed, X509Certificate2 certificate)
    {
        using AsymmetricAlgorithm key = (AsymmetricAlgorithm?)certificate.GetRSAPublicKey() ?? certificate.GetECDsaPublicKey()!;
        return signed.CheckSignature(key);
    }

    [Fact]
    public void SubjectWithoutNumber_IsRecognizedByFingerprint()
    {
        using var person = Create(true, subject: "CN=Jan Fikcyjny, SERIALNUMBER=PNOPL-00000000000, C=PL");
        using var company = Create(true, subject: "CN=Firma fikcyjna, OID.2.5.4.97=VATPL-4444444444, C=PL");
        using var other = Create(true, subject: "CN=Bez numeru, C=PL");
        Assert.Equal(["certificateSubject", "certificateSubject", "certificateFingerprint"], new[] { person, company, other }.Select(KsefAuthDocument.SubjectIdentifierType));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void File_ReadsContainerAndPairAndPacksOnlyCertificateWithKey(bool ec)
    {
        using var certificate = Create(ec);
        var crt = Encoding.ASCII.GetBytes(certificate.ExportCertificatePem());
        var both = new[]
        {
            KsefCertificateFile.Read(certificate.Export(X509ContentType.Pkcs12, Password), null, Password, Now),
            KsefCertificateFile.Read(crt, Key(certificate, Password), Password, Now),
            KsefCertificateFile.Read(certificate.RawData, Key(certificate, null), null, Now),
            KsefCertificateFile.Read([.. crt, (byte)'\n', .. Key(certificate, Password)], null, Password, Now)
        };
        foreach (var file in both)
            using (file)
            {
                Assert.Equal("Jan Fikcyjny", file.Name);
                using var unpacked = KsefCertificateFile.Unpack(file.Pack());
                Assert.True(unpacked.HasPrivateKey);
                Assert.Equal(certificate.Thumbprint, unpacked.Thumbprint);
                Assert.NotEmpty(KsefAuthDocument.Sign(Challenge, KsefTests.CompanyNip, unpacked, Now));
            }
    }

    [Fact]
    public void File_ExplainsWhatIsWrong()
    {
        using var certificate = Create(true);
        using var other = Create(true);
        using var offline = Create(true, X509KeyUsageFlags.NonRepudiation);
        using var expired = Create(true, days: -1);
        string Code(X509Certificate2 x, byte[]? key, string? password) =>
            Assert.Throws<KsefException>(() => KsefCertificateFile.Read(key is null ? x.Export(X509ContentType.Pkcs12, Password) : x.RawData, key, password, Now)).Code;
        Assert.Equal("ksef_certificate_password", Code(certificate, null, "złe"));
        Assert.Equal("ksef_certificate_password", Code(certificate, Key(certificate, Password), "złe"));
        Assert.Equal("ksef_certificate_password", Code(certificate, Key(certificate, Password), null));
        Assert.Equal("ksef_certificate_mismatch", Code(certificate, Key(other, Password), Password));
        Assert.Equal("ksef_certificate_offline", Code(offline, Key(offline, Password), Password));
        Assert.Equal("ksef_certificate_expired", Code(expired, Key(expired, Password), Password));
        Assert.Equal("ksef_certificate_key_missing", Assert.Throws<KsefException>(() => KsefCertificateFile.Read(certificate.RawData, null, null, Now)).Code);
        Assert.Equal("ksef_certificate_key_missing", Assert.Throws<KsefException>(() => KsefCertificateFile.Read(Encoding.ASCII.GetBytes(certificate.ExportCertificatePem()), null, null, Now)).Code);
        Assert.Equal("ksef_certificate_format", Assert.Throws<KsefException>(() => KsefCertificateFile.Read("tekst"u8.ToArray(), Key(certificate, null), null, Now)).Code);
    }

    [Fact]
    public void LargeSeal_OnlyOperationsKeyOpensItAndChangeIsDetected()
    {
        var directory = Path.Combine(Path.GetTempPath(), "VatowiecKsefKeyTest", Guid.NewGuid().ToString("N"));
        try
        {
            var store = KsefTests.Store(directory);
            var plain = RandomNumberGenerator.GetBytes(3000);
            var value = KsefTokenSeal.SealLarge(new ServiceKey { PublicKey = store.PublicKey }, plain);
            Assert.Equal(plain, store.UnsealLarge(value));
            Assert.ThrowsAny<CryptographicException>(() => KsefTests.Store(Path.Combine(directory, "inny")).UnsealLarge(value));
            value[^1] ^= 1;
            Assert.ThrowsAny<CryptographicException>(() => store.UnsealLarge(value));
            Assert.ThrowsAny<CryptographicException>(() => store.UnsealLarge(value[..40]));
        }
        finally { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    [Fact]
    public async Task Client_LogsInWithSignedDocumentAndExplainsRejectedCertificate()
    {
        var mf = new KsefTests.FakeKsef();
        await using var provider = KsefTests.Services(mf);
        using var certificate = Create(true);
        var session = await provider.GetRequiredService<IKsefClient>().Authenticate(KsefEnvironments.Test, KsefTests.CompanyNip, certificate, default);
        Assert.Equal("access-jwt", session.AccessToken);
        Assert.Contains("ds:SignatureValue", mf.SignedLogin);
        Assert.Equal("application/xml", mf.SignedLoginType);
        Assert.Null(mf.DecryptedToken);

        var rejected = new KsefTests.FakeKsef { AuthStatus = 460 };
        await using var second = KsefTests.Services(rejected);
        var error = await Assert.ThrowsAsync<KsefException>(() => second.GetRequiredService<IKsefClient>().Authenticate(KsefEnvironments.Test, KsefTests.CompanyNip, certificate, default));
        Assert.Equal("ksef_auth_460", error.Code);
        Assert.Contains("certyfikat", error.Message);
    }

    // Weryfikacja ECDSA przez SignedXml (domyślnie .NET zna w podpisach XML tylko RSA i DSA).
    public sealed class EcdsaVerifier : SignatureDescription
    {
        public EcdsaVerifier() => (KeyAlgorithm, DigestAlgorithm, DeformatterAlgorithm) = (typeof(ECDsa).AssemblyQualifiedName, typeof(SHA256).AssemblyQualifiedName, typeof(Deformatter).AssemblyQualifiedName);
        public override HashAlgorithm CreateDigest() => SHA256.Create();
        public override AsymmetricSignatureDeformatter CreateDeformatter(AsymmetricAlgorithm key) => new Deformatter((ECDsa)key);

        private sealed class Deformatter(ECDsa key) : AsymmetricSignatureDeformatter
        {
            public override void SetHashAlgorithm(string strName) { }
            public override void SetKey(AsymmetricAlgorithm key) { }
            public override bool VerifySignature(byte[] rgbHash, byte[] rgbSignature) => key.VerifyHash(rgbHash, rgbSignature);
        }
    }
}
