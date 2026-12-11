using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Vatowiec.Core.Application;

// ADR-075: walidacja pliku JPK_V7M(3) / JPK_V7K(3) oficjalnym schematem MF. Schematy są zasobami wbudowanymi
// (Schemas/JPKV7, słownik urzędów z Schemas/KUS); importy rozwiązujemy wyłącznie z tych zasobów — nigdy z sieci.
public static class JpkV7Schema
{
    public const string MonthlyNamespace = "http://crd.gov.pl/wzor/2025/12/19/14090/";
    public const string QuarterlyNamespace = "http://crd.gov.pl/wzor/2025/12/19/14089/";

    private static readonly Lazy<XmlSchemaSet> Monthly = new(() => Load(MonthlyNamespace, "JPK_V7M_3.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<XmlSchemaSet> Quarterly = new(() => Load(QuarterlyNamespace, "JPK_V7K_3.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);

    // Przestrzeń nazw typów MF (prefiks etd), importowana przez oba schematy JPK_V7(3).
    public const string TypesNamespace = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/09/13/eD/DefinicjeTypy/";

    public static string Namespace(string form) => form == JpkV7Forms.Quarterly ? QuarterlyNamespace : MonthlyNamespace;

    private static XmlSchemaSet Load(string targetNamespace, string file)
    {
        var set = new XmlSchemaSet { XmlResolver = new EmbeddedResolver() };
        using var stream = EmbeddedResolver.Open(file);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }, targetNamespace + "schemat.xsd");
        set.Add(targetNamespace, reader);
        set.Compile();
        return set;
    }

    // Najwyżej kilka pierwszych niezgodności, ze ścieżką elementu (bez długiej przestrzeni nazw).
    public static IReadOnlyList<string> Validate(XDocument document, string form, int max = 5)
    {
        var target = Namespace(form);
        var errors = new List<string>();
        document.Validate((form == JpkV7Forms.Quarterly ? Quarterly : Monthly).Value, (sender, e) =>
        {
            if (errors.Count >= max) return;
            var message = e.Message.Replace($" in namespace '{target}'", "", StringComparison.Ordinal).Replace(target, "", StringComparison.Ordinal);
            errors.Add($"Niezgodność ze schematem {form}(3) ({Path(sender as XObject)}): {message}");
        });
        return errors;
    }

    private static string Path(XObject? node)
    {
        var element = node as XElement ?? node?.Parent;
        var names = new List<string>();
        for (var e = element; e != null; e = e.Parent) names.Add(e.Name.LocalName);
        names.Reverse();
        return names.Count == 0 ? "plik" : string.Join("/", names);
    }

    private sealed class EmbeddedResolver : XmlResolver
    {
        public static Stream Open(string file) =>
            typeof(JpkV7Schema).Assembly.GetManifestResourceStream("Vatowiec.Schemas.JPKV7." + file)
            ?? typeof(JpkV7Schema).Assembly.GetManifestResourceStream("Vatowiec.Schemas.KUS." + file)
            ?? throw new XmlException($"Brak wbudowanego schematu JPK_V7: {file}.");

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
            Open(System.IO.Path.GetFileName(absoluteUri.AbsolutePath));

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri) =>
            baseUri is null ? new Uri(relativeUri ?? "", UriKind.Absolute) : new Uri(baseUri, relativeUri);
    }
}
