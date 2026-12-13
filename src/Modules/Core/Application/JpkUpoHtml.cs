using System.Globalization;
using System.Net;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace Vatowiec.Core.Application;

// Wizualizacja UPO z bramki JPK w HTML (do oglądania i druku, także „Drukuj do PDF” w przeglądarce) — w układzie
// urzędowego poświadczenia MF (sekcje A i B), własny kod VATowca bez cudzych arkuszy XSLT i bez znaku graficznego MF.
// Wartości z elementu Potwierdzenie bez przeliczania; elementy spoza układu (np. kod formularza, nowe pola przyszłych
// wersji) trafiają pod formularz — nic nie jest pomijane. Nazwa urzędu z wbudowanego słownika MF (TaxOfficeCatalog).
// Podpisu XAdES strona nie sprawdza — dowodem pozostaje plik XML UPO; skrót dokumentu porównuje z plikiem deklaracji.
public static class JpkUpoHtml
{
    private static readonly Lazy<IReadOnlyDictionary<string, string>> Offices =
        new(() => TaxOfficeCatalog.Load().ToDictionary(x => x.Code, x => x.Name, StringComparer.Ordinal));

    private static readonly CultureInfo Polish = CultureInfo.GetCultureInfo("pl-PL");

    // Elementy pokazane w układzie formularza; pozostałe — pod formularzem.
    private static readonly HashSet<string> InForm = new(StringComparer.Ordinal)
    {
        "NazwaPodmiotuPrzyjmujacego", "NumerReferencyjny", "DataWplyniecia", "SkrotDokumentu", "SkrotZlozonejStruktury",
        "NazwaStrukturyLogicznej", "NIP1", "NIP2", "KodUrzedu", "CelZlozenia", "StempelCzasu",
        "RokCD", "MiesiacCD", "KwartalCD", "RokCE", "MiesiacCE", "KwartalCE"
    };

