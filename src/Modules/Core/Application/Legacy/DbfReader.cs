using System.Buffers.Binary;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Vatowiec.Core.Application.Legacy;

// Plik starego programu nie jest poprawną tabelą dBase III — tekst dla użytkownika.
public sealed class DbfException(string message) : Exception(message);

public sealed record DbfField(string Name, char Type, int Length, int Decimals);

// Rekord: wartości tekstowe bez spacji na końcach. Pole, którego tabela nie ma (starsza wersja programu), jest puste.
public sealed class DbfRecord(int number, bool isDeleted, IReadOnlyDictionary<string, string> values)
{
    public int Number => number;
    public bool IsDeleted => isDeleted;
    public string this[string field] => values.GetValueOrDefault(field) ?? "";
    public bool Has(string field) => this[field].Length > 0;
    public IEnumerable<KeyValuePair<string, string>> Values => values;

    // Wartość logiczna: T albo F, także pusta (nigdy nie wpisana).
    public bool IsTrue(string field) => this[field] is "T" or "t" or "Y" or "y";

    // Liczba z tekstu. Puste pole to null; tekst, który nie jest liczbą — wyjątek, nigdy zero.
    public decimal? Amount(string field) => this[field] is not { Length: > 0 } text ? null
        : decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value
        : throw new DbfException($"Pole {field} w rekordzie {number} nie jest liczbą.");

    public DateOnly? Date(string field) => LegacyText.Date(this[field]);
    public int? Period(string field) => LegacyText.Period(this[field]);
}

// Daty starego programu to tekst RRRR.MM.DD, okresy RRRR.MM.
public static partial class LegacyText
{
    [GeneratedRegex(@"^\d{4}\.\d{2}\.\d{2}$", RegexOptions.CultureInvariant)]
    private static partial Regex FullDate();
    [GeneratedRegex(@"^(\d{4})\.(\d{2})$", RegexOptions.CultureInvariant)]
    private static partial Regex Month();

    public static DateOnly? Date(string text) => FullDate().IsMatch(text)
        && DateOnly.TryParseExact(text, "yyyy.MM.dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var value) ? value : null;

    public static int? Period(string text) => Month().Match(text) is { Success: true } x
        && int.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture) is >= 1 and <= 12 and var month
            ? int.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture) * 100 + month : null;

    public static int? Year(string text) => text.Length >= 4 && text[..4].All(char.IsAsciiDigit)
        && int.Parse(text[..4], CultureInfo.InvariantCulture) is >= 1990 and <= 2100 and var year ? year : null;
}

public sealed class DbfTable
{
    public required IReadOnlyList<DbfField> Fields { get; init; }
    public required IReadOnlyList<DbfRecord> Records { get; init; }
    public required int CodePage { get; init; }
    public IEnumerable<DbfRecord> Active => Records.Where(x => !x.IsDeleted);
    public bool HasField(string name) => Fields.Any(x => x.Name == name);
}

// ADR-080 §3.2: mały czytnik dBase III — nagłówek, opisy pól, rekordy, znacznik usunięcia, strona kodowa z bajtu 29. Pola po nazwie.
// Liczby rekordów i długości pochodzą z obcego pliku, więc są sprawdzane z rzeczywistym rozmiarem przed odczytem.
public static class DbfReader
{
    private const int HeaderSize = 32, FieldSize = 32;
    private const byte FieldsEnd = 0x0D;

    public static DbfTable Read(byte[] content, string name)
    {
        if (content.Length < HeaderSize + 1 || (content[0] & 0x07) != 3) throw new DbfException($"Plik {name} nie jest tabelą dBase III.");
        var count = BinaryPrimitives.ReadUInt32LittleEndian(content.AsSpan(4));
        int headerLength = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(8)), recordLength = BinaryPrimitives.ReadUInt16LittleEndian(content.AsSpan(10));
        var (codePage, encoding) = content[29] switch
        {
            0x64 => (852, Encoding(852)),
            0xC8 => (1250, Encoding(1250)),
            var other => throw new DbfException($"Plik {name} ma nieobsługiwaną stronę kodową (0x{other:X2}). Program czyta CP852 i CP1250.")
        };
        if (headerLength < HeaderSize + 1 || headerLength > content.Length || recordLength < 1) throw new DbfException($"Plik {name} ma uszkodzony nagłówek.");

        var fields = new List<DbfField>();
        for (var at = HeaderSize; ; at += FieldSize)
        {
            if (at >= headerLength) throw new DbfException($"Plik {name} ma uszkodzony opis pól.");
            if (content[at] == FieldsEnd) break;
            if (at + FieldSize > headerLength) throw new DbfException($"Plik {name} ma uszkodzony opis pól.");
            var raw = content.AsSpan(at, 11);
            var end = raw.IndexOf((byte)0);
            var field = new DbfField(System.Text.Encoding.ASCII.GetString(end < 0 ? raw : raw[..end]).Trim().ToUpperInvariant(), (char)content[at + 11], content[at + 16], content[at + 17]);
            if (field.Name.Length == 0 || field.Length == 0 || fields.Any(x => x.Name == field.Name)) throw new DbfException($"Plik {name} ma uszkodzony opis pól.");
            fields.Add(field);
        }
        if (fields.Count == 0 || fields.Sum(x => x.Length) + 1 != recordLength) throw new DbfException($"Plik {name} ma uszkodzony opis pól.");
        if (headerLength + (long)count * recordLength > content.Length)
            throw new DbfException($"Plik {name} jest niepełny — ma mniej rekordów, niż podaje nagłówek. Skopiuj go ponownie po zamknięciu starego programu.");

        var records = new List<DbfRecord>((int)count);
        for (var i = 0; i < count; i++)
        {
            var at = headerLength + i * recordLength;
            var deleted = content[at++] == (byte)'*';
            var values = new Dictionary<string, string>(fields.Count, StringComparer.Ordinal);
            foreach (var field in fields)
            {
                var text = encoding.GetString(content, at, field.Length).Trim(' ', '\0');
                if (text.Length > 0) values.Add(field.Name, text);
                at += field.Length;
            }
            records.Add(new(i + 1, deleted, values));
        }
        return new() { Fields = fields, Records = records, CodePage = codePage };
    }

    private static Encoding Encoding(int page) => CodePagesEncodingProvider.Instance.GetEncoding(page)!;
}
