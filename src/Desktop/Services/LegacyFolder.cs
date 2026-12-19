using System.IO.Compression;
using Vatowiec.SharedContracts;

namespace Vatowiec.Desktop.Services;

// ADR-080 §5: katalog firmy starego VATowca → paczka ZIP. Z komputera wychodzą tylko tabele z listy LegacyTables — pliki kadrowo-płacowe
// i wszystkie inne zostają. Pliki otwieramy wyłącznie do odczytu, także gdy stary program jest uruchomiony.
public static class LegacyFolder
{
    public sealed record Package(string Name, byte[] Content, int Files);

    public static async Task<Package> Pack(string directory)
    {
        var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
        try
        {
            foreach (var path in Directory.EnumerateFiles(directory))
                if (LegacyTables.ByFileName(Path.GetFileName(path)) is { } table) files.TryAdd(table.Name, path);
            if (LegacyTables.All.Where(x => x.Required && !files.ContainsKey(x.Name)).Select(x => x.Name + LegacyTables.Extension).ToArray() is { Length: > 0 } missing)
                throw new LegacyFolderException(missing.Length == LegacyTables.All.Count(x => x.Required)
                    ? "W tym katalogu nie ma danych starego VATowca. Wskaż katalog jednej firmy — ten, w którym są pliki KD.DBF, RV.DBF i DK.DBF."
                    : $"W tym katalogu brakuje plików starego VATowca: {string.Join(", ", missing)}. Wskaż katalog jednej firmy.");
            using var target = new MemoryStream();
            using (var archive = new ZipArchive(target, ZipArchiveMode.Create, true))
                foreach (var (name, path) in files)
                {
                    await using var source = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    await using var entry = archive.CreateEntry(name + LegacyTables.Extension, CompressionLevel.Optimal).Open();
                    await source.CopyToAsync(entry);
                }
            if (target.Length > LegacyTables.MaxPackageBytes) throw new LegacyFolderException("Dane starego programu są za duże (po spakowaniu więcej niż 20 MB).");
            return new(Path.GetFileName(Path.TrimEndingDirectorySeparator(directory)), target.ToArray(), files.Count);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new LegacyFolderException("Nie można odczytać plików starego programu. Zamknij stary VATowiec i spróbuj ponownie.");
        }
    }
}

// Tekst dla użytkownika.
public sealed class LegacyFolderException(string message) : Exception(message);
