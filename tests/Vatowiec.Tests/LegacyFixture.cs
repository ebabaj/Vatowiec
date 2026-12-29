using System.Globalization;
using System.IO.Compression;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

// ADR-080: fikcyjna baza starego programu budowana w teście — pliki dBase III z nagłówkiem jak u starego VATowca (CP852, daty jako tekst).
// Rekord to pary „pole, wartość”; pola spoza rekordu są puste. Nazwy, numery i kwoty są zmyślone.
internal sealed class LegacyFixture
{
    private static readonly HashSet<string> Numeric = ["KWOTA", "NETTO", "VAT", "KURS", "IL", "CENA", "ZALICZKA", "ZAPLATA", "STRATAPOP", "ZALKWRT", "PRZENIES", "STAWKA", "WAR_POCZ", "WAR_KONC", "PODSTAWA", "CEN", "ODPIS", "WARTOSC", "BRUTTO", "VPRC", "DO_ZAPLATY", "NALEZNY", "ZAKUP_VAT", "RE", "PRZYCHOD", "KOSZT", "DOCHOD", "STRATA", "ZUS", "PDST_POD", "PODATEK"];
    private readonly Dictionary<string, List<(bool Deleted, Dictionary<string, string> Values)>> _rows = [];
    private readonly Dictionary<string, HashSet<string>> _dropped = [];

    public byte CodePage { get; set; } = 0x64;

    public LegacyFixture()
    {
        foreach (var table in LegacyTables.All.Where(x => x.Required)) _rows[table.Name] = [];
    }

    // Mała, spójna firma: własna firma, klient i dostawca, sprzedaż i koszt w maju 2023 r. w księdze i w VAT.
    public static LegacyFixture Company(string taxId = "1234563218")
    {
        var x = new LegacyFixture();
        x.Add("DK", ("DST_KLI", "0000"), ("NAZWA", "Firma własna"), ("NAZWA_SKR", "WŁASNA"), ("NIP", "123-456-32-18"), ("NIPBK", taxId), ("KK", "PL"));
        x.Add("DK", ("DST_KLI", "0001"), ("NAZWA", "Żółta Łódź"), ("NAZWA_CD", "spółka z o.o."), ("NAZWA_SKR", "ŁÓDŹ"), ("NIPBK", "1111111111"));
        x.Add("DK", ("DST_KLI", "0002"), ("NAZWA", "Dostawca fikcyjny"), ("NAZWA_SKR", "DOSTAWCA"), ("NIP", "222-222-22-22"), ("KK", "PL"));
        x.Add("RD", ("RD", "FS"), ("ZN", "S"), ("OPIS", "Faktura sprzedaży"));
        x.Add("RD", ("RD", "FZ"), ("ZN", "Z"), ("OPIS", "Faktura zakupu"));
        x.Add("KPK", ("KAT_KP", "S1"), ("RM", "2023.01"), ("OPIS", "Sprzedaż"), ("KPIR", "7"), ("KP", "P"));
        x.Add("KPK", ("KAT_KP", "K1"), ("RM", "2023.01"), ("OPIS", "Pozostałe koszty"), ("KPIR", "13"), ("KP", "K"));
        x.Add("RVK", ("ZRV", "S"), ("KAT_RV", "N"), ("RM", "2023.01"), ("OPIS", "Sprzedaż krajowa"));
        x.Add("RVK", ("ZRV", "Z"), ("KAT_RV", "A"), ("RM", "2023.01"), ("OPIS", "Zakupy pozostałe"));
        x.Document("S00001", "2023.05.10", "FS", "FS/1/2023", "0001", "S", "S1", "N", 1000.00m, 230.00m);
        x.Document("Z00001", "2023.05.12", "FZ", "ABC/7", "0002", "Z", "K1", "A", 200.00m, 46.00m);
        foreach (var month in Enumerable.Range(1, 12)) x.Add("PD", ("ROK", "2023"), ("MSC", month.ToString("00", CultureInfo.InvariantCulture)), ("FD", "OF"), ("PDLIN", "F"));
        return x;
    }

