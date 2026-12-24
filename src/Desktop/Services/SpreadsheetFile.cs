using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Xml;

namespace Vatowiec.Desktop.Services;

// ADR-094: kolumna arkusza. Format — jak TableColumn.Format (zapis .NET); w pliku zamieniany na format arkusza.
public sealed record SheetColumn(string Label, string? Format = null, double Width = 120);

// ADR-094: tabela zapisana jako skoroszyt XLSX (Office Open XML) — otwierają go LibreOffice Calc, OpenOffice Calc i Excel. Jeden arkusz: nagłówek
// w pierwszym wierszu (zostaje na ekranie przy przewijaniu, z autofiltrem), pod nim dane. Liczby i daty są w pliku liczbami i datami, a tekst
// zawsze tekstem — NIP nie traci zer, a treść zaczynająca się od „=” nie staje się formułą.
public static class SpreadsheetFile
{
    // Granice formatu: wiersze arkusza (z nagłówkiem i sumą) i znaki w komórce.
    public const int MaxRows = 1_048_576 - 2, MaxText = 32_767;
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
    private const string Relations = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
    private const string PackageRelations = "http://schemas.openxmlformats.org/package/2006/relationships";
    // Arkusze liczą daty od 1900 r. i mają w nim błędny 29 lutego — daty wcześniejsze niż marzec 1900 r. zapisujemy tekstem.
    private static readonly DateTime FirstDate = new(1900, 3, 1), DayZero = new(1899, 12, 30);

