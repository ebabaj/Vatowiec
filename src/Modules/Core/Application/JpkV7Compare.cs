using System.Globalization;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// ADR-075 §7: porównanie części pliku z ostatnim złożonym plikiem okresu (podpowiedź zakresu korekty) i odczyt pól
// deklaracji z wcześniejszego pliku (podpowiedź wartości wpisywanych przez użytkownika). Elementy po nazwie lokalnej —
// pliki z innych programów mają inne prefiksy; kwoty porównujemy liczbowo, pola z zerem jak puste.
public static class JpkV7Compare
{
    public static XDocument? Load(byte[] content)
    {
        try
        {
            using var stream = new MemoryStream(content, false);
            using var reader = XmlReader.Create(stream, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            return XDocument.Load(reader);
        }
        catch (XmlException) { return null; }
    }

    public static string? Records(XDocument document) => Canonical(Find(document, "Ewidencja"));
    public static string? Declaration(XDocument document) => Canonical(Find(document, "PozycjeSzczegolowe"));

    // ADR-092 §11.25: wiersze obu stron ewidencji z numerem dowodu — do porównania ewidencji jednego dokumentu z wysłanym plikiem. Bez Lp. (zależy od innych
    // dokumentów), kraju PL i daty sprzedaży albo wpływu równej dacie wystawienia, które programy zapisują albo pomijają. anyName — plik z innego programu:
    // nazwa kontrahenta może mieć inną pisownię niż w kartotece, więc przy podanym numerze NIP nie jest porównywana.
    public static ILookup<string, string>? Rows(XDocument document, bool anyName) => Find(document, "Ewidencja") is not { } part ? null
        : part.Descendants().Where(x => x.Name.LocalName is "SprzedazWiersz" or "ZakupWiersz").ToLookup(x => DocumentKey(Text(x, Sale(x) ? "DowodSprzedazy" : "DowodZakupu")), x =>
        {
            var row = new XElement(x);
            var (issued, second) = Sale(x) ? ("DataWystawienia", "DataSprzedazy") : ("DataZakupu", "DataWplywu");
            var same = Text(x, issued) == Text(x, second);
            var named = anyName && Text(x, Sale(x) ? "NrKontrahenta" : "NrDostawcy") is { Length: > 0 } number && number != "BRAK";
            row.Elements().Where(e => e.Name.LocalName is "LpSprzedazy" or "LpZakupu" || e.Name.LocalName == "KodKrajuNadaniaTIN" && e.Value.Trim() == "PL" ||
                same && e.Name.LocalName == second || named && e.Name.LocalName is "NazwaKontrahenta" or "NazwaDostawcy").Remove();
            return x.Name.LocalName + "\n" + Canonical(row);
        });

    // Numer dowodu bez odstępów i znaków przestankowych — programy zapisują go różnie, a pominięty wiersz pliku znaczyłby „dokumentu w nim nie było”.
    public static string DocumentKey(string? number) => new((number ?? "").Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    private static bool Sale(XElement row) => row.Name.LocalName == "SprzedazWiersz";
    private static string Text(XElement row, string name) => row.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value.Trim() ?? "";

    private static XElement? Find(XDocument document, string name) => document.Descendants().FirstOrDefault(x => x.Name.LocalName == name);

    private static string? Canonical(XElement? part)
    {
        if (part is null) return null;
        var items = new List<string>();
        foreach (var leaf in part.Descendants().Where(x => !x.HasElements))
        {
            var name = leaf.Name.LocalName;
            var value = string.Join(' ', leaf.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (IsAmount(name) && decimal.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            {
                if (amount == 0m && name is not ("P_38" or "P_51" or "PodatekNalezny" or "PodatekNaliczony")) continue;
                value = amount.ToString("0.00", CultureInfo.InvariantCulture);
            }
            items.Add(name + "=" + value);
        }
        return string.Join("\n", items);
    }

    private static bool IsAmount(string name) => name.StartsWith("K_", StringComparison.Ordinal) ||
        (name.StartsWith("P_", StringComparison.Ordinal) && name is not ("P_61" or "P_ORDZU")) || name.EndsWith("_Marza", StringComparison.Ordinal) ||
        name is "PodatekNalezny" or "PodatekNaliczony";

    // Pola wpisywane przez użytkownika z części deklaracyjnej pliku (ADR-075 §6 pkt 4, 6): P_39, ulga na kasy (P_49 + P_52),
    // P_50, zwrot (P_54 z terminem), zaliczenie (P_60, P_61), zaznaczenia P_63–P_67 i P_ORDZU.
    public static JpkV7DeclarationInput? Input(XDocument document)
    {
        var positions = Find(document, "PozycjeSzczegolowe");
        if (positions is null) return null;
        string? Text(string name) => positions.Elements().FirstOrDefault(x => x.Name.LocalName == name)?.Value.Trim() is { Length: > 0 } t ? t : null;
        long? Long(string name) => decimal.TryParse(Text(name), NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)
            ? (long)v : null;
        var relief = (Long("P_49") ?? 0) + (Long("P_52") ?? 0);
        var refund = Long("P_54");
        return new JpkV7DeclarationInput(
            PreviousSurplus: Long("P_39"),
            CashRegisterRelief: relief == 0 ? null : relief,
            Abandoned: Long("P_50") is { } abandoned && abandoned != 0 ? abandoned : null,
            Refund: refund is { } r && r != 0 ? r : null,
            RefundTerm: refund is { } x && x != 0 ? JpkV7DeclarationCalculator.RefundTerms.FirstOrDefault(t => Text(t) == "1") : null,
            RefundOffset: Long("P_60"),
            RefundOffsetTaxKind: Text("P_61"),
            Flags: [.. JpkV7DeclarationCalculator.Activities.Where(f => Text(f) == "1")],
            Justification: Text("P_ORDZU"));
    }
}
