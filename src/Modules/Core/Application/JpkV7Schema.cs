using System.Xml.Linq;
using System.Xml.Schema;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application;

// ADR-075: oficjalne schematy MF plików JPK_V7M i JPK_V7K — wzór (3) od lutego 2026, wzór (2) za okresy 01.2022–01.2026
// (Schemas/JPKV7, słownik urzędów wzoru (3) z Schemas/KUS). O wzorze decyduje miesiąc pliku, nie dzień jego wytworzenia.
public static class JpkV7Schema
{
    public const string MonthlyNamespace = "http://crd.gov.pl/wzor/2025/12/19/14090/";
    public const string QuarterlyNamespace = "http://crd.gov.pl/wzor/2025/12/19/14089/";
    public const string MonthlyNamespace2 = "http://crd.gov.pl/wzor/2021/12/27/11148/";
    public const string QuarterlyNamespace2 = "http://crd.gov.pl/wzor/2021/12/27/11149/";

    private static readonly Dictionary<string, Lazy<XmlSchemaSet>> Schemas = new[]
    {
        (MonthlyNamespace, "JPK_V7M_3.xsd"), (QuarterlyNamespace, "JPK_V7K_3.xsd"), (MonthlyNamespace2, "JPK_V7M_2.xsd"), (QuarterlyNamespace2, "JPK_V7K_2.xsd")
    }.ToDictionary(x => x.Item1, x => new Lazy<XmlSchemaSet>(() => MfSchemas.Load(x.Item1, x.Item2), LazyThreadSafetyMode.ExecutionAndPublication), StringComparer.Ordinal);

    // Przestrzenie nazw typów MF (prefiks etd): wzór (3) i wzór (2).
    public const string TypesNamespace = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2022/09/13/eD/DefinicjeTypy/";
    public const string TypesNamespace2 = "http://crd.gov.pl/xml/schematy/dziedzinowe/mf/2021/06/08/eD/DefinicjeTypy/";

    public static string Namespace(string form, int period) => (form == JpkV7Forms.Quarterly, period >= JpkV7Fields.FirstPeriod) switch
    {
        (true, true) => QuarterlyNamespace,
        (false, true) => MonthlyNamespace,
        (true, false) => QuarterlyNamespace2,
        (false, false) => MonthlyNamespace2
    };

    public static IReadOnlyList<string> Validate(XDocument document, string form, int period, int max = 5) =>
        MfSchemas.Validate(document, Schemas[Namespace(form, period)].Value, Namespace(form, period), $"{form} ({JpkV7Fields.SchemaFor(period)})", max);
}