    public static byte[] Build(string name, IReadOnlyList<SheetColumn> columns, IReadOnlyList<object?[]> rows, object?[]? totals = null)
    {
        if (columns.Count == 0) throw new ArgumentException("Tabela nie ma kolumn.", nameof(columns));
        if (rows.Count > MaxRows) throw new ArgumentException($"Arkusz mieści najwyżej {MaxRows} wierszy.", nameof(rows));
        var styles = new Styles();
        using var memory = new MemoryStream();
        using (var zip = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
        {
            Part(zip, "[Content_Types].xml", w =>
            {
                w.WriteStartElement("Types", "http://schemas.openxmlformats.org/package/2006/content-types");
                foreach (var (extension, type) in new[] { ("rels", "application/vnd.openxmlformats-package.relationships+xml"), ("xml", "application/xml") })
                    Element(w, "Default", ("Extension", extension), ("ContentType", type));
                foreach (var (part, type) in new[] { ("/xl/workbook.xml", "sheet.main"), ("/xl/worksheets/sheet1.xml", "worksheet"), ("/xl/styles.xml", "styles") })
                    Element(w, "Override", ("PartName", part), ("ContentType", $"application/vnd.openxmlformats-officedocument.spreadsheetml.{type}+xml"));
                w.WriteEndElement();
            });
            Part(zip, "_rels/.rels", w => Links(w, ("rId1", "officeDocument", "xl/workbook.xml")));
            Part(zip, "xl/workbook.xml", w =>
            {
                w.WriteStartElement("workbook", Main);
                w.WriteAttributeString("xmlns", "r", null, Relations);
                w.WriteStartElement("sheets", Main);
                w.WriteStartElement("sheet", Main);
                w.WriteAttributeString("name", SheetName(name)); w.WriteAttributeString("sheetId", "1"); w.WriteAttributeString("id", Relations, "rId1");
                w.WriteEndElement(); w.WriteEndElement(); w.WriteEndElement();
            });
            Part(zip, "xl/_rels/workbook.xml.rels", w => Links(w, ("rId1", "worksheet", "worksheets/sheet1.xml"), ("rId2", "styles", "styles.xml")));
            Part(zip, "xl/worksheets/sheet1.xml", w => Sheet(w, columns, rows, totals, styles));
            Part(zip, "xl/styles.xml", styles.Write);
        }
        return memory.ToArray();
    }

    private static void Sheet(XmlWriter w, IReadOnlyList<SheetColumn> columns, IReadOnlyList<object?[]> rows, object?[]? totals, Styles styles)
    {
        var last = Letters(columns.Count - 1);
        w.WriteStartElement("worksheet", Main);
        w.WriteStartElement("sheetViews", Main);
        w.WriteStartElement("sheetView", Main); w.WriteAttributeString("workbookViewId", "0");
        Element(w, "pane", ("ySplit", "1"), ("topLeftCell", "A2"), ("activePane", "bottomLeft"), ("state", "frozen"));
        w.WriteEndElement(); w.WriteEndElement();
        w.WriteStartElement("cols", Main);
        for (var i = 0; i < columns.Count; i++)
            Element(w, "col", ("min", Text(i + 1)), ("max", Text(i + 1)), ("width", Math.Clamp(columns[i].Width / 7, 6, 80).ToString("0.##", CultureInfo.InvariantCulture)), ("customWidth", "1"));
        w.WriteEndElement();
        w.WriteStartElement("sheetData", Main);
        Row(w, 1, [.. columns.Select(c => (object?)c.Label)], columns, styles, bold: true);
        for (var i = 0; i < rows.Count; i++) Row(w, i + 2, rows[i], columns, styles, bold: false);
        if (totals != null) Row(w, rows.Count + 2, totals, columns, styles, bold: true);
        w.WriteEndElement();
        // Suma jest poza zakresem autofiltru — sortowanie i filtrowanie w arkuszu jej nie rusza.
        Element(w, "autoFilter", ("ref", $"A1:{last}{rows.Count + 1}"));
        w.WriteEndElement();
    }

    private static void Row(XmlWriter w, int number, object?[] values, IReadOnlyList<SheetColumn> columns, Styles styles, bool bold)
    {
        w.WriteStartElement("row", Main); w.WriteAttributeString("r", Text(number));
        for (var i = 0; i < columns.Count && i < values.Length; i++)
        {
            if (values[i] is not { } value || value is "") continue;
            var (serial, format) = Number(value, columns[i].Format);
            w.WriteStartElement("c", Main); w.WriteAttributeString("r", Letters(i) + Text(number));
            var style = styles.Index(serial is null ? null : format, bold);
            if (style != 0) w.WriteAttributeString("s", Text(style));
            if (serial != null) w.WriteElementString("v", Main, serial);
            else
            {
                w.WriteAttributeString("t", "inlineStr");
                w.WriteStartElement("is", Main); w.WriteStartElement("t", Main);
                w.WriteAttributeString("xml", "space", "http://www.w3.org/XML/1998/namespace", "preserve");
                w.WriteString(Clean(value as string ?? Convert.ToString(value, CultureInfo.GetCultureInfo("pl-PL")) ?? ""));
                w.WriteEndElement(); w.WriteEndElement();
            }
            w.WriteEndElement();
        }
        w.WriteEndElement();
    }

    // Wartość liczbowa komórki i format arkusza; null — komórka jest tekstem.
    private static (string? Serial, string? Format) Number(object value, string? format) => value switch
    {
        decimal or double or float or int or long or short or byte => (((IFormattable)value).ToString(null, CultureInfo.InvariantCulture), NumberFormat(format)),
        DateOnly date when date.ToDateTime(TimeOnly.MinValue) >= FirstDate => (Text(date.DayNumber - DateOnly.FromDateTime(DayZero).DayNumber), DateFormat(format, false)),
        DateTime time when time >= FirstDate => ((time - DayZero).TotalDays.ToString("0.##########", CultureInfo.InvariantCulture), DateFormat(format, true)),
        _ => (null, null)
    };

    // Formaty z miejscami wyłącznie opcjonalnymi („0.####”) zostawiłyby w arkuszu sam przecinek („5,”) — wtedy format ogólny.
    private static string? NumberFormat(string? format) => format switch
    {
        null or "" => null,
        ['N', .. var places] when int.TryParse(places, NumberStyles.None, CultureInfo.InvariantCulture, out var count) => count == 0 ? "#,##0" : "#,##0." + new string('0', count),
        _ when format.Contains(".#", StringComparison.Ordinal) || !format.All(c => c is '#' or '0' or ',' or '.') => null,
        _ => format
    };

    private static string DateFormat(string? format, bool time) => format switch
    {
        "MM.yyyy" => @"mm\.yyyy",
        _ => time ? @"dd\.mm\.yyyy\ hh:mm" : @"dd\.mm\.yyyy"
    };

    private static string Clean(string text)
    {
        var clean = new StringBuilder(text.Length);
        for (var i = 0; i < text.Length; i++)
        {
            if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) clean.Append(text[i]).Append(text[++i]);
            else if (XmlConvert.IsXmlChar(text[i])) clean.Append(text[i]);
        }
        if (clean.Length <= MaxText) return clean.ToString();
        return clean.ToString(0, char.IsHighSurrogate(clean[MaxText - 2]) ? MaxText - 2 : MaxText - 1) + "…";
    }

