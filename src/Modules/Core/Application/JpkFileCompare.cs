using System.Xml.Linq;
using Vatowiec.SharedContracts;
using static Vatowiec.Core.Application.JpkLedgerXml;

namespace Vatowiec.Core.Application;

// ADR-088 §8, ADR-089: różnice korekty od ostatniego złożonego pliku. O tym, co jest wierszem, jego Lp. i rozpoznaniem (data, dowód, nazwa), mówi
// definicja pliku. Wiersze porównujemy bez Lp.; zmieniony — to samo rozpoznanie, inna treść.
public static class JpkFileCompare
{
    private static readonly string[] KeyNames = ["spis.data", "wpis.data", "wiersz.data_wystawienia", "wpis.numer_dowodu", "wiersz.numer_dowodu", "srodek.nazwa"];
    private static readonly string[] NumberNames = ["wpis.lp", "wiersz.lp", "srodek.lp"];
    private static readonly string[] Volatile = ["plik.wytworzono", "plik.cel", "plik.system"];

    private sealed record Row(string Key, string Content);

    private sealed class Reader(JpkDefinition definition)
    {
        public List<Row> Rows { get; } = [];
        public List<string> Summary { get; } = [];

        private bool Is(string path, string[] names) => definition.Field(path)?.Value?.Trim() is { } value && names.Contains(value);
        private bool IsCounted(string path) => definition.Field(path)?.Value is { } value && JpkFormula.Words(value).Any(x => JpkDataCatalog.Sources.Any(s => s.Code == x));

        public void Read(XElement at, string path)
        {
            foreach (var x in at.Elements())
            {
                var own = path.Length == 0 ? x.Name.LocalName : $"{path}/{x.Name.LocalName}";
                if (definition.Field(own)?.Source is { Length: > 0 } source) Rows.Add(New(x, own, source));
                else if (x.HasElements) Read(x, own);
                else if (!Is(own, Volatile) && !IsCounted(own)) Summary.Add($"{own}={Collapse(x.Value)}");
            }
        }

        private Row New(XElement row, string path, string source)
        {
            var leaves = new List<(string Path, string Text)>();
            void Collect(XElement x, string own)
            {
                if (!x.HasElements) { leaves.Add((own, Collapse(x.Value))); return; }
                foreach (var child in x.Elements()) Collect(child, $"{own}/{child.Name.LocalName}");
            }
            Collect(row, path);
            leaves.RemoveAll(x => Is(x.Path, NumberNames));
            var key = leaves.Where(x => Is(x.Path, KeyNames)).Select(x => x.Text)
                .Concat(leaves.Where(x => definition.Field(x.Path)?.Value?.Contains("wpis.stawka", StringComparison.Ordinal) == true).Select(x => x.Text + "%")).Distinct().ToArray();
            if (key.Length == 0) key = [.. leaves.Take(3).Select(x => x.Text)];
            return new((source == "spisy" ? "spis z natury " : "") + string.Join(", ", key), string.Join("|", leaves.Select(x => $"{x.Path}={x.Text}")));
        }
    }

    private static Reader Read(JpkDefinition definition, XDocument document)
    {
        var reader = new Reader(definition);
        reader.Read(document.Root!, "");
        return reader;
    }

    public static JpkLedgerChange[] Changes(JpkDefinition definition, XDocument before, XDocument after)
    {
        var (old, now) = (Read(definition, before), Read(definition, after));
        var left = old.Rows.GroupBy(x => x.Content).ToDictionary(x => x.Key, x => new Queue<Row>(x));
        var added = now.Rows.Where(x => !(left.TryGetValue(x.Content, out var same) && same.TryDequeue(out _))).ToArray();
        var removed = left.Values.SelectMany(x => x).GroupBy(x => x.Key).ToDictionary(x => x.Key, x => new Queue<Row>(x));
        var changes = added.Select(x => new JpkLedgerChange(removed.TryGetValue(x.Key, out var was) && was.TryDequeue(out _) ? "zmieniony" : "dodany", x.Key)).ToList();
        changes.AddRange(removed.Values.SelectMany(x => x).Select(x => new JpkLedgerChange("usunięty", x.Key)));
        if (!old.Summary.SequenceEqual(now.Summary)) changes.Add(new("zmieniony", "dane firmy, okres albo podsumowanie roku"));
        return [.. changes];
    }

    // Odcisk treści pliku bez chwili wytworzenia: podgląd i wytworzenie muszą dotyczyć tych samych danych.
    public static string Fingerprint(XDocument document)
    {
        var copy = new XDocument(document);
        copy.Descendants().Where(x => x.Name.LocalName == "DataWytworzeniaJPK").Remove();
        return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(JpkPackageBuilder.Serialize(copy)));
    }
}
