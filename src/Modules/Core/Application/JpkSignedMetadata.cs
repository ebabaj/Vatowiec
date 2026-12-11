using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Cryptography.Xml;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// ADR-076 §4.2: plik metadanych InitUpload podpisany poza programem (profil zaufany na gov.pl albo podpis kwalifikowany
// w programie dostawcy). Specyfikacja 5.8.0 rozdz. 1.3.1: XAdES-BES (także BES-T), enveloped albo enveloping (także
// z transformacją base64), RSA-SHA256, w ds:SignedInfo referencja do SignedProperties i do całego dokumentu.
// Program sprawdza: czy podpisany jest dokładnie przygotowany plik, czy podpis ma wymagane referencje i czy zgadza się
// z treścią. Ważności certyfikatu i listy zaufanych dostawców nie sprawdzamy — robi to MF przy InitUploadSigned.
public sealed record JpkSignatureCheck(string? Error, string? Form, bool Verified, string? Signer, string? Issuer, string? SerialNumber,
    DateTimeOffset? CertificateValidTo, DateTimeOffset? SigningTime)
{
    public bool Ok => Error is null;
}

public static class JpkSignedMetadata
{
    public const string Enveloped = "Enveloped", Enveloping = "Enveloping";
    private const string Ds = SignedXml.XmlDsigNamespaceUrl;
    private static readonly XNamespace M = JpkGatewayFiles.Namespace;

