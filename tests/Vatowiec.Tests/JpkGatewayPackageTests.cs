using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Vatowiec.Core.Application;
using Xunit;

namespace Vatowiec.Tests;

// ADR-076: paczka dla bramki JPK MF (ZIP, części, AES/RSA, InitUpload, dane autoryzujące) i sprawdzanie podpisanego pliku
// metadanych. Certyfikaty i podpisy testowe tworzone w teście (samopodpisane), dane fikcyjne.
public sealed partial class JpkGatewayPackageTests
{
    private static readonly XNamespace M = JpkGatewayFiles.Namespace;
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 20, 0, 0, TimeSpan.Zero);
    private const string Xades = "http://uri.etsi.org/01903/v1.3.2#";

    private static readonly byte[] Document = Encoding.UTF8.GetBytes(
        "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<JPK xmlns=\"http://crd.gov.pl/wzor/2025/12/19/14090/\"><Naglowek>"
        + "<KodFormularza kodSystemowy=\"JPK_V7M (3)\" wersjaSchemy=\"1-0E\">JPK_VAT</KodFormularza><WariantFormularza>3</WariantFormularza></Naglowek>"
        + string.Concat(Enumerable.Range(1, 400).Select(i => $"<Wiersz lp=\"{i}\">Faktura {i} — zażółć gęślą jaźń {i * 37 % 101}</Wiersz>")) + "</JPK>");

    private static readonly JpkAuthorization Owner = new("1234563218", null, "Jan", "Testowy", new DateOnly(1980, 5, 17), 123456.7m);

    [GeneratedRegex(@"^[a-zA-Z0-9_\.\-]{5,55}$")]
    private static partial Regex FileNamePattern();

    internal static X509Certificate2 Certificate(string name = "CN=Klucz testowy MF")
    {
        using var rsa = RSA.Create(2048);
        var request = new CertificateRequest(name, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        return request.CreateSelfSigned(Now.AddDays(-1), Now.AddYears(1));
    }

    [Fact]
    public void Package_DecryptsBackToDocument_AndMatchesSchema()
    {
        using var mf = Certificate();
        var package = JpkPackageBuilder.Build(Document, "JPK_V7M 2026-10 (korekta).xml", mf, Owner, Now, zipPartLength: 1000);

        Assert.StartsWith("<?xml version=\"1.0\" encoding=\"utf-8\"?>", Encoding.UTF8.GetString(package.InitUpload), StringComparison.Ordinal);
        Assert.NotEqual(0xEF, package.InitUpload[0]);
        var xml = XDocument.Parse(Encoding.UTF8.GetString(package.InitUpload));
        Assert.Empty(JpkGatewayFiles.ValidateInitUpload(xml));
        Assert.Equal(JpkGatewayFiles.Namespace, xml.Root!.GetDefaultNamespace().NamespaceName);

        var document = xml.Root.Element(M + "DocumentList")!.Element(M + "Document")!;
        var form = document.Element(M + "FormCode")!;
        Assert.Equal(("JPK_VAT", "JPK_V7M (3)", "1-0E"), (form.Value, form.Attribute("systemCode")!.Value, form.Attribute("schemaVersion")!.Value));
        Assert.Equal("JPK_V7M_2026-10__korekta_.xml", document.Element(M + "FileName")!.Value);
        Assert.Equal(package.DocumentFileName, document.Element(M + "FileName")!.Value);
        Assert.Equal(Document.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), document.Element(M + "ContentLength")!.Value);
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(Document)), document.Element(M + "HashValue")!.Value);
        Assert.Equal(package.DocumentSha256Base64, document.Element(M + "HashValue")!.Value);

        var encryptedKey = xml.Root.Element(M + "EncryptionKey")!.Value;
        Assert.Equal(344, encryptedKey.Length);
        using var privateKey = mf.GetRSAPrivateKey()!;
        var key = privateKey.Decrypt(Convert.FromBase64String(encryptedKey), RSAEncryptionPadding.Pkcs1);
        Assert.Equal(32, key.Length);
        var list = document.Element(M + "FileSignatureList")!;
        var iv = Convert.FromBase64String(list.Element(M + "Encryption")!.Element(M + "AES")!.Element(M + "IV")!.Value);

        Assert.True(package.Parts.Count > 1);
        Assert.Equal(package.Parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture), list.Attribute("filesNumber")!.Value);
        var signatures = list.Elements(M + "FileSignature").ToList();
        using var aes = Aes.Create();
        aes.Key = key;
        var zip = new MemoryStream();
        foreach (var (part, signature) in package.Parts.Zip(signatures))
        {
            Assert.Matches(FileNamePattern(), part.FileName);
            Assert.Equal(part.FileName, signature.Element(M + "FileName")!.Value);
            Assert.Equal(part.OrdinalNumber.ToString(System.Globalization.CultureInfo.InvariantCulture), signature.Element(M + "OrdinalNumber")!.Value);
            Assert.Equal(part.Content.Length.ToString(System.Globalization.CultureInfo.InvariantCulture), signature.Element(M + "ContentLength")!.Value);
            Assert.Equal(Convert.ToBase64String(MD5.HashData(part.Content)), signature.Element(M + "HashValue")!.Value);
            var plain = aes.DecryptCbc(part.Content, iv, PaddingMode.PKCS7);
            Assert.True(plain.Length <= 1000);
            zip.Write(plain);
        }
        zip.Position = 0;
        using var archive = new ZipArchive(zip, ZipArchiveMode.Read);
        var entry = Assert.Single(archive.Entries);
        Assert.Equal(package.DocumentFileName, entry.FullName);
        using var content = new MemoryStream();
        using (var stream = entry.Open()) stream.CopyTo(content);
        Assert.Equal(Document, content.ToArray());

        // AuthData — za DocumentList, tym samym kluczem i wektorem; po odszyfrowaniu zgodne z SIG-2008.
        var auth = xml.Root.Elements().Last();
        Assert.Equal(M + "AuthData", auth.Name);
        Assert.Equal(M + "DocumentList", auth.ElementsBeforeSelf().Last().Name);
        var authorization = XDocument.Parse(Encoding.UTF8.GetString(aes.DecryptCbc(Convert.FromBase64String(auth.Value), iv, PaddingMode.PKCS7)));
        Assert.Empty(JpkGatewayFiles.ValidateAuthorization(authorization));
        XNamespace p = JpkGatewayFiles.AuthorizationNamespace;
        Assert.Equal("1234563218", authorization.Root!.Element(p + "NIP")!.Value);
        Assert.Equal("1980-05-17", authorization.Root.Element(p + "DataUrodzenia")!.Value);
        Assert.Equal("123456.70", authorization.Root.Element(p + "Kwota")!.Value);
    }

    [Fact]
    public void Package_WithoutAuthorization_HasNoAuthData_AndOnePart()
    {
        using var mf = Certificate();
        var package = JpkPackageBuilder.Build(Document, "jpk.xml", mf, null, Now);
        var xml = XDocument.Parse(Encoding.UTF8.GetString(package.InitUpload));
        Assert.Null(xml.Root!.Element(M + "AuthData"));
        Assert.Single(package.Parts);
        Assert.Equal("jpk.xml.zip.001.aes", package.Parts[0].FileName);
        Assert.Empty(JpkGatewayFiles.ValidateInitUpload(xml));
    }

    [Fact]
    public void Package_PersonWithPesel_UsesPeselElement()
    {
        using var mf = Certificate();
        var authorization = JpkPackageBuilder.AuthorizationXml(Owner with { Nip = null, Pesel = "80051712345", FirstName = "  Anna  ", LastName = "Nowak  Kowalska" });
        var xml = XDocument.Parse(Encoding.UTF8.GetString(authorization));
        XNamespace p = JpkGatewayFiles.AuthorizationNamespace;
        Assert.Equal("80051712345", xml.Root!.Element(p + "PESEL")!.Value);
        Assert.Null(xml.Root.Element(p + "NIP"));
        Assert.Equal("Anna", xml.Root.Element(p + "ImiePierwsze")!.Value);
        Assert.Equal("Nowak Kowalska", xml.Root.Element(p + "Nazwisko")!.Value);
    }

    [Theory]
    [InlineData("12345", null, "Jan", "Testowy", 1980, "100", "NIP musi mieć 10 cyfr")]
    [InlineData(null, null, "Jan", "Testowy", 1980, "100", "brak NIP albo PESEL")]
    [InlineData("1234563218", null, "", "Testowy", 1980, "100", "pierwsze imię")]
    [InlineData("1234563218", null, "Jan", "Testowy", 1899, "100", "1900-01-01")]
    [InlineData("1234563218", null, "Jan", "Testowy", 1980, "-1", "ujemna")]
    [InlineData("1234563218", null, "Jan", "Testowy", 1980, "100.123", "2 miejsca")]
    public void Authorization_RejectsInvalidData(string? nip, string? pesel, string first, string last, int year, string amount, string message)
    {
        var data = new JpkAuthorization(nip, pesel, first, last, new DateOnly(year, 1, 1), decimal.Parse(amount, System.Globalization.CultureInfo.InvariantCulture));
        Assert.Contains(JpkPackageBuilder.AuthorizationErrors(data), x => x.Contains(message, StringComparison.Ordinal));
        using var mf = Certificate();
        Assert.Throws<JpkPackageException>(() => JpkPackageBuilder.Build(Document, "jpk.xml", mf, data, Now));
    }

    [Theory]
    [InlineData("JPK_V7M_2026-10_Firma Łódzka sp. z o.o..xml", "JPK_V7M_2026-10_Firma_Lodzka_sp._z_o.o.xml")]
    [InlineData("", "JPK.xml")]
    [InlineData("ąę", "ae.xml")]
    public void SafeFileName_FitsGatewayPattern(string name, string expected)
    {
        var safe = JpkPackageBuilder.SafeFileName(name);
        Assert.Equal(expected, safe);
        Assert.Matches(FileNamePattern(), safe + ".zip.001.aes");
    }

    [Fact]
    public void SafeFileName_LongName_PartNameStillFits()
    {
        var safe = JpkPackageBuilder.SafeFileName(new string('x', 120) + ".xml");
        Assert.Matches(FileNamePattern(), safe);
        Assert.Matches(FileNamePattern(), safe + ".zip.999.aes");
    }

    [Fact]
    public void Package_DocumentWithoutFormCode_IsRejected()
    {
        using var mf = Certificate();
        Assert.Throws<JpkPackageException>(() => JpkPackageBuilder.Build("<JPK><Naglowek/></JPK>"u8.ToArray(), "jpk.xml", mf, null, Now));
        Assert.Throws<JpkPackageException>(() => JpkPackageBuilder.Build("nie xml"u8.ToArray(), "jpk.xml", mf, null, Now));
    }

    [Theory]
    [InlineData(JpkGatewayFiles.Production)]
    [InlineData(JpkGatewayFiles.Test)]
    public void MfCertificates_AreEmbedded_AndExpireAfterTwoYears(string environment)
    {
        using var certificate = JpkGatewayFiles.Certificate(environment, Now);
        Assert.Contains("jpk@mf.gov.pl", certificate.Subject, StringComparison.OrdinalIgnoreCase);
        using var rsa = certificate.GetRSAPublicKey()!;
        Assert.Equal(2048, rsa.KeySize);
        var package = JpkPackageBuilder.Build(Document, "jpk.xml", certificate, Owner, Now);
        Assert.Empty(JpkGatewayFiles.ValidateInitUpload(XDocument.Parse(Encoding.UTF8.GetString(package.InitUpload))));
        Assert.Throws<JpkPackageException>(() => JpkGatewayFiles.Certificate(environment, new DateTimeOffset(2027, 7, 8, 0, 0, 0, TimeSpan.Zero)));
    }

    // Przykład MF „initupload-jpk_v7m-3.xml” (podatki.gov.pl, JPK_VAT z deklaracją → Pliki do pobrania) — zgodny z wbudowanym schematem.
    [Fact]
    public void MfExample_MatchesEmbeddedSchema()
    {
        const string example = """
            <?xml version="1.0" encoding="utf-8"?>
            <InitUpload xmlns:xsi="http://www.w3.org/2001/XMLSchema-instance" xmlns:xsd="http://www.w3.org/2001/XMLSchema" xmlns="http://e-dokumenty.mf.gov.pl">
              <DocumentType>JPK</DocumentType>
              <Version>01.02.01.20160617</Version>
              <EncryptionKey algorithm="RSA" mode="ECB" padding="PKCS#1" encoding="Base64">kAVjgd9CBSCB+yixbg39oVR9UguVOi7PUY7IpVdrh3w9onofKXgaGkNgBkzFwghwdN4sR5AYZoU2EoLnCa8/9xa5Yi690G+MzoRFfiBIzFsRJmXDbq7/1FKH3nCITYlkuHeOp+wEhdWj+gXlmMGS+ZMrOyCFYTbxxsCLw4mN0G4DyX1itmaG/XUG9ql/1iydh0wv5U1cZJ2zu0j6T0YWbqC+UPOZlx9HRc55tqkuXOI6E1pdZSulbO46W/d/aHMeGXckJL0ykKqhVhqztN+dHpEfQdka25QMvlH8BW/915ZzMpLi9pErA/3zOAXxUQfbjfMbSutYkKzQIpJdTyJflw==</EncryptionKey>
              <DocumentList>
                <Document>
                  <FormCode systemCode="JPK_V7M (3)" schemaVersion="1-0E">JPK_VAT</FormCode>
                  <FileName>jpk.xml</FileName>
                  <ContentLength>4828</ContentLength>
                  <HashValue algorithm="SHA-256" encoding="Base64">WDaPXCvyLv5aH3LlwNqQjiG1EMlmam9TiJ2Mgn35hUc=</HashValue>
                  <FileSignatureList filesNumber="1">
                    <Packaging>
                      <SplitZip type="split" mode="zip" />
                    </Packaging>
                    <Encryption>
                      <AES size="256" block="16" mode="CBC" padding="PKCS#7">
                        <IV bytes="16" encoding="Base64">rPJmy+Q7Ec3m3wMFvQsqsw==</IV>
                      </AES>
                    </Encryption>
                    <FileSignature>
                      <OrdinalNumber>1</OrdinalNumber>
                      <FileName>jpk1.zip</FileName>
                      <ContentLength>1664</ContentLength>
                      <HashValue algorithm="MD5" encoding="Base64">IvkVYdwr5zLXt6bNzf9AXw==</HashValue>
                    </FileSignature>
                  </FileSignatureList>
                </Document>
              </DocumentList>
            </InitUpload>
            """;
        Assert.Empty(JpkGatewayFiles.ValidateInitUpload(XDocument.Parse(example)));
        var broken = XDocument.Parse(example);
        broken.Root!.Element(M + "Version")!.Value = "01.03.01.20231001";
        Assert.NotEmpty(JpkGatewayFiles.ValidateInitUpload(broken));
    }

    // --- podpisany plik metadanych ---

    private sealed class XadesSignedXml(XmlDocument document) : SignedXml(document)
    {
        public XmlElement? Properties { get; set; }

        public override XmlElement? GetIdElement(XmlDocument? document, string idValue) =>
            base.GetIdElement(document, idValue) ?? (Properties?.GetAttribute("Id") == idValue ? Properties : null);
    }

    private static byte[] Prepared()
    {
        using var mf = Certificate();
        return JpkPackageBuilder.Build(Document, "jpk.xml", mf, null, Now).InitUpload;
    }

    private static XmlDocument Load(byte[] bytes)
    {
        var document = new XmlDocument { PreserveWhitespace = true };
        using var stream = new MemoryStream(bytes);
        document.Load(stream);
        return document;
    }

    private static byte[] Save(XmlDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
            document.Save(writer);
        return stream.ToArray();
    }

    private static XadesSignedXml Signed(XmlDocument context, X509Certificate2 signer, bool properties)
    {
        var xml = new XadesSignedXml(context) { SigningKey = signer.GetRSAPrivateKey() };
        xml.Signature.Id = "sig";
        xml.SignedInfo!.SignatureMethod = SignedXml.XmlDsigRSASHA256Url;
        xml.KeyInfo = new KeyInfo();
        xml.KeyInfo.AddClause(new KeyInfoX509Data(signer));
        if (!properties) return xml;
        var owner = new XmlDocument();
        var qualifying = owner.CreateElement("xades", "QualifyingProperties", Xades);
        qualifying.SetAttribute("Target", "#sig");
        var signedProperties = owner.CreateElement("xades", "SignedProperties", Xades);
        signedProperties.SetAttribute("Id", "sp");
        var signatureProperties = owner.CreateElement("xades", "SignedSignatureProperties", Xades);
        var time = owner.CreateElement("xades", "SigningTime", Xades);
        time.InnerText = "2026-12-11T20:30:00Z";
        signatureProperties.AppendChild(time);
        signedProperties.AppendChild(signatureProperties);
        qualifying.AppendChild(signedProperties);
        var holder = owner.CreateElement("holder");
        holder.AppendChild(qualifying);
        xml.Properties = signedProperties;
        xml.AddObject(new DataObject { Data = holder.ChildNodes });
        var reference = new Reference("#sp") { Type = "http://uri.etsi.org/01903#SignedProperties", DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(new XmlDsigExcC14NTransform());
        xml.AddReference(reference);
        return xml;
    }

    internal static byte[] SignEnveloped(byte[] prepared, X509Certificate2 signer, bool properties = true)
    {
        var document = Load(prepared);
        var xml = Signed(document, signer, properties);
        var whole = new Reference("") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        whole.AddTransform(new XmlDsigEnvelopedSignatureTransform());
        xml.AddReference(whole);
        xml.ComputeSignature();
        document.DocumentElement!.AppendChild(document.ImportNode(xml.GetXml(), true));
        return Save(document);
    }

    private static byte[] SignEnveloping(byte[] prepared, X509Certificate2 signer, bool base64)
    {
        var xml = Signed(new XmlDocument(), signer, true);
        var source = Load(prepared);
        var holder = source.CreateElement("holder");
        if (base64) holder.AppendChild(source.CreateTextNode(Convert.ToBase64String(prepared)));
        else holder.AppendChild(source.DocumentElement!.CloneNode(true));
        xml.AddObject(new DataObject { Id = "doc", Data = holder.ChildNodes });
        var reference = new Reference("#doc") { DigestMethod = SignedXml.XmlDsigSHA256Url };
        reference.AddTransform(base64 ? new XmlDsigBase64Transform() : new XmlDsigExcC14NTransform());
        xml.AddReference(reference);
        xml.ComputeSignature();
        var result = new XmlDocument { PreserveWhitespace = true };
        result.AppendChild(result.CreateXmlDeclaration("1.0", "UTF-8", null));
        result.AppendChild(result.ImportNode(xml.GetXml(), true));
        return Save(result);
    }

    [Fact]
    public void Signed_Enveloped_IsAccepted_WithSigner()
    {
        var prepared = Prepared();
        using var signer = Certificate("CN=Jan Testowy");
        var check = JpkSignedMetadata.Check(SignEnveloped(prepared, signer), prepared);
        Assert.True(check.Ok, check.Error);
        Assert.Equal(JpkSignedMetadata.Enveloped, check.Form);
        Assert.True(check.Verified);
        Assert.Equal("Jan Testowy", check.Signer);
        Assert.Equal(new DateTimeOffset(2026, 12, 11, 20, 30, 0, TimeSpan.Zero), check.SigningTime);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Signed_Enveloping_IsAccepted(bool base64)
    {
        var prepared = Prepared();
        using var signer = Certificate("CN=Jan Testowy");
        var check = JpkSignedMetadata.Check(SignEnveloping(prepared, signer, base64), prepared);
        Assert.True(check.Ok, check.Error);
        Assert.Equal(JpkSignedMetadata.Enveloping, check.Form);
        Assert.True(check.Verified);
    }

    [Fact]
    public void Signed_OtherPreparedFile_IsRejected()
    {
        using var signer = Certificate();
        var check = JpkSignedMetadata.Check(SignEnveloped(Prepared(), signer), Prepared());
        Assert.False(check.Ok);
        Assert.Contains("nie jest plikiem metadanych przygotowanym", check.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Signed_ChangedAfterSigning_IsRejected()
    {
        var prepared = Prepared();
        using var signer = Certificate();
        var signed = Encoding.UTF8.GetString(SignEnveloped(prepared, signer)).Replace("2026-12-11T20:30:00Z", "2026-12-11T21:30:00Z", StringComparison.Ordinal);
        var check = JpkSignedMetadata.Check(Encoding.UTF8.GetBytes(signed), prepared);
        Assert.False(check.Ok);
        Assert.Contains("kodem 130", check.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Signed_WithoutSignedProperties_IsNotXadesBes()
    {
        var prepared = Prepared();
        using var signer = Certificate();
        var check = JpkSignedMetadata.Check(SignEnveloped(prepared, signer, properties: false), prepared);
        Assert.False(check.Ok);
        Assert.Contains("XAdES-BES", check.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Unsigned_NotXml_OtherEncoding_AreRejected()
    {
        var prepared = Prepared();
        Assert.Contains("nie jest podpisany", JpkSignedMetadata.Check(prepared, prepared).Error, StringComparison.Ordinal);
        Assert.Contains("nie jest poprawnym plikiem XML", JpkSignedMetadata.Check("abc"u8.ToArray(), prepared).Error, StringComparison.Ordinal);
        var windows = Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(prepared).Replace("encoding=\"utf-8\"", "encoding=\"windows-1250\"", StringComparison.Ordinal));
        Assert.Contains("tylko UTF-8", JpkSignedMetadata.Check(windows, prepared).Error, StringComparison.Ordinal);
        Assert.Contains("przekracza 100 KB", JpkSignedMetadata.Check(new byte[JpkGatewayFiles.MaxInitUploadLength + 1], prepared).Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Signed_WithAuthData_IsRejected()
    {
        using var mf = Certificate();
        var prepared = JpkPackageBuilder.Build(Document, "jpk.xml", mf, Owner, Now).InitUpload;
        using var signer = Certificate();
        var check = JpkSignedMetadata.Check(SignEnveloped(prepared, signer), prepared);
        Assert.False(check.Ok);
        Assert.Contains("dane autoryzujące", check.Error, StringComparison.Ordinal);
    }

    // --- przykład MF „JPK_VAT TEST 0001” (MfSamples/JpkGateway/README.md) ---

    private static byte[] Sample(string name)
    {
        using var stream = typeof(JpkGatewayPackageTests).Assembly.GetManifestResourceStream("Vatowiec.Tests.MfSamples.JpkGateway." + name)!;
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    [Theory]
    [InlineData("enveloped.xades", JpkSignedMetadata.Enveloped, "2017-01-30T12:36:03Z")]
    [InlineData("enveloping.xades", JpkSignedMetadata.Enveloping, "2017-01-30T12:32:53Z")]
    public void MfSignedSample_IsAccepted(string file, string form, string signedAt)
    {
        var check = JpkSignedMetadata.Check(Sample(file), Sample("InitUpload.xml"));
        Assert.True(check.Ok, check.Error);
        Assert.Equal(form, check.Form);
        Assert.True(check.Verified);
        Assert.Equal("jpk.mf.gov.pl", check.Signer);
        Assert.Equal(DateTimeOffset.Parse(signedAt, System.Globalization.CultureInfo.InvariantCulture), check.SigningTime);
    }

    [Fact]
    public void MfSignedSample_ChangedByte_IsRejected()
    {
        var signed = Encoding.UTF8.GetString(Sample("enveloped.xades")).Replace("<ContentLength>1204</ContentLength>", "<ContentLength>1205</ContentLength>", StringComparison.Ordinal);
        var prepared = Encoding.UTF8.GetString(Sample("InitUpload.xml")).Replace("<ContentLength>1204</ContentLength>", "<ContentLength>1205</ContentLength>", StringComparison.Ordinal);
        var check = JpkSignedMetadata.Check(Encoding.UTF8.GetBytes(signed), Encoding.UTF8.GetBytes(prepared));
        Assert.False(check.Ok);
        Assert.Contains("kodem 130", check.Error, StringComparison.Ordinal);
    }

    // Sposób szyfrowania i skróty jak w przykładzie MF: część = ZIP zaszyfrowany AES-256-CBC kluczem i wektorem z InitUpload.
    [Fact]
    public void MfSample_PartIsZipEncryptedWithKeyAndVector()
    {
        using var aes = Aes.Create();
        aes.Key = Sample("JPK-VAT-TEST-0001.key");
        var iv = Sample("JPK-VAT-TEST-0002.vec");
        var part = Sample("JPK-VAT-TEST-0001.xml.zip.aes");
        Assert.Equal(Sample("JPK-VAT-TEST-0001.xml.zip"), aes.DecryptCbc(part, iv, PaddingMode.PKCS7));
        var initUpload = XDocument.Parse(Encoding.UTF8.GetString(Sample("InitUpload.xml")));
        var document = initUpload.Root!.Element(M + "DocumentList")!.Element(M + "Document")!;
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(Sample("JPK-VAT-TEST-0001.xml"))), document.Element(M + "HashValue")!.Value);
        Assert.Equal(Convert.ToBase64String(MD5.HashData(part)), document.Descendants(M + "FileSignature").Single().Element(M + "HashValue")!.Value);
        Assert.Equal(Convert.ToBase64String(iv), document.Descendants(M + "IV").Single().Value);
        Assert.Equal(("JPK_VAT", "JPK_VAT (2)", "1-0"), JpkPackageBuilder.FormCode(Sample("JPK-VAT-TEST-0001.xml")));
    }
}
