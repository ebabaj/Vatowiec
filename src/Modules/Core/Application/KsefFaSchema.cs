using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Vatowiec.Core.Application;

// ADR-065: walidacja pliku FA(3) oficjalnym schematem MF (FA (3), wersja 1-0E). Schematy są zasobami
// wbudowanymi (Schemas/FA3); importy rozwiązujemy wyłącznie z tych zasobów — nigdy z sieci.
public static class KsefFaSchema
{
    public const string Namespace = "http://crd.gov.pl/wzor/2025/06/25/13775/";
    private const string MainLocation = Namespace + "schemat.xsd";
    private const string ResourcePrefix = "Vatowiec.Schemas.FA3.";
    private static readonly Lazy<XmlSchemaSet> Schemas = new(Load, LazyThreadSafetyMode.ExecutionAndPublication);

    private static XmlSchemaSet Load()
    {
        var resolver = new EmbeddedResolver();
        var set = new XmlSchemaSet { XmlResolver = resolver };
        using var stream = EmbeddedResolver.Open("schemat.xsd");
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }, MainLocation);
        set.Add(Namespace, reader);
        set.Compile();
        return set;
    }

    // Najwyżej kilka pierwszych niezgodności, ze ścieżką elementu (bez długiej przestrzeni nazw).
    public static IReadOnlyList<string> Validate(XDocument document, int max = 5)
    {
        var errors = new List<string>();
        document.Validate(Schemas.Value, (sender, e) =>
        {
            if (errors.Count >= max) return;
            var message = e.Message.Replace($" in namespace '{Namespace}'", "", StringComparison.Ordinal).Replace(Namespace, "", StringComparison.Ordinal);
            errors.Add($"Niezgodność ze schematem FA(3) ({Path(sender as XObject)}): {message}");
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
            typeof(KsefFaSchema).Assembly.GetManifestResourceStream(ResourcePrefix + file)
            ?? throw new XmlException($"Brak wbudowanego schematu FA(3): {file}.");

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
            Open(System.IO.Path.GetFileName(absoluteUri.AbsolutePath));

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri) =>
            baseUri is null ? new Uri(relativeUri ?? "", UriKind.Absolute) : new Uri(baseUri, relativeUri);
    }
}
