using System.Text;

namespace Vatowiec.Desktop.Services;

// ADR-083: wydruk (HTML z szablonu instalacji) zapisany w Dokumenty\[Firma]\Raporty\<katalog> — plik otwiera się
// w przeglądarce (podgląd, druk, „Drukuj do PDF”). Istniejący plik o tej nazwie jest zastępowany.
public static class PrintFiles
{
    public const string KpirFolder = "KPiR";
    public const string InventoryFolder = "Spisy z natury";

    public static async Task<string> Save(string companyName, string folder, string fileName, string html)
    {
        var directory = Directory.CreateDirectory(Path.Combine(ReportFolders.Reports(companyName), folder)).FullName;
        var path = Path.Combine(directory, fileName);
        await File.WriteAllTextAsync(path, html, new UTF8Encoding(true));
        return path;
    }
}
