using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Vatowiec.Core.Application;

// ADR-076: przygotowanie paczki dla bramki JPK MF według „Specyfikacji interfejsów usług JPK” 5.8.0 (rozdz. 1.2–1.3, 2.2.1):
// plik JPK → ZIP (DEFLATE, jeden plik) → części do 60 MB → każda część AES-256-CBC/PKCS#7 tym samym kluczem i wektorem →
// klucz RSA (PKCS#1) certyfikatem MF → plik metadanych InitUpload. Dane autoryzujące (SIG-2008) — tym samym kluczem i wektorem.
// Klucz AES istnieje tylko w pamięci na czas budowy paczki; nigdzie go nie zapisujemy.
public sealed record JpkAuthorization(string? Nip, string? Pesel, string FirstName, string LastName, DateOnly BirthDate, decimal Amount);

public sealed record JpkPackagePart(int OrdinalNumber, string FileName, byte[] Content, string Md5Base64);

public sealed record JpkPackage(byte[] InitUpload, string DocumentFileName, string DocumentSha256Base64, IReadOnlyList<JpkPackagePart> Parts);

public sealed class JpkPackageException(string message) : Exception(message);

public static class JpkGatewayFiles
{
    public const string Namespace = "http://e-dokumenty.mf.gov.pl";
    public const string AuthorizationNamespace = "http://e-deklaracje.mf.gov.pl/Repozytorium/Definicje/Podpis/";
    public const string Version = "01.02.01.20160617";
    public const string Production = "Production", Test = "Test";

    // Maksymalna długość części wysyłanej do Azure Storage (ContentLength ≤ 62914560 B). Szyfr dopisuje 1–16 B dopełnienia,
    // więc część ZIP przed szyfrowaniem ma najwyżej 62914544 B — po zaszyfrowaniu nie przekroczy limitu.
    public const int MaxPartLength = 62914560;
    public const int MaxZipPartLength = MaxPartLength - 16;

    // Limit żądania InitUploadSigned (100 KB).
    public const int MaxInitUploadLength = 100 * 1024;

    private static readonly Lazy<XmlSchemaSet> InitUploadSchema = new(() => Load(Namespace, "initupload.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<XmlSchemaSet> AuthorizationSchema = new(() => Load(AuthorizationNamespace, "SIG-2008_v2-0.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);

    // Certyfikat klucza publicznego MF dla środowiska bramki (Schemas/JPKGW/README.md). Po terminie ważności — odmowa.
    public static X509Certificate2 Certificate(string environment, DateTimeOffset now)
    {
        var file = environment switch
        {
            Production => "PRODUKCJA-3802d1e094e5d51c35e745f9a559eb5d.cer",
            Test => "TEST-23090b332d381c2e5d84ea33e8fce7e7.cer",
            _ => throw new ArgumentException("Nieznane środowisko bramki JPK (dozwolone: Production, Test).", nameof(environment))
        };
        using var stream = Open(file);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        var certificate = X509CertificateLoader.LoadCertificate(memory.ToArray());
        if (now.UtcDateTime > certificate.NotAfter.ToUniversalTime() || now.UtcDateTime < certificate.NotBefore.ToUniversalTime())
        {
            certificate.Dispose();
            throw new JpkPackageException($"Certyfikat klucza publicznego MF ({(environment == Test ? "TEST" : "PRODUKCJA")}) jest nieważny w dniu "
                + $"{now:yyyy-MM-dd} — potrzebna aktualizacja programu o nowy certyfikat z podatki.gov.pl.");
        }
        return certificate;
    }

    // Plik metadanych bez AuthData (opublikowany initupload.xsd nie zna tego elementu — README).
    public static IReadOnlyList<string> ValidateInitUpload(XDocument document)
    {
        var copy = new XDocument(document);
        copy.Root?.Elements(XName.Get("AuthData", Namespace)).Remove();
        return Validate(copy, InitUploadSchema.Value, "InitUpload");
    }

    public static IReadOnlyList<string> ValidateAuthorization(XDocument document) => Validate(document, AuthorizationSchema.Value, "danych autoryzujących");

    private static IReadOnlyList<string> Validate(XDocument document, XmlSchemaSet schema, string what)
    {
        var errors = new List<string>();
        document.Validate(schema, (_, e) =>
        {
            if (errors.Count < 5) errors.Add($"Niezgodność ze schematem {what}: {e.Message}");
        });
        return errors;
    }

    private static XmlSchemaSet Load(string targetNamespace, string file)
    {
        var set = new XmlSchemaSet { XmlResolver = null };
        using var stream = Open(file);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        set.Add(targetNamespace, reader);
        set.Compile();
        return set;
    }

    private static Stream Open(string file) =>
        typeof(JpkGatewayFiles).Assembly.GetManifestResourceStream("Vatowiec.Schemas.JPKGW." + file)
        ?? throw new InvalidOperationException($"Brak wbudowanego pliku bramki JPK: {file}.");
}

public static class JpkPackageBuilder
{
    private static readonly XNamespace M = JpkGatewayFiles.Namespace;
    private static readonly XNamespace P = JpkGatewayFiles.AuthorizationNamespace;
    private static readonly UTF8Encoding Utf8 = new(false);