    public static JpkSignatureCheck Check(byte[] signed, byte[] prepared)
    {
        if (signed.Length == 0) return Fail("Wskazany plik jest pusty.");
        if (signed.Length > JpkGatewayFiles.MaxInitUploadLength) return Fail("Podpisany plik metadanych przekracza 100 KB (limit bramki MF).");
        if (Declaration(signed) is { } encoding && !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            return Fail($"Podpisany plik ma kodowanie „{encoding}” — bramka MF przyjmuje tylko UTF-8.");

        XmlDocument document;
        try { document = LoadXml(signed); }
        catch (XmlException) { return Fail("Wskazany plik nie jest poprawnym plikiem XML."); }

        var signatures = document.GetElementsByTagName("Signature", Ds).Cast<XmlElement>().ToList();
        if (signatures.Count == 0) return Fail("Wskazany plik nie jest podpisany (brak elementu ds:Signature).");
        if (signatures.Count > 1) return Fail("Plik ma więcej niż jeden podpis — bramka MF nie przyjmuje wielokrotnego podpisu.");
        var signature = signatures[0];

        var root = document.DocumentElement!;
        string form;
        XElement? initUpload;
        if (root.LocalName == "InitUpload" && root.NamespaceURI == JpkGatewayFiles.Namespace)
        {
            form = Enveloped;
            initUpload = XElement.Parse(root.OuterXml, LoadOptions.None);
        }
        else if (root == signature)
        {
            form = Enveloping;
            initUpload = EnvelopingContent(signature);
            if (initUpload is null)
                return Fail("Podpis nie zawiera pliku metadanych (podpis zewnętrzny, „detached”) — bramka MF przyjmuje tylko podpis wewnątrz pliku.");
        }
        else return Fail("Wskazany plik nie jest podpisanym plikiem metadanych InitUpload.");

        if (initUpload.Element(M + "AuthData") is not null)
            return Fail("Podpisany plik zawiera dane autoryzujące — bramka MF nie przyjmuje podpisu razem z danymi autoryzującymi.");
        XElement expected;
        try { expected = XElement.Parse(Encoding.UTF8.GetString(prepared).TrimStart('﻿'), LoadOptions.None); }
        catch (XmlException) { return Fail("Przygotowany plik metadanych jest nieczytelny."); }
        if (!XNode.DeepEquals(Normalize(initUpload), Normalize(expected)))
            return Fail("Podpisany plik nie jest plikiem metadanych przygotowanym dla tej wysyłki (inna treść). Podpisz plik zapisany przez VATowca "
                + "dla tej wysyłki — każde przygotowanie wysyłki tworzy nowy plik.");

        var references = signature.GetElementsByTagName("Reference", Ds).Cast<XmlElement>()
            .Where(x => x.ParentNode is XmlElement { LocalName: "SignedInfo" }).ToList();
        var properties = references.Where(x => IsSignedPropertiesReference(document, x)).ToList();
        if (properties.Count == 0 || references.Count < 2)
            return Fail("Podpis nie jest podpisem XAdES-BES: w ds:SignedInfo brak referencji do SignedProperties albo do dokumentu.");

        using var certificate = Certificate(signature);
        var signingTime = document.GetElementsByTagName("SigningTime", "*").Cast<XmlElement>().FirstOrDefault()?.InnerText is { } time
            && DateTimeOffset.TryParse(time, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at) ? at : (DateTimeOffset?)null;

        // Bez certyfikatu w ds:KeyInfo nie ma czym sprawdzić podpisu — nie odrzucamy, sprawdzi go bramka MF.
        var verified = false;
        if (certificate is not null)
        {
            try
            {
                var xml = new SignedXml(document);
                xml.SafeCanonicalizationMethods.Add(SignedXml.XmlDsigBase64TransformUrl);
                xml.SafeCanonicalizationMethods.Add(SignedXml.XmlDsigXPathTransformUrl);
                InheritXPathNamespaces(signature);
                xml.LoadXml(signature);
                if (!xml.CheckSignature(certificate, verifySignatureOnly: true))
                    return Fail("Podpis nie zgadza się z treścią pliku — plik zmieniono po podpisaniu albo podpis jest uszkodzony (MF odrzuci go kodem 130).");
                verified = true;
            }
            catch (Exception error) when (error is CryptographicException or NotSupportedException or XmlException or InvalidOperationException
                or System.Xml.XPath.XPathException or ArgumentException)
            {
                // Algorytm albo transformacja nieobsługiwane przez .NET (np. ECDSA) — nie odrzucamy; podpis sprawdzi bramka MF.
            }
        }

        return new(null, form, verified, certificate?.GetNameInfo(X509NameType.SimpleName, false), certificate?.GetNameInfo(X509NameType.SimpleName, true),
            certificate?.SerialNumber, certificate is null ? null : new DateTimeOffset(certificate.NotAfter.ToUniversalTime()), signingTime);
    }

    private static JpkSignatureCheck Fail(string error) => new(error, null, false, null, null, null, null, null);

    // Deklarowane kodowanie z prologu XML (bez deklaracji — null).
    private static string? Declaration(byte[] bytes)
    {
        var head = Encoding.UTF8.GetString(bytes, 0, Math.Min(bytes.Length, 200)).TrimStart('﻿');
        if (!head.StartsWith("<?xml", StringComparison.Ordinal)) return null;
        var end = head.IndexOf("?>", StringComparison.Ordinal);
        var prolog = end < 0 ? head : head[..end];
        var at = prolog.IndexOf("encoding", StringComparison.Ordinal);
        if (at < 0) return null;
        var rest = prolog[(at + 8)..].TrimStart().TrimStart('=').TrimStart();
        if (rest.Length == 0 || rest[0] is not ('"' or '\'')) return null;
        var close = rest.IndexOf(rest[0], 1);
        return close < 0 ? null : rest[1..close];
    }

    private static XmlDocument LoadXml(byte[] bytes)
    {
        var document = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
        using var stream = new MemoryStream(bytes);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        document.Load(reader);
        return document;
    }

    // Podpis „enveloping”: InitUpload jako element w ds:Object albo jako tekst Base64 (transformacja xmldsig#base64).
    private static XElement? EnvelopingContent(XmlElement signature)
    {
        foreach (var data in signature.ChildNodes.OfType<XmlElement>().Where(x => x.LocalName == "Object" && x.NamespaceURI == Ds))
        {
            var element = data.GetElementsByTagName("InitUpload", JpkGatewayFiles.Namespace).Cast<XmlElement>().FirstOrDefault();
            if (element is not null) return XElement.Parse(element.OuterXml, LoadOptions.None);
            if (data.ChildNodes.OfType<XmlElement>().Any()) continue;
            try
            {
                var decoded = Convert.FromBase64String(data.InnerText.Trim());
                var inner = LoadXml(decoded).DocumentElement;
                if (inner is { LocalName: "InitUpload", NamespaceURI: JpkGatewayFiles.Namespace }) return XElement.Parse(inner.OuterXml, LoadOptions.None);
            }
            catch (Exception error) when (error is FormatException or XmlException) { }
        }
        return null;
    }

    // Transformacja XPath w .NET zna tylko przestrzenie nazw zadeklarowane na samym elemencie ds:XPath, a podpisy (np. przykład
    // MF „enveloped.xades”) deklarują prefiks ds wyżej. Dopisujemy deklaracje obowiązujące w tym miejscu — ta sama wartość
    // co u przodka, więc postać kanoniczna SignedInfo (C14N pomija zbędne deklaracje) i wynik sprawdzenia się nie zmieniają.
    private static void InheritXPathNamespaces(XmlElement signature)
    {
        foreach (var path in signature.GetElementsByTagName("XPath", Ds).Cast<XmlElement>().ToList())
        {
            for (XmlNode? node = path.ParentNode; node is XmlElement ancestor; node = node.ParentNode)
                foreach (var attribute in ancestor.Attributes.Cast<XmlAttribute>().Where(a => a.Prefix == "xmlns"))
                    if (!path.HasAttribute(attribute.Name)) path.SetAttribute(attribute.Name, attribute.Value);
        }
    }

    private static bool IsSignedPropertiesReference(XmlDocument document, XmlElement reference)
    {
        if (reference.GetAttribute("Type").EndsWith("#SignedProperties", StringComparison.Ordinal)) return true;
        var uri = reference.GetAttribute("URI");
        if (!uri.StartsWith('#') || uri.Length < 2) return false;
        var id = uri[1..];
        return document.SelectNodes("//*[@Id or @ID or @id]")!.Cast<XmlElement>()
            .Any(x => x.LocalName == "SignedProperties" && (x.GetAttribute("Id") == id || x.GetAttribute("ID") == id || x.GetAttribute("id") == id));
    }

    private static X509Certificate2? Certificate(XmlElement signature)
    {
        var text = signature.GetElementsByTagName("X509Certificate", Ds).Cast<XmlElement>().FirstOrDefault()?.InnerText;
        if (string.IsNullOrWhiteSpace(text)) return null;
        try { return X509CertificateLoader.LoadCertificate(Convert.FromBase64String(string.Concat(text.Where(c => !char.IsWhiteSpace(c))))); }
        catch (Exception error) when (error is FormatException or CryptographicException) { return null; }
    }

    // Porównanie treści: nazwy, atrybuty (bez deklaracji przestrzeni nazw), tekst bez białych znaków na brzegach; bez ds:Signature.
    private static XElement Normalize(XElement element) => new(element.Name,
        element.Attributes().Where(a => !a.IsNamespaceDeclaration).OrderBy(a => a.Name.ToString(), StringComparer.Ordinal).Select(a => new XAttribute(a.Name, a.Value)),
        element.Elements().Any()
            ? element.Elements().Where(x => x.Name != XName.Get("Signature", Ds)).Select(Normalize)
            : element.Value.Trim());
}
