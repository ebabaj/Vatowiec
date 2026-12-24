using System.Security.Cryptography;

namespace Vatowiec.Desktop.Services;

// ADR-072 §2.2: podglądy HTML deklaracji i UPO są w osobnym katalogu Raporty\JPK\Podglądy, pod nazwą pliku XML z początkiem skrótu jego
// treści. Tylko te pliki program nadpisuje i usuwa — HTML obok XML mógł zapisać użytkownik, więc zawsze zostaje.
public static class JpkPreviews
{
    public const string Extension = ".html";
    private const int HashLength = 16;

    public static string PathOf(string companyName, string xmlPath, string sha256) =>
        Path.Combine(ReportFolders.JpkPreviews(companyName), Path.GetFileNameWithoutExtension(xmlPath) + Suffix(sha256));

    // Podglądy pliku o tym skrócie, bez względu na jego nazwę (np. z numerem „(2)”).
    public static string[] Existing(string companyName, string sha256) => ReportFolders.JpkPreviews(companyName) is var folder && Directory.Exists(folder)
        ? [.. Directory.GetFiles(folder).Where(x => x.EndsWith(Suffix(sha256), StringComparison.OrdinalIgnoreCase))] : [];

    // Poprzedni podgląd znika dopiero, gdy nowy jest zapisany w całości.
    public static async Task<string> Save(string companyName, string xmlPath, byte[] xml, byte[] html, CancellationToken ct = default)
    {
        var target = PathOf(companyName, xmlPath, Convert.ToHexString(SHA256.HashData(xml)));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        var part = $"{target}.{Guid.NewGuid():N}.tmp";
        try
        {
            await File.WriteAllBytesAsync(part, html, ct);
            File.Move(part, target, overwrite: true);
        }
        finally { File.Delete(part); }
        return target;
    }

    private static string Suffix(string sha256) => "_" + sha256[..Math.Min(HashLength, sha256.Length)].ToLowerInvariant() + Extension;
}
