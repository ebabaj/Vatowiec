using System.Xml;
using System.Xml.Linq;
using System.Xml.Schema;

namespace Vatowiec.Core.Application;

// Oficjalne schematy MF plików JPK wbudowane w program (ADR-075, ADR-088): wczytanie razem z importami i walidacja. Importy
// rozwiązujemy wyłącznie z zasobów — nigdy z sieci. Nazwy plików schematów typów są niepowtarzalne między katalogami.
public static class MfSchemas
{
    private static readonly string[] Folders = ["JPKV7", "JPKPD", "KUS", "FA3"];

    public static XmlSchemaSet Load(string targetNamespace, string file)
    {
        var set = new XmlSchemaSet { XmlResolver = new EmbeddedResolver() };
        using var stream = EmbeddedResolver.Open(file);
        using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null }, targetNamespace + "schemat.xsd");
        set.Add(targetNamespace, reader);
        set.Compile();
        return set;
    }

    // Najwyżej kilka pierwszych niezgodności, ze ścieżką elementu (bez długiej przestrzeni nazw).
    public static IReadOnlyList<string> Validate(XDocument document, XmlSchemaSet schemas, string targetNamespace, string label, int max = 5)
    {
        var errors = new List<string>();
        document.Validate(schemas, (sender, e) =>
        {
            if (errors.Count >= max) return;
            var message = e.Message.Replace($" in namespace '{targetNamespace}'", "", StringComparison.Ordinal).Replace(targetNamespace, "", StringComparison.Ordinal);
            errors.Add($"Niezgodność ze schematem {label} ({Path(sender as XObject)}): {message}");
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
            Folders.Select(x => typeof(MfSchemas).Assembly.GetManifestResourceStream($"Vatowiec.Schemas.{x}.{file}")).FirstOrDefault(x => x is not null)
            ?? throw new XmlException($"Brak wbudowanego schematu JPK: {file}.");

        public override object GetEntity(Uri absoluteUri, string? role, Type? ofObjectToReturn) =>
            Open(System.IO.Path.GetFileName(absoluteUri.AbsolutePath));

        public override Uri ResolveUri(Uri? baseUri, string? relativeUri) =>
            baseUri is null ? new Uri(relativeUri ?? "", UriKind.Absolute) : new Uri(baseUri, relativeUri);
    }
}
