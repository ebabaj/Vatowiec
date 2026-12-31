using System.Text;

namespace Vatowiec.Desktop.Services;

// Problem — dlaczego zamiast PDF powstał HTML; Skipped — ile obrazów i plików z internetu pominięto.
public sealed record PrintedFile(string Path, string? Problem, int Skipped)
{
    public string Warning => Problem is not null ? $" Zapisano HTML zamiast PDF, bo {Problem}."
        : Skipped > 0 ? $" Uwaga: szablon wydruku wskazuje obrazy lub pliki z internetu (liczba: {Skipped}), których program nie pobiera. Obraz wstaw do szablonu jako data:." : "";
}

// ADR-083 i ADR-111: wydruk (HTML z szablonu instalacji) zapisany jako PDF w Dokumenty\[Firma]\Raporty\<katalog>.
// Istniejący plik o tej nazwie jest zastępowany. Bez przeglądarki, która tworzy PDF, zostaje plik HTML z ostrzeżeniem.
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

    // Nazwa bez rozszerzenia.
    public static Task<PrintedFile> Save(string companyName, string folder, string name, string html) =>
        Save(Path.Combine(ReportFolders.Reports(companyName), folder, name), html);

    public static async Task<PrintedFile> Save(string pathWithoutExtension, string html)
    {
        var pdf = await PdfPrinter.Render(html);
        var path = pathWithoutExtension + (pdf.Content is null ? ".html" : ".pdf");
        var part = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            try
            {
                if (pdf.Content is { } content) await File.WriteAllBytesAsync(part, content); else await File.WriteAllTextAsync(part, html, new UTF8Encoding(true));
                File.Move(part, path, overwrite: true);
            }
            finally { File.Delete(part); }
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new ArgumentException($"Nie zapisano wydruku {path}. Jeżeli ten plik jest otwarty w innym programie, zamknij go i spróbuj ponownie. "
                + "W innym wypadku sprawdź miejsce na dysku i prawo zapisu w tym katalogu.", error);
        }
        return new(path, pdf.Problem, pdf.Skipped);
    }
}
