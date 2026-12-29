using System.Text.Json;

namespace Vatowiec.Desktop.Services;

// ADR-091 §10: katalog kopii instalacji na jednym komputerze. Okno sieciowe go nie ma (null) — tam kopie leżą na serwerze
// i klient nie zna ich ścieżek. Program tylko otwiera katalog; kopie tworzy, sprawdza i usuwa wyłącznie usługa Operations.
public sealed class LocalBackups(string root)
{
    // Ta sama nazwa co BackupImportScanner.ImportFolder w usłudze Operations.
    public const string ImportFolderName = "_import";
    private const string ManifestPattern = "*.manifest.json";

    public string Root { get; } = Path.GetFullPath(root);

    // Katalog kopii firmy ma nazwę jej bazy, której użytkownik nie zna, więc wskazuje go opis kopii. Bez kopii — katalog wspólny.
    public string FolderOf(Guid companyId)
    {
        Directory.CreateDirectory(Root);
        return Directory.EnumerateDirectories(Root).Where(x => !Path.GetFileName(x).StartsWith('_'))
            .FirstOrDefault(x => Directory.EnumerateFiles(x, ManifestPattern).Any(file => CompanyOf(file) == companyId)) ?? Root;
    }

    public string ImportFolder() => Directory.CreateDirectory(Path.Combine(Root, ImportFolderName)).FullName;

    private static Guid? CompanyOf(string manifest)
    {
        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(manifest));
            return json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("companyId", out var id) && id.TryGetGuid(out var value) ? value : null;
        }
        // Uszkodzony albo właśnie zapisywany opis nie przeszkadza w otwarciu katalogu.
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException) { return null; }
    }
}
