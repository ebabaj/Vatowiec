using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// ADR-072 §2.4: odczyt danych do tabeli deklaracji z pliku JPK_V7M/JPK_V7K dowolnego wariantu — tylko nagłówek,
// NIP z Podmiot1 i kilka kwot części deklaracyjnej (bez ewidencji; tę wczytuje import ADR-051).
// Elementy po nazwie lokalnej. Znaczenie pól według opisów elementów w XSD JPK_V7M(3)/V7K(3):
// P_39 — nadwyżka podatku naliczonego nad należnym z poprzedniej deklaracji; P_51 — podatek podlegający wpłacie
// do urzędu skarbowego; P_53 — nadwyżka podatku naliczonego nad należnym; P_62 — nadwyżka do przeniesienia
// na następny okres rozliczeniowy.
public sealed record JpkDeclarationInfo(string FormCode, string? FormVariant, byte? Purpose, int? Period, string? TaxId,
    string? TaxOfficeCode, string? SystemName, DateTimeOffset? CreatedAt, bool HasDeclaration,
    decimal? PreviousSurplus, decimal? TaxDue, decimal? Surplus, decimal? CarryForward);

public sealed record JpkDeclarationReadResult(JpkDeclarationInfo? Info, IReadOnlyList<string> Errors);

public static class JpkDeclarationReader
{
    public static JpkDeclarationReadResult Read(byte[] content)
    {
        XDocument document;
        try
        {
            using var stream = new MemoryStream(content, false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            document = XDocument.Load(reader);
        }
        catch (XmlException error) { return new(null, [$"Plik nie jest poprawnym XML (wiersz {error.LineNumber}): {error.Message}"]); }
        var root = document.Root;
        if (root?.Name.LocalName != "JPK") return new(null, ["To nie jest plik JPK: brak elementu głównego JPK."]);
        var header = Child(root, "Naglowek");
        var form = header is null ? null : Child(header, "KodFormularza");
        var system = form?.Attribute("kodSystemowy")?.Value.Trim();
        var code = system is null ? null : system.StartsWith("JPK_V7M", StringComparison.Ordinal) ? "JPK_V7M"
            : system.StartsWith("JPK_V7K", StringComparison.Ordinal) ? "JPK_V7K" : null;
        if (code is null) return new(null, ["Obsługiwane są tylko pliki JPK_V7M i JPK_V7K."]);
        var year = Int(Text(header!, "Rok")); var month = Int(Text(header!, "Miesiac"));
        int? period = year is >= 2000 and <= 9999 && month is >= 1 and <= 12 ? year * 100 + month : null;
        if (period is null) return new(null, ["Nagłówek nie zawiera poprawnego roku i miesiąca."]);
        var created = DateTimeOffset.TryParse(Text(header!, "DataWytworzeniaJPK"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at)
            ? at : (DateTimeOffset?)null;
        var purpose = byte.TryParse(Text(header!, "CelZlozenia"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : (byte?)null;
        var taxId = Child(root, "Podmiot1")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "NIP")?.Value.Trim();
        var declaration = Child(root, "Deklaracja");
        var positions = declaration?.Descendants().FirstOrDefault(x => x.Name.LocalName == "PozycjeSzczegolowe");
        decimal? Amount(string name) => positions is null ? null : Dec(Text(positions, name));
        return new(new JpkDeclarationInfo(code, Text(header!, "WariantFormularza"), purpose, period, string.IsNullOrEmpty(taxId) ? null : taxId,
            Text(header!, "KodUrzedu"), Text(header!, "NazwaSystemu"), created, declaration is not null,
            Amount("P_39"), Amount("P_51"), Amount("P_53"), Amount("P_62")), []);
    }

    private static XElement? Child(XElement parent, string name) => parent.Elements().FirstOrDefault(x => x.Name.LocalName == name);
    private static string? Text(XElement parent, string name) => Child(parent, name)?.Value.Trim() is { Length: > 0 } text ? text : null;
    private static int? Int(string? text) => int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) ? value : null;
    private static decimal? Dec(string? text) => decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
}
