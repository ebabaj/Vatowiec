using System.Globalization;
using System.Text;
using System.Xml.Linq;
using Vatowiec.Core.Domain;

namespace Vatowiec.Core.Application;

// ADR-067: słownik urzędów skarbowych z oficjalnego XSD MF (Schemas/KUS), wbudowanego bajt w bajt.
public static class TaxOfficeCatalog
{
    public const string CurrentVersion = "KodyUrzedowSkarbowych_v8-0E";
    private const string ResourcePrefix = "Vatowiec.Schemas.KUS.";
    private static readonly XNamespace Xsd = "http://www.w3.org/2001/XMLSchema";

    // Kody z nazwami w kolejności pliku MF (typ TKodUS).
    public static IReadOnlyList<TaxOffice> Load(string version = CurrentVersion)
    {
        using var stream = typeof(TaxOfficeCatalog).Assembly.GetManifestResourceStream(ResourcePrefix + version + ".xsd")
            ?? throw new InvalidOperationException($"Brak wbudowanego słownika urzędów skarbowych {version}.");
        var document = XDocument.Load(stream);
        var type = document.Root!.Elements(Xsd + "simpleType").Single(x => (string?)x.Attribute("name") == "TKodUS");
        return type.Descendants(Xsd + "enumeration")
            .Select(x => new TaxOffice
            {
                Code = (string)x.Attribute("value")!,
                Name = x.Descendants(Xsd + "documentation").Select(d => d.Value.Trim()).FirstOrDefault() ?? "",
                IsActive = true,
                SourceVersion = version
            })
            .ToArray();
    }

    // Wyszukiwanie po fragmencie nazwy bez polskich znaków i wielkości liter („podgorze” → 1210) albo po kodzie.
    public static string SearchKey(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var decomposed = text.Trim().ToUpperInvariant().Replace('Ł', 'L').Normalize(NormalizationForm.FormD);
        var builder = new StringBuilder(decomposed.Length);
        foreach (var c in decomposed)
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) builder.Append(c);
        return builder.ToString().Normalize(NormalizationForm.FormC);
    }

    public static bool Matches(TaxOffice office, string? query)
    {
        var key = SearchKey(query);
        return key.Length == 0 || office.Code.StartsWith(key, StringComparison.Ordinal)
            || SearchKey(office.Name).Contains(key, StringComparison.Ordinal);
    }

    public static bool IsCodeFormat(string? code) => code is { Length: 4 } && code.All(char.IsAsciiDigit);
}