    public static JpkPackage Build(byte[] document, string fileName, X509Certificate2 certificate, JpkAuthorization? authorization, DateTimeOffset now,
        int zipPartLength = JpkGatewayFiles.MaxZipPartLength, string documentType = "JPK")
    {
        ArgumentNullException.ThrowIfNull(document);
        if (zipPartLength is <= 0 or > JpkGatewayFiles.MaxZipPartLength) throw new ArgumentOutOfRangeException(nameof(zipPartLength));
        var form = FormCode(document);
        var authorizationXml = authorization is null ? null : AuthorizationXml(authorization);
        var name = SafeFileName(fileName);

        var key = RandomNumberGenerator.GetBytes(32);
        var iv = RandomNumberGenerator.GetBytes(16);
        try
        {
            using var aes = Aes.Create();
            aes.Key = key;
            var zip = Zip(document, name, now);
            var parts = new List<JpkPackagePart>();
            for (int offset = 0, number = 1; offset < zip.Length; offset += zipPartLength, number++)
            {
                var encrypted = aes.EncryptCbc(zip.AsSpan(offset, Math.Min(zipPartLength, zip.Length - offset)), iv, PaddingMode.PKCS7);
                parts.Add(new(number, $"{name}.zip.{number:000}.aes", encrypted, Convert.ToBase64String(MD5.HashData(encrypted))));
            }
            using var rsa = certificate.GetRSAPublicKey() ?? throw new JpkPackageException("Certyfikat MF nie zawiera klucza RSA.");
            var encryptedKey = Convert.ToBase64String(rsa.Encrypt(key, RSAEncryptionPadding.Pkcs1));
            var documentHash = Convert.ToBase64String(SHA256.HashData(document));
            var authData = authorizationXml is null ? null
                : Convert.ToBase64String(aes.EncryptCbc(authorizationXml, iv, PaddingMode.PKCS7));

            var initUpload = new XDocument(new XDeclaration("1.0", "utf-8", null),
                new XElement(M + "InitUpload", new XAttribute("xmlns", JpkGatewayFiles.Namespace),
                    new XElement(M + "DocumentType", documentType),
                    new XElement(M + "Version", JpkGatewayFiles.Version),
                    new XElement(M + "EncryptionKey", new XAttribute("algorithm", "RSA"), new XAttribute("mode", "ECB"), new XAttribute("padding", "PKCS#1"),
                        new XAttribute("encoding", "Base64"), encryptedKey),
                    new XElement(M + "DocumentList",
                        new XElement(M + "Document",
                            new XElement(M + "FormCode", new XAttribute("systemCode", form.SystemCode), new XAttribute("schemaVersion", form.SchemaVersion), form.Code),
                            new XElement(M + "FileName", name),
                            new XElement(M + "ContentLength", document.LongLength),
                            new XElement(M + "HashValue", new XAttribute("algorithm", "SHA-256"), new XAttribute("encoding", "Base64"), documentHash),
                            new XElement(M + "FileSignatureList", new XAttribute("filesNumber", parts.Count),
                                new XElement(M + "Packaging", new XElement(M + "SplitZip", new XAttribute("type", "split"), new XAttribute("mode", "zip"))),
                                new XElement(M + "Encryption",
                                    new XElement(M + "AES", new XAttribute("size", 256), new XAttribute("block", 16), new XAttribute("mode", "CBC"), new XAttribute("padding", "PKCS#7"),
                                        new XElement(M + "IV", new XAttribute("bytes", 16), new XAttribute("encoding", "Base64"), Convert.ToBase64String(iv)))),
                                parts.Select(p => new XElement(M + "FileSignature",
                                    new XElement(M + "OrdinalNumber", p.OrdinalNumber),
                                    new XElement(M + "FileName", p.FileName),
                                    new XElement(M + "ContentLength", p.Content.Length),
                                    new XElement(M + "HashValue", new XAttribute("algorithm", "MD5"), new XAttribute("encoding", "Base64"), p.Md5Base64)))))),
                    authData is null ? null : new XElement(M + "AuthData", authData)));

            var errors = JpkGatewayFiles.ValidateInitUpload(initUpload);
            if (errors.Count > 0) throw new JpkPackageException(string.Join(Environment.NewLine, errors));
            var bytes = Serialize(initUpload);
            if (bytes.Length > JpkGatewayFiles.MaxInitUploadLength) throw new JpkPackageException("Plik metadanych przekracza 100 KB (limit bramki).");
            return new(bytes, name, documentHash, parts);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(key);
        }
    }

