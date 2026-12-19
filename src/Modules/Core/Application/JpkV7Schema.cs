using System.Xml.Linq;
using System.Xml.Schema;

namespace Vatowiec.Core.Application;

// ADR-075: walidacja pliku JPK_V7M(3) / JPK_V7K(3) oficjalnym schematem MF (Schemas/JPKV7, słownik urzędów z Schemas/KUS).
public static class JpkV7Schema
{
    public const string MonthlyNamespace = "http://crd.gov.pl/wzor/2025/12/19/14090/";
    public const string QuarterlyNamespace = "http://crd.gov.pl/wzor/2025/12/19/14089/";

    private static readonly Lazy<XmlSchemaSet> Monthly = new(() => MfSchemas.Load(MonthlyNamespace, "JPK_V7M_3.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);
    private static readonly Lazy<XmlSchemaSet> Quarterly = new(() => MfSchemas.Load(QuarterlyNamespace, "JPK_V7K_3.xsd"), LazyThreadSafetyMode.ExecutionAndPublication);

    // Przestrzeń nazw typów MF (prefiks etd), importowana przez oba schematy JPK_V7(3).
    public const string TypesNamespace = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/09/13/eD/DefinicjeTypy/";

    public static string Namespace(string form) => form == JpkV7Forms.Quarterly ? QuarterlyNamespace : MonthlyNamespace;

    public static IReadOnlyList<string> Validate(XDocument document, string form, int max = 5) =>
        MfSchemas.Validate(document, (form == JpkV7Forms.Quarterly ? Quarterly : Monthly).Value, Namespace(form), form + "(3)", max);
}
