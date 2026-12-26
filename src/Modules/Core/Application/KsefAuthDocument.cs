using System.Globalization;
using System.Numerics;
using System.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Vatowiec.Core.Application;

// ADR-099 §3: dokument logowania AuthTokenRequest podpisany certyfikatem KSeF (XAdES-BES, podpis otaczany). Wymagania MF:
// ksef-api „auth/podpis-xades.md” i schemat_auth_v2-0.xsd. SignedXml nie podpisuje kluczem EC, a certyfikaty KSeF mają klucz
// P-256, dlatego podpis składamy z jego części; postać kanoniczną (exc-c14n) liczy biblioteka .NET.
public static partial class KsefAuthDocument
{
    public const string Namespace = "http://ksef.mf.gov.pl/auth/token/2.0";
    private const string Ds = SignedXml.XmlDsigNamespaceUrl, Xades = "http://uri.etsi.org/01903/v1.3.2#";
    private const string RsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#rsa-sha256", EcdsaSha256 = "http://www.w3.org/2001/04/xmldsig-more#ecdsa-sha256";

    public static byte[] Sign(string challenge, string nip, X509Certificate2 certificate, DateTimeOffset now)
    {
        using var rsa = certificate.GetRSAPrivateKey();
        using var ecdsa = rsa is null ? certificate.GetECDsaPrivateKey() : null;
        if (rsa is null && ecdsa is null) throw new CryptographicException("Certyfikat nie ma klucza prywatnego RSA ani EC.");

        var content = $"<AuthTokenRequest xmlns=\"{Namespace}\"><Challenge>{Escape(challenge)}</Challenge><ContextIdentifier><Nip>{Escape(nip)}</Nip></ContextIdentifier>" +
            $"<SubjectIdentifierType>{SubjectIdentifierType(certificate)}</SubjectIdentifierType>";
        const string end = "</AuthTokenRequest>";
        var serial = new BigInteger(certificate.SerialNumberBytes.Span, isUnsigned: true, isBigEndian: true).ToString(CultureInfo.InvariantCulture);
        // Minuta zapasu na różnicę zegarów, jak w kliencie MF.
        var time = now.ToUniversalTime().AddMinutes(-1).ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);
        var properties = $"<xades:SignedProperties xmlns:xades=\"{Xades}\" Id=\"SignedProperties\"><xades:SignedSignatureProperties><xades:SigningTime>{time}</xades:SigningTime>" +
            $"<xades:SigningCertificate><xades:Cert><xades:CertDigest><ds:DigestMethod xmlns:ds=\"{Ds}\" Algorithm=\"{SignedXml.XmlDsigSHA256Url}\"/>" +
            $"<ds:DigestValue xmlns:ds=\"{Ds}\">{Convert.ToBase64String(certificate.GetCertHash(HashAlgorithmName.SHA256))}</ds:DigestValue></xades:CertDigest>" +
            $"<xades:IssuerSerial><ds:X509IssuerName xmlns:ds=\"{Ds}\">{Escape(certificate.Issuer)}</ds:X509IssuerName><ds:X509SerialNumber xmlns:ds=\"{Ds}\">{serial}</ds:X509SerialNumber></xades:IssuerSerial>" +
            "</xades:Cert></xades:SigningCertificate></xades:SignedSignatureProperties></xades:SignedProperties>";
        var info = $"<ds:SignedInfo xmlns:ds=\"{Ds}\"><ds:CanonicalizationMethod Algorithm=\"{SignedXml.XmlDsigExcC14NTransformUrl}\"/>" +
            $"<ds:SignatureMethod Algorithm=\"{(rsa is null ? EcdsaSha256 : RsaSha256)}\"/>" +
            Reference("", null, content + end, enveloped: true) + Reference("#SignedProperties", "http://uri.etsi.org/01903#SignedProperties", properties, enveloped: false) + "</ds:SignedInfo>";
        var data = Canonical(info);
        var signature = rsa?.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
            ?? ecdsa!.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return Encoding.UTF8.GetBytes("<?xml version=\"1.0\" encoding=\"utf-8\"?>" + content + $"<ds:Signature xmlns:ds=\"{Ds}\" Id=\"Signature\">" + info +
            $"<ds:SignatureValue>{Convert.ToBase64String(signature)}</ds:SignatureValue><ds:KeyInfo><ds:X509Data><ds:X509Certificate>{Convert.ToBase64String(certificate.RawData)}" +
            $"</ds:X509Certificate></ds:X509Data></ds:KeyInfo><ds:Object><xades:QualifyingProperties xmlns:xades=\"{Xades}\" Target=\"#Signature\">{properties}</xades:QualifyingProperties></ds:Object></ds:Signature>" + end);
    }

    // Podmiot z NIP albo PESEL w certyfikacie; certyfikat bez takiego numeru KSeF rozpoznaje po odcisku palca.
    public static string SubjectIdentifierType(X509Certificate2 certificate) =>
        SubjectNumber().IsMatch(certificate.SubjectName.Decode(X500DistinguishedNameFlags.UseNewLines)) ? "certificateSubject" : "certificateFingerprint";

    [GeneratedRegex(@"(PNOPL|PESEL).*?\d{11}|(TINPL|NIP|VATPL).*?\d{10}")]
    private static partial Regex SubjectNumber();

    private static string Reference(string uri, string? type, string xml, bool enveloped) =>
        $"<ds:Reference{(type is null ? "" : $" Type=\"{type}\"")} URI=\"{uri}\"><ds:Transforms>" +
        (enveloped ? $"<ds:Transform Algorithm=\"{SignedXml.XmlDsigEnvelopedSignatureTransformUrl}\"/>" : "") +
        $"<ds:Transform Algorithm=\"{SignedXml.XmlDsigExcC14NTransformUrl}\"/></ds:Transforms><ds:DigestMethod Algorithm=\"{SignedXml.XmlDsigSHA256Url}\"/>" +
        $"<ds:DigestValue>{Convert.ToBase64String(SHA256.HashData(Canonical(xml)))}</ds:DigestValue></ds:Reference>";

    private static byte[] Canonical(string xml)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        document.LoadXml(xml);
        var transform = new XmlDsigExcC14NTransform();
        transform.LoadInput(document);
        using var output = (Stream)transform.GetOutput(typeof(Stream));
        using var copy = new MemoryStream();
        output.CopyTo(copy);
        return copy.ToArray();
    }

    private static string Escape(string text) => SecurityElement.Escape(text);
}
