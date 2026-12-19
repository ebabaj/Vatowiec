using System.Text;

namespace Vatowiec.Desktop.Services;

// ADR-083: wydruk (HTML z szablonu instalacji) zapisany w Dokumenty\[Firma]\Raporty\<katalog> — plik otwiera się
// w przeglądarce (podgląd, druk, „Drukuj do PDF”). Istniejący plik o tej nazwie jest zastępowany.
public static class PrintFiles
{
    public const string KpirFolder = "KPiR";
    public const string InventoryFolder = "Spisy z natury";
    public const string VatRegisterFolder = "Rejestry VAT";
    public const string IncomeTaxFolder = "Podatek dochodowy"; // zaliczki i ryczałt
    public const string RevenueFolder = "Ewidencja przychodów";
    public const string AssetFolder = "Środki trwałe";
    public const string JpkFolder = ReportFolders.JpkFolderName; // podsumowanie obok pliku JPK

    // Fragment nazwy pliku z tekstu użytkownika (np. nazwy rejestru): znaki niedozwolone i spacje → „_”.
    public static string NamePart(string text)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var name = new string([.. text.Trim().Select(c => invalid.Contains(c) || char.IsWhiteSpace(c) || char.IsControl(c) ? '_' : c)]).Trim('.', '_');
        return name.Length == 0 ? "rejestr" : name.Length > 60 ? name[..60] : name;
    }

    public static async Task<string> Save(string companyName, string folder, string fileName, string html)
    {
        var directory = Directory.CreateDirectory(Path.Combine(ReportFolders.Reports(companyName), folder)).FullName;
        var path = Path.Combine(directory, fileName);
        await File.WriteAllTextAsync(path, html, new UTF8Encoding(true));
        return path;
    }
}