    public LegacyFixture Document(string id, string date, string kind, string number, string contractor, string side, string category, string vatCategory, decimal net, decimal vat)
    {
        string Number(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);
        var month = date[..7];
        Add("KD", ("NR_DOK", id), ("DATA", date), ("RD", kind), ("NDK", number), ("DST_KLI", contractor), ("OPIS_ZG", "Opis"), ("KWOTA", Number(side == "Z" ? -net : net)), ("D_WYST", date), ("ZK", side), ("WALUTA", "PLN"));
        Add("KP", ("NR_DOK", id), ("KAT_KP", category), ("KWOTA", Number(side == "Z" ? -net : net)), ("RMD", month));
        Add("RV", ("NR_DOK", id), ("ZRV", side), ("DATA", date), ("RD", kind), ("NDK", number), ("DST_KLI", contractor), ("NETTO", Number(net)), ("VAT", Number(vat)));
        Add("RVV", ("NR_DOK", id), ("ZRV", side), ("KAT_RV", vatCategory), ("SV", "23"), ("NETTO", Number(net)), ("VAT", Number(vat)), ("RMV", month));
        return this;
    }

    public LegacyFixture Add(string table, params (string Field, string Value)[] values) => Add(table, false, values);

    public LegacyFixture Add(string table, bool deleted, params (string Field, string Value)[] values)
    {
        if (!_rows.TryGetValue(table, out var rows)) _rows[table] = rows = [];
        rows.Add((deleted, values.ToDictionary(x => x.Field, x => x.Value)));
        return this;
    }

    public LegacyFixture Without(string table) { _rows.Remove(table); return this; }
    public LegacyFixture WithoutField(string table, string field) { (_dropped.TryGetValue(table, out var x) ? x : _dropped[table] = []).Add(field); return this; }
    public LegacyFixture Set(string table, int row, string field, string value) { _rows[table][row].Values[field] = value; return this; }

    // KD.ZAPLATA to nazwa formy zapłaty, a w PD i PVAT — kwota.
    private static bool IsNumeric(string table, string field) => Numeric.Contains(field) && (table, field) != ("KD", "ZAPLATA");

    public byte[] Table(string name)
    {
        var encoding = CodePagesEncodingProvider.Instance.GetEncoding(CodePage == 0xC8 ? 1250 : 852)!;
        var rows = _rows[name];
        var fields = LegacyTables.Find(name)!.Fields.Concat(rows.SelectMany(x => x.Values.Keys)).Distinct().Where(x => !_dropped.GetValueOrDefault(name, []).Contains(x))
            .Select(x => (Name: x, Length: Math.Max(12, rows.Select(r => r.Values.GetValueOrDefault(x)?.Length ?? 0).DefaultIfEmpty().Max()))).ToArray();
        using var target = new MemoryStream();
        using var writer = new BinaryWriter(target);
        writer.Write((byte)3); writer.Write((byte)126); writer.Write((byte)12); writer.Write((byte)19);
        writer.Write(rows.Count);
        writer.Write((ushort)(33 + fields.Length * 32)); writer.Write((ushort)(1 + fields.Sum(x => x.Length)));
        writer.Write(new byte[17]); writer.Write(CodePage); writer.Write(new byte[2]);
        foreach (var field in fields)
        {
            writer.Write(Encoding.ASCII.GetBytes(field.Name.PadRight(11, '\0')));
            writer.Write((byte)(IsNumeric(name, field.Name) ? 'N' : 'C')); writer.Write(0);
            writer.Write((byte)field.Length); writer.Write((byte)(IsNumeric(name, field.Name) ? 2 : 0)); writer.Write(new byte[14]);
        }
        writer.Write((byte)0x0D);
        foreach (var (deleted, values) in rows)
        {
            writer.Write((byte)(deleted ? '*' : ' '));
            foreach (var field in fields)
            {
                var text = values.GetValueOrDefault(field.Name) ?? "";
                writer.Write(encoding.GetBytes(IsNumeric(name, field.Name) ? text.PadLeft(field.Length) : text.PadRight(field.Length)));
            }
        }
        writer.Write((byte)0x1A); writer.Flush();
        return target.ToArray();
    }

    public byte[] Zip() => Zip([.. _rows.Keys.Select(x => (x + ".DBF", Table(x)))]);

    public static byte[] Zip(params (string Name, byte[] Content)[] files)
    {
        using var target = new MemoryStream();
        using (var archive = new ZipArchive(target, ZipArchiveMode.Create, true))
            foreach (var (name, content) in files)
            {
                using var entry = archive.CreateEntry(name).Open();
                entry.Write(content);
            }
        return target.ToArray();
    }

    // Pliki jak w katalogu starego programu, także te, których import nie może wysłać.
    public void WriteTo(string directory)
    {
        foreach (var name in _rows.Keys) File.WriteAllBytes(Path.Combine(directory, name + ".DBF"), Table(name));
    }
}
