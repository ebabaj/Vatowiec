using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Application.Legacy;

// ADR-080 §3–§5: paczka z plikami starego programu (ZIP). Przyjmujemy tylko tabele z listy LegacyTables, każdą raz i bez podkatalogów;
// rozmiar liczymy przy odczycie, bo rozmiar podany w ZIP może być nieprawdziwy. ContentSha256 zależy od treści tabel, nie od daty spakowania.
public sealed class LegacyPackage
{
    private static readonly DbfTable Empty = new() { Fields = [], Records = [], CodePage = 852 };
    private readonly Dictionary<string, DbfTable> _tables = new(StringComparer.Ordinal);

    public byte[] ContentSha256 { get; private init; } = [];
    public IReadOnlyList<string> Problems { get; private init; } = []; // tabele, których nie dało się odczytać
    public bool Has(string table) => _tables.ContainsKey(table);
    public DbfTable this[string table] => _tables.GetValueOrDefault(table) ?? Empty;

    public static LegacyPackage Read(byte[] zip)
    {
        if (zip.Length > LegacyTables.MaxPackageBytes) throw new DbfException("Paczka z danymi starego programu jest za duża (najwyżej 20 MB po spakowaniu).");
        var files = new SortedDictionary<string, byte[]>(StringComparer.Ordinal);
        try
        {
            using var archive = new ZipArchive(new MemoryStream(zip, false), ZipArchiveMode.Read);
            if (archive.Entries.Count > LegacyTables.All.Length) throw new DbfException("Paczka zawiera pliki spoza zakresu importu.");
            var left = LegacyTables.MaxContentBytes;
            foreach (var entry in archive.Entries)
            {
                if (LegacyTables.ByFileName(entry.FullName) is not { } table) throw new DbfException("Paczka zawiera pliki spoza zakresu importu.");
                var content = Content(entry, ref left);
                if (!files.TryAdd(table.Name, content)) throw new DbfException($"Paczka zawiera dwa razy plik {table.Name}.");
            }
        }
        catch (InvalidDataException) { throw new DbfException("Paczka z danymi starego programu jest uszkodzona."); }
        if (files.Count == 0) throw new DbfException("Paczka nie zawiera żadnej tabeli starego programu.");

        var problems = new List<string>();
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        foreach (var (name, content) in files) hash.AppendData(Encoding.ASCII.GetBytes($"{name}:{Convert.ToHexString(SHA256.HashData(content))};"));
        var result = new LegacyPackage { ContentSha256 = hash.GetHashAndReset(), Problems = problems };
        foreach (var (name, content) in files)
        {
            try { result._tables.Add(name, DbfReader.Read(content, name + LegacyTables.Extension)); }
            catch (DbfException error) { problems.Add(error.Message); }
        }
        return result;
    }

    private static byte[] Content(ZipArchiveEntry entry, ref long left)
    {
        using var source = entry.Open();
        using var target = new MemoryStream();
        var buffer = new byte[81920];
        for (int read; (read = source.Read(buffer)) > 0;)
        {
            if ((left -= read) < 0) throw new DbfException("Dane starego programu są za duże (najwyżej 200 MB).");
            target.Write(buffer, 0, read);
        }
        return target.ToArray();
    }
}
