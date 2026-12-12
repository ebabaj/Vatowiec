using System.Globalization;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// Odczyt wartości z plików i odpowiedzi MF (JPK_V7, JPK_FA, deklaracja, Status bramki/UPO) — elementy po nazwie lokalnej,
// bez wiązania z przestrzenią nazw (te same pola w kolejnych wariantach wzoru). Brak elementu albo pusty tekst → null;
// wartość nieczytelna → null — o tym, czy to błąd, decyduje parser formatu (nic nie jest zastępowane domyślną wartością).
// Format FakturaXL (inne reguły liczb i dat) ma własne odczyty. Plik czyta się zawsze XmlReader z DtdProcessing.Prohibit
// i bez XmlResolver — ustawienia zostają przy każdym parserze.
internal static class MfXml
{
    public static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(x => x.Name.LocalName == name);

    public static string? Text(XElement parent, string name) => Child(parent, name)?.Value.Trim() is { Length: > 0 } text ? text : null;

    public static int? Int(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;

    // Liczba w typach MF (xsd:decimal): opcjonalny znak i kropka dziesiętna, bez separatorów tysięcy i wykładnika.
    public static decimal? Number(string? text) =>
        decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;

    // xsd:date (RRRR-MM-DD) bez godziny i strefy — data dokumentu.
    public static DateOnly? Date(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;
}
