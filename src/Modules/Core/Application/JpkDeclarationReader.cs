using System.Globalization;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Application.MfXml;

namespace Vatowiec.Core.Application;

// ADR-072 §2.4: odczyt danych do tabeli deklaracji z pliku JPK_V7M/JPK_V7K dowolnego wariantu — tylko nagłówek,
// NIP z Podmiot1 i kilka kwot części deklaracyjnej (bez ewidencji; tę wczytuje import ADR-051).
// Elementy po nazwie lokalnej. Znaczenie pól według opisów elementów w XSD JPK_V7M(3)/V7K(3):
// P_39 — nadwyżka podatku naliczonego nad należnym z poprzedniej deklaracji; P_51 — podatek podlegający wpłacie
// do urzędu skarbowego; P_53 — nadwyżka podatku naliczonego nad należnym; P_62 — nadwyżka do przeniesienia
// na następny okres rozliczeniowy. ADR-088: także nagłówki JPK_PKPIR, JPK_EWP i JPK_ST — okres „od–do” zamiast miesiąca.
public sealed record JpkDeclarationInfo(string FormCode, string? FormVariant, byte? Purpose, int? Period, string? TaxId,
    string? TaxOfficeCode, string? SystemName, DateTimeOffset? CreatedAt, bool HasDeclaration,
    decimal? PreviousSurplus, decimal? TaxDue, decimal? Surplus, decimal? CarryForward, DateOnly? From = null, DateOnly? To = null, bool IsOnDemand = false);

public sealed record JpkDeclarationReadResult(JpkDeclarationInfo? Info, IReadOnlyList<string> Errors);

public static partial class JpkDeclarationReader
{
    [GeneratedRegex(@"^(JPK_[A-Z0-9_]{1,26}) \(([0-9]{1,3})\)$")]
    private static partial Regex SystemCode();

    // AnyForm — plik wytworzony w programie z definicji (ADR-089), także nieznanego dotąd rodzaju.
    public static JpkDeclarationReadResult Read(byte[] content, bool anyForm = false)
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
        if (root?.Name.LocalName == "Deklaracja") // ADR-096: VAT-UE i VAT-UEK, ADR-103: zeznania roczne
            return TaxReturnWriter.IsReturn(document) ? TaxReturnWriter.ReadInfo(document) : EuSummaryFile.ReadInfo(document);
        if (root?.Name.LocalName != "JPK") return new(null, ["To nie jest plik JPK, VAT-UE ani zeznanie PIT: brak elementu głównego JPK albo Deklaracja."]);
        var header = Child(root, "Naglowek");
        var form = header is null ? null : Child(header, "KodFormularza");
        var system = form?.Attribute("kodSystemowy")?.Value.Trim();
        var known = SystemCode().Match(system ?? "") is { Success: true } match ? (Kind: match.Groups[1].Value, Variant: match.Groups[2].Value) : default;
        if (known.Kind is null || (!anyForm && !JpkV7Forms.IsKnown(known.Kind) && !JpkLedgerKinds.All.Contains(known.Kind)))
            return new(null, ["Obsługiwane są tylko pliki JPK_V7M, JPK_V7K, JPK_PKPIR, JPK_EWP, JPK_ST, VAT-UE, VAT-UEK, PIT-28, PIT-36 i PIT-36L."]);
        var code = known.Kind;
        if (!JpkV7Forms.IsKnown(code) && Text(header!, "DataOd") is not null) return Ledger(root, header!, code, known.Variant);
        var year = Int(Text(header!, "Rok")); var month = Int(Text(header!, "Miesiac"));
        int? period = year is >= 2000 and <= 9999 && month is >= 1 and <= 12 ? year * 100 + month : null;
        if (period is null) return new(null, ["Nagłówek nie zawiera poprawnego okresu (rok i miesiąc albo DataOd i DataDo)."]);
        var (created, purpose, taxId) = (Created(header!), Purpose(header!), TaxId(root));
        var declaration = Child(root, "Deklaracja");
        var positions = declaration?.Descendants().FirstOrDefault(x => x.Name.LocalName == "PozycjeSzczegolowe");
        decimal? Amount(string name) => positions is null ? null : Number(Text(positions, name));
        return new(new JpkDeclarationInfo(code, Text(header!, "WariantFormularza"), purpose, period, taxId,
            Text(header!, "KodUrzedu"), Text(header!, "NazwaSystemu"), created, declaration is not null,
            Amount("P_39"), Amount("P_51"), Amount("P_53"), Amount("P_62")), []);
    }

    // ADR-108: kwoty części deklaracyjnej JPK_V7 (pola P_ z liczbą); null — plik jej nie ma.
    public static IReadOnlyDictionary<string, decimal>? DeclarationAmounts(XDocument document) =>
        document.Descendants().FirstOrDefault(x => x.Name.LocalName == "PozycjeSzczegolowe") is not { } positions ? null
            : positions.Elements().Where(x => x.Name.LocalName is not ("P_61" or "P_ORDZU")).Select(x => (x.Name.LocalName, Amount: Number(x.Value.Trim()))).Where(x => x.Amount is not null)
                .GroupBy(x => x.LocalName, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.First().Amount!.Value, StringComparer.Ordinal);

    private static DateTimeOffset? Created(XElement header) =>
        DateTimeOffset.TryParse(Text(header, "DataWytworzeniaJPK"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var at) ? at : null;

    private static byte? Purpose(XElement header) => byte.TryParse(Text(header, "CelZlozenia"), NumberStyles.None, CultureInfo.InvariantCulture, out var x) ? x : null;

    private static string? TaxId(XElement root) =>
        Child(root, "Podmiot1")?.Descendants().FirstOrDefault(x => x.Name.LocalName == "NIP")?.Value.Trim() is { Length: > 0 } taxId ? taxId : null;

    // Okres w tabeli deklaracji to miesiąc końca pliku. Wzory sprzed 2026 r. składało się wyłącznie na żądanie, z celem 1.
    private static JpkDeclarationReadResult Ledger(XElement root, XElement header, string kind, string variant)
    {
        DateOnly? Day(string name) =>
            DateOnly.TryParseExact(Text(header, name), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;
        if (Day("DataOd") is not { } from || Day("DataDo") is not { } to || from > to || from.Year < 2000 || to.Year > 9998)
            return new(null, ["Nagłówek nie zawiera poprawnego okresu (DataOd, DataDo)."]);
        var purpose = Purpose(header);
        return new(new JpkDeclarationInfo(kind, variant, purpose, TablePeriods.Of(to), TaxId(root), Text(header, "KodUrzedu"), null,
            Created(header), false, null, null, null, null, from, to, purpose == 0 || JpkLedgerForms.BySystemCode($"{kind} ({variant})") is not null), []);
    }
}