    private static readonly IReadOnlyDictionary<string, string> OtherLabels = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["KodFormularza"] = "Kod formularza",
        ["Przyjeto"] = "Dokument przyjęto"
    };

    // null — tekst nie jest UPO (brak elementu Potwierdzenie albo XML nieczytelny / z DTD).
    public static string? Render(string? xml, byte[]? declarationSha256 = null, string? fileName = null)
    {
        if (string.IsNullOrWhiteSpace(xml)) return null;
        XDocument document;
        try
        {
            using var text = new StringReader(xml.TrimStart('\uFEFF'));
            using var reader = XmlReader.Create(text, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
            document = XDocument.Load(reader);
        }
        catch (XmlException) { return null; }
        var r = document.Descendants().FirstOrDefault(x => x.Name.LocalName == "Potwierdzenie");
        if (r is null) return null;

        string V(string name) => Encode(MfXml.Text(r, name) ?? "");
        var nip1 = MfXml.Text(r, "NIP1");
        var nip2 = MfXml.Text(r, "NIP2");
        var signingTime = document.Descendants().FirstOrDefault(x => x.Name.LocalName == "SigningTime")?.Value.Trim();
        var version = (string?)r.Attribute("wersjaSchemy");

        var h = new StringBuilder();
        h.Append("""
            <!DOCTYPE html>
            <html lang="pl">
            <head>
            <meta charset="utf-8">
            <title>Urzędowe Poświadczenie Odbioru</title>
            <style>
            @page { size: A4; margin: 14mm 12mm; }
            body { font-family: "Times New Roman", Times, serif; color: #000; background: #e9e9e9; margin: 0; }
            .page { width: 186mm; margin: 16px auto; background: #fff; padding: 10mm 12mm 8mm; box-shadow: 0 0 6px rgba(0,0,0,.25); }
            .nip { font-size: 12px; margin-bottom: 4px; }
            .title { text-align: center; font-size: 21px; letter-spacing: .02em; }
            .subtitle { text-align: center; font-size: 16px; margin: 4px 0 8px; }
            .form { border: 2px solid #000; border-bottom-width: 1px; }
            .sec { background: #d9d9d9; border-bottom: 1px solid #000; font-size: 16px; padding: 7px 6px; }
            .band { display: flex; border-bottom: 1px solid #000; }
            .margin { width: 22px; flex: none; background: #d9d9d9; border-right: 1px solid #000; }
            .content { flex: 1; min-width: 0; }
            .info { background: #d9d9d9; border-bottom: 1px solid #000; font-size: 12.5px; padding: 4px 14px; }
            .row { display: flex; }
            .row + .row { border-top: 1px solid #000; }
            .cell { flex: 1; min-width: 0; padding: 4px 6px 10px; }
            .cell + .cell { border-left: 1px solid #000; }
            .label { font-size: 12.5px; }
            .value { font-size: 14px; text-align: center; padding-top: 10px; word-break: break-all; }
            .value.left { text-align: left; padding-left: 4px; }
            .split { display: flex; justify-content: space-between; padding: 10px 14px 0 4px; font-size: 14px; }
            .stamp { min-height: 90px; }
            .whole { padding: 22px 6px; text-align: center; font-size: 14px; }
            .foot { font-size: 12.5px; padding: 6px 6px 10px; }
            .corner { display: flex; justify-content: flex-end; margin: 14px 40px 0 0; }
            .corner div { border: 2px solid #000; border-top: 0; padding: 12px 14px; font-size: 16px; }
            .corner div + div { border-left: 0; }
            .corner sub { font-size: 10px; }
            .extra { margin-top: 18px; font-family: "Segoe UI", Arial, sans-serif; font-size: 12px; color: #444; border-top: 1px solid #bbb; padding-top: 6px; }
            .extra td { padding: 1px 10px 1px 0; vertical-align: top; }
            .ok { color: #1d6b1d; } .bad { color: #b00000; font-weight: 600; }
            @media print { body { background: #fff; } .page { margin: 0; padding: 0; box-shadow: none; width: auto; } }
            </style>
            </head>
            <body>
            <div class="page">
            """);
        h.Append("<div class=\"nip\">").Append(Encode(nip1 ?? "")).Append("</div>\n");
        h.Append("<div class=\"title\">URZĘDOWE POŚWIADCZENIE ODBIORU</div>\n<div class=\"subtitle\">DOKUMENTU ELEKTRONICZNEGO</div>\n");
        h.Append("<div class=\"form\">\n");
        h.Append("<div class=\"sec\">A. NAZWA PEŁNA PODMIOTU, KTÓREMU DORĘCZONO DOKUMENT ELEKTRONICZNY</div>\n");
        h.Append("<div class=\"band\"><div class=\"margin\"></div><div class=\"content\"><div class=\"whole\">")
            .Append(V("NazwaPodmiotuPrzyjmujacego")).Append("</div></div></div>\n");
        h.Append("<div class=\"sec\">B. INFORMACJA O DOKUMENCIE</div>\n");
        h.Append("<div class=\"info\">Dokument został zarejestrowany w systemie teleinformatycznym Ministerstwa Finansów</div>\n");
        h.Append("<div class=\"band\"><div class=\"margin\"></div><div class=\"content\">\n");
        Row(h, ("Identyfikator dokumentu:", V("NumerReferencyjny")), ("Dnia (data, czas):", Time(MfXml.Text(r, "DataWplyniecia"))));
        Row(h, ("Skrót złożonego dokumentu - identyczny z wartością użytą do podpisu dokumentu:",
            V("SkrotDokumentu") + HashNote(MfXml.Text(r, "SkrotDokumentu"), declarationSha256)));
        Row(h, ("Skrót dokumentu w postaci otrzymanej przez system (łącznie z podpisem elektronicznym):", V("SkrotZlozonejStruktury")));
        Row(h, ("Dokument zweryfikowano pod względem zgodności ze strukturą logiczną:", V("NazwaStrukturyLogicznej")));
        h.Append("<div class=\"row\"><div class=\"cell\"><div class=\"label\">Identyfikator podatkowy podmiotu występującego jako pierwszy na dokumencie:</div>")
            .Append(Nip(nip1)).Append("</div><div class=\"cell\"><div class=\"label\">Identyfikator podatkowy podmiotu występującego jako drugi na dokumencie:</div>")
            .Append(Nip(nip2)).Append("</div></div>\n");
        Row(h, ("Urząd skarbowy, do którego został złożony dokument:", Office(MfXml.Text(r, "KodUrzedu"))));
        h.Append("<div class=\"row\"><div class=\"cell\"><div class=\"label\">Cel złożenia:</div><div class=\"value left\">")
            .Append(Purpose(MfXml.Text(r, "CelZlozenia"))).Append("</div></div><div class=\"cell\"><div class=\"label\">Identyfikacja części pliku i okresu:</div><div class=\"value left\">")
            .Append("Część deklaracyjna: ").Append(Period(r, "CD")).Append("<br>Część ewidencyjna: ").Append(Period(r, "CE"))
            .Append("</div></div></div>\n");
        h.Append("<div class=\"row\"><div class=\"cell stamp\"><div class=\"label\">Stempel czasu:</div><div class=\"value left\">")
            .Append(V("StempelCzasu")).Append("</div></div></div>\n");
        h.Append("<div class=\"row\"><div class=\"cell foot\">Dokument wystawiony automatycznie przez system teleinformatyczny Ministerstwa Finansów")
            .Append(signingTime is null ? "" : " Data i czas wystawienia dokumentu: " + Encode(signingTime)).Append("</div></div>\n");
        h.Append("</div></div>\n</div>\n");
        h.Append("<div class=\"corner\"><div>UPO<sub>(").Append(Encode(Major(version))).Append(")</sub></div><div>1<sub>/1</sub></div></div>\n");

        // Pod formularzem: pozostałe elementy pliku i informacja VATowca.
        h.Append("<div class=\"extra\"><table>\n");
        foreach (var element in r.Elements().Where(x => !InForm.Contains(x.Name.LocalName)))
        {
            var name = element.Name.LocalName;
            var value = element.Value.Trim();
            var shown = name == "Przyjeto"
                ? value is "true" or "1" ? "<span class=\"ok\">TAK</span>" : value is "false" or "0" ? "<span class=\"bad\">NIE</span>" : Encode(value)
                : Encode(value);
            h.Append("<tr><td>").Append(Encode(OtherLabels.GetValueOrDefault(name, name))).Append(":</td><td>").Append(shown).Append("</td></tr>\n");
        }
        h.Append("</table>\nWizualizacja przygotowana przez VATowiec")
            .Append(fileName is null ? "" : " z pliku " + Encode(fileName))
            .Append(". Dowodem odbioru jest plik XML UPO z podpisem elektronicznym Ministerstwa Finansów — ta strona podpisu nie sprawdza.</div>\n");
        h.Append("</div>\n</body>\n</html>\n");
        return h.ToString();
    }

    private static void Row(StringBuilder h, params (string Label, string Value)[] cells)
    {
        h.Append("<div class=\"row\">");
        foreach (var (label, value) in cells)
            h.Append("<div class=\"cell\"><div class=\"label\">").Append(Encode(label)).Append("</div><div class=\"value\">").Append(value).Append("</div></div>");
        h.Append("</div>\n");
    }

    private static string Nip(string? nip) =>
        nip is null ? "" : "<div class=\"split\"><span>NIP</span><span>" + Encode(nip) + "</span></div>";

    private static string Office(string? code)
    {
        if (code is null) return "";
        return Offices.Value.TryGetValue(code, out var name)
            ? Encode(name.ToUpper(Polish))
            : "kod urzędu " + Encode(code) + " (brak w słowniku urzędów skarbowych)";
    }

    private static string Purpose(string? value) => value switch
    {
        null => "",
        "1" => "złożenie po raz pierwszy dokumentu za dany okres",
        "2" => "korekta dokumentu za dany okres",
        _ => Encode(value)
    };

    // MM/RRRR dla miesiąca, K/RRRR (kwartał) dla kwartału, „--” gdy części w pliku nie było.
    private static string Period(XElement receipt, string part)
    {
        var year = MfXml.Text(receipt, "Rok" + part);
        var month = MfXml.Text(receipt, "Miesiac" + part);
        var quarter = MfXml.Text(receipt, "Kwartal" + part);
        if (year is null && month is null && quarter is null) return "--";
        if (month is not null) return Encode(month.PadLeft(2, '0') + "/" + year);
        if (quarter is not null) return Encode("kwartał " + quarter + "/" + year);
        return Encode(year ?? "");
    }

    // Data i czas jak w poświadczeniu MF (ISO 8601 ze strefą), bez ułamków sekund.
    private static string Time(string? value) =>
        value is null ? ""
        : DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.None, out var at)
            ? Encode(at.ToString("yyyy-MM-dd'T'HH:mm:ssK", CultureInfo.InvariantCulture))
            : Encode(value);

    private static string Major(string? version) => version?.Split('.')[0] ?? "";

    private static string HashNote(string? value, byte[]? declarationSha256)
    {
        if (value is null || declarationSha256 is null) return "";
        try
        {
            return Convert.FromBase64String(value.Trim('[', ']')).AsSpan().SequenceEqual(declarationSha256)
                ? "<br><span class=\"ok\" style=\"font-size:11px\">zgodny ze skrótem pliku deklaracji w VATowcu</span>"
                : "<br><span class=\"bad\" style=\"font-size:11px\">NIEZGODNY ze skrótem pliku deklaracji w VATowcu</span>";
        }
        catch (FormatException) { return ""; }
    }

    private static string Encode(string text) => WebUtility.HtmlEncode(text);
}
