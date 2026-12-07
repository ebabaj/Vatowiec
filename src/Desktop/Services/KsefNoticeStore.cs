using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Vatowiec.Desktop.Services;

// ADR-068: data pierwszego pokazania zakończonej awarii/przerwy KSeF (klucz zdarzenia → dzień). Plik lokalny bez
// danych firm i bez sekretów; wpisy starsze niż 60 dni są usuwane. Błąd pliku = komunikat pokazany jak pierwszy raz.
public interface IKsefNoticeStore
{
    DateOnly? FirstShown(string key);
    void MarkShown(IEnumerable<string> keys, DateOnly day);
}

public sealed class MemoryKsefNoticeStore : IKsefNoticeStore
{
    private readonly Dictionary<string, DateOnly> days = new(StringComparer.Ordinal);
    public DateOnly? FirstShown(string key) => days.TryGetValue(key, out var day) ? day : null;
    public void MarkShown(IEnumerable<string> keys, DateOnly day) { foreach (var key in keys) days.TryAdd(key, day); }
}

public sealed class FileKsefNoticeStore(string? filePath = null) : IKsefNoticeStore
{
    private const int KeepDays = 60;
    private readonly string path = filePath ?? DefaultPath();
    private Dictionary<string, DateOnly>? days;

    private static string DefaultPath()
    {
        var directory = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.IsPathFullyQualified(directory) ? Path.Combine(directory, "Vatowiec", "Desktop", "ksef-notices.json") : "";
    }

    private static bool Expected(Exception e) => e is IOException or UnauthorizedAccessException or System.Security.SecurityException
        or JsonException or ArgumentException or NotSupportedException or FormatException;

    private Dictionary<string, DateOnly> Days()
    {
        if (days is not null) return days;
        days = new(StringComparer.Ordinal);
        try
        {
            if (Path.IsPathFullyQualified(path) && File.Exists(path) && new FileInfo(path).Length <= 65536)
                foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path)) ?? [])
                    if (key.Length <= 100) days[key] = DateOnly.ParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        catch (Exception e) when (Expected(e)) { days.Clear(); }
        return days;
    }

    public DateOnly? FirstShown(string key) => Days().TryGetValue(key, out var day) ? day : null;

    public void MarkShown(IEnumerable<string> keys, DateOnly day)
    {
        var all = Days();
        var changed = false;
        foreach (var key in keys) changed |= all.TryAdd(key, day);
        foreach (var old in all.Where(x => x.Value < day.AddDays(-KeepDays)).Select(x => x.Key).ToArray()) changed |= all.Remove(old);
        if (!changed || !Path.IsPathFullyQualified(path)) return;
        string? temporary = null;
        try
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(path))!;
            Directory.CreateDirectory(directory);
            temporary = Path.Combine(directory, "ksef-notices-" + Guid.NewGuid().ToString("N") + ".tmp");
            File.WriteAllText(temporary, JsonSerializer.Serialize(all.ToDictionary(x => x.Key, x => x.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture))), Encoding.UTF8);
            File.Move(temporary, path, overwrite: true);
        }
        catch (Exception e) when (Expected(e)) { /* Informacja pokazowa — brak zapisu pokaże ją ponownie. */ }
        finally
        {
            if (temporary != null)
                try { File.Delete(temporary); } catch (Exception e) when (Expected(e)) { /* plik tymczasowy */ }
        }
    }
}