    // Nazwa pliku w InitUpload: [a-zA-Z0-9_.-]{5,55}; z dopiskiem części „.zip.001.aes” musi zmieścić się w 55 znakach.
    public static string SafeFileName(string? fileName)
    {
        var stem = System.IO.Path.GetFileNameWithoutExtension(fileName ?? "");
        var text = new StringBuilder();
        foreach (var c in stem.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            var ascii = c switch { 'ł' => 'l', 'Ł' => 'L', _ => c };
            text.Append(char.IsAsciiLetterOrDigit(ascii) || ascii is '_' or '-' or '.' ? ascii : '_');
        }
        var safe = text.ToString().Trim('.');
        if (safe.Length > 39) safe = safe[..39];
        if (safe.Length < 1) safe = "JPK";
        return safe + ".xml";
    }

    public static byte[] Serialize(XDocument document)
    {
        using var stream = new MemoryStream();
        using (var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = Utf8, Indent = true }))
            document.Save(writer);
        return stream.ToArray();
    }

    // KodFormularza z nagłówka pliku JPK (atrybuty kodSystemowy i wersjaSchemy — FormCode w InitUpload).
    public static (string Code, string SystemCode, string SchemaVersion) FormCode(byte[] document)
    {
        XDocument xml;
        try
        {
            using var stream = new MemoryStream(document);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
            xml = XDocument.Load(reader);
        }
        catch (XmlException) { throw new JpkPackageException("Plik JPK nie jest poprawnym plikiem XML."); }
        var code = xml.Root?.Elements().FirstOrDefault(x => x.Name.LocalName == "Naglowek")?.Elements().FirstOrDefault(x => x.Name.LocalName == "KodFormularza");
        if (code?.Attribute("kodSystemowy")?.Value is not { Length: > 0 } system || code.Attribute("wersjaSchemy")?.Value is not { Length: > 0 } version
            || code.Value.Trim() is not { Length: > 0 } value)
            throw new JpkPackageException("W pliku JPK brak elementu KodFormularza z atrybutami kodSystemowy i wersjaSchemy.");
        return (value, system, version);
    }

    // Dane autoryzujące (SIG-2008_v2-0.xsd): NIP albo PESEL, pierwsze imię, nazwisko, data urodzenia, kwota przychodu.
    public static byte[] AuthorizationXml(JpkAuthorization a)
    {
        var errors = AuthorizationErrors(a);
        if (errors.Count > 0) throw new JpkPackageException(string.Join(Environment.NewLine, errors));
        var xml = new XDocument(new XDeclaration("1.0", "utf-8", null),
            new XElement(P + "DaneAutoryzujace", new XAttribute(XNamespace.Xmlns + "podp", P.NamespaceName),
                string.IsNullOrWhiteSpace(a.Nip) ? new XElement(P + "PESEL", a.Pesel!.Trim()) : new XElement(P + "NIP", a.Nip.Trim()),
                new XElement(P + "ImiePierwsze", Collapse(a.FirstName)),
                new XElement(P + "Nazwisko", Collapse(a.LastName)),
                new XElement(P + "DataUrodzenia", a.BirthDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                new XElement(P + "Kwota", a.Amount.ToString("0.00", CultureInfo.InvariantCulture))));
        var schema = JpkGatewayFiles.ValidateAuthorization(xml);
        if (schema.Count > 0) throw new JpkPackageException(string.Join(Environment.NewLine, schema));
        return Serialize(xml);
    }

    public static IReadOnlyList<string> AuthorizationErrors(JpkAuthorization a)
    {
        var errors = new List<string>();
        var nip = a.Nip?.Trim();
        var pesel = a.Pesel?.Trim();
        if (string.IsNullOrEmpty(nip) && string.IsNullOrEmpty(pesel)) errors.Add("Dane autoryzujące: brak NIP albo PESEL.");
        else if (!string.IsNullOrEmpty(nip) && (nip.Length != 10 || !nip.All(char.IsAsciiDigit))) errors.Add("Dane autoryzujące: NIP musi mieć 10 cyfr.");
        else if (string.IsNullOrEmpty(nip) && (pesel!.Length != 11 || !pesel.All(char.IsAsciiDigit))) errors.Add("Dane autoryzujące: PESEL musi mieć 11 cyfr.");
        if (Collapse(a.FirstName).Length is < 1 or > 30) errors.Add("Dane autoryzujące: pierwsze imię jest wymagane (najwyżej 30 znaków).");
        if (Collapse(a.LastName).Length is < 1 or > 81) errors.Add("Dane autoryzujące: nazwisko jest wymagane (najwyżej 81 znaków).");
        if (a.BirthDate < new DateOnly(1900, 1, 1)) errors.Add("Dane autoryzujące: data urodzenia nie może być wcześniejsza niż 1900-01-01.");
        if (a.Amount < 0) errors.Add("Dane autoryzujące: kwota przychodu nie może być ujemna.");
        else if (decimal.Round(a.Amount, 2) != a.Amount) errors.Add("Dane autoryzujące: kwota przychodu ma najwyżej 2 miejsca po przecinku.");
        else if (a.Amount >= 100_000_000_000_000m) errors.Add("Dane autoryzujące: kwota przychodu jest za duża (najwyżej 16 cyfr).");
        return errors;
    }

    private static string Collapse(string? text) => string.Join(' ', (text ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));

    private static byte[] Zip(byte[] document, string name, DateTimeOffset now)
    {
        using var stream = new MemoryStream();
        using (var archive = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true))
        {
            var entry = archive.CreateEntry(name, CompressionLevel.Optimal);
            entry.LastWriteTime = now;
            using var content = entry.Open();
            content.Write(document);
        }
        return stream.ToArray();
    }
}
