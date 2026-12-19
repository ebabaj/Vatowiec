using System.Xml.Linq;
using System.Xml.Schema;

namespace Vatowiec.Core.Application;

// ADR-065: walidacja pliku FA(3) oficjalnym schematem MF (FA (3), wersja 1-0E, Schemas/FA3).
public static class KsefFaSchema
{
    public const string Namespace = "http://crd.gov.pl/wzor/2025/06/25/13775/";
    private static readonly Lazy<XmlSchemaSet> Schemas = new(() => MfSchemas.Load(Namespace, "schemat.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);

    public static IReadOnlyList<string> Validate(XDocument document, int max = 5) => MfSchemas.Validate(document, Schemas.Value, Namespace, "FA(3)", max);
}