    // Nazwa arkusza: najwyżej 31 znaków, bez znaków zastrzeżonych przez arkusze.
    private static string SheetName(string name)
    {
        var clean = new string([.. Clean(name).Select(c => @"[]:*?/\".Contains(c) || char.IsControl(c) ? ' ' : c)]).Trim().Trim('\'');
        if (clean.Length > 31) clean = clean[..31].TrimEnd();
        return clean.Length == 0 ? "Tabela" : clean;
    }

    private static string Letters(int column)
    {
        var letters = "";
        for (var i = column + 1; i > 0; i = (i - 1) / 26) letters = (char)('A' + (i - 1) % 26) + letters;
        return letters;
    }

    private static string Text(int number) => number.ToString(CultureInfo.InvariantCulture);

    private static void Part(ZipArchive zip, string path, Action<XmlWriter> write)
    {
        using var stream = zip.CreateEntry(path, CompressionLevel.Optimal).Open();
        using var writer = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) });
        writer.WriteStartDocument(true); write(writer); writer.WriteEndDocument();
    }

    private static void Links(XmlWriter w, params (string Id, string Type, string Target)[] links)
    {
        w.WriteStartElement("Relationships", PackageRelations);
        foreach (var link in links) Element(w, "Relationship", ("Id", link.Id), ("Type", Relations + "/" + link.Type), ("Target", link.Target));
        w.WriteEndElement();
    }

    private static void Element(XmlWriter w, string name, params (string Name, string Value)[] attributes)
    {
        w.WriteStartElement(name); // przestrzeń nazw elementu nadrzędnego
        foreach (var (key, value) in attributes) w.WriteAttributeString(key, value);
        w.WriteEndElement();
    }

    // Style komórek powstają przy zapisie arkusza: para (format, pogrubienie); 0 — zwykły tekst.
    private sealed class Styles
    {
        private readonly List<(string? Format, bool Bold)> cells = [(null, false)];
        private readonly List<string> formats = [];

        public int Index(string? format, bool bold)
        {
            var index = cells.IndexOf((format, bold));
            if (index >= 0) return index;
            if (format != null && !formats.Contains(format)) formats.Add(format);
            cells.Add((format, bold));
            return cells.Count - 1;
        }

        public void Write(XmlWriter w)
        {
            w.WriteStartElement("styleSheet", Main);
            if (formats.Count > 0)
            {
                Start(w, "numFmts", formats.Count);
                for (var i = 0; i < formats.Count; i++) Element(w, "numFmt", ("numFmtId", Text(164 + i)), ("formatCode", formats[i]));
                w.WriteEndElement();
            }
            Start(w, "fonts", 2);
            foreach (var bold in new[] { false, true })
            {
                w.WriteStartElement("font", Main);
                if (bold) Element(w, "b");
                Element(w, "sz", ("val", "10")); Element(w, "name", ("val", "Arial"));
                w.WriteEndElement();
            }
            w.WriteEndElement();
            Start(w, "fills", 2);
            foreach (var pattern in new[] { "none", "gray125" }) { w.WriteStartElement("fill", Main); Element(w, "patternFill", ("patternType", pattern)); w.WriteEndElement(); }
            w.WriteEndElement();
            Start(w, "borders", 1); w.WriteStartElement("border", Main);
            foreach (var side in new[] { "left", "right", "top", "bottom", "diagonal" }) Element(w, side);
            w.WriteEndElement(); w.WriteEndElement();
            Start(w, "cellStyleXfs", 1); Element(w, "xf", ("numFmtId", "0"), ("fontId", "0"), ("fillId", "0"), ("borderId", "0")); w.WriteEndElement();
            Start(w, "cellXfs", cells.Count);
            foreach (var (format, bold) in cells)
                Element(w, "xf", ("numFmtId", Text(format is null ? 0 : 164 + formats.IndexOf(format))), ("fontId", bold ? "1" : "0"), ("fillId", "0"), ("borderId", "0"), ("xfId", "0"),
                    ("applyNumberFormat", format is null ? "0" : "1"), ("applyFont", bold ? "1" : "0"));
            w.WriteEndElement();
            Start(w, "cellStyles", 1); Element(w, "cellStyle", ("name", "Normal"), ("xfId", "0"), ("builtinId", "0")); w.WriteEndElement();
            w.WriteEndElement();
        }

        private static void Start(XmlWriter w, string name, int count) { w.WriteStartElement(name, Main); w.WriteAttributeString("count", Text(count)); }
    }
}
