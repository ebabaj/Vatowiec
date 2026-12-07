using System.Diagnostics;
using System.Globalization;

namespace Vatowiec.Desktop.Services;

// ADR-064: wizualizacje PDF zawierają dane firmy, więc w katalogu tymczasowym leżą tylko na czas pracy.
// Każde uruchomienie programu ma własny katalog %TEMP%\Vatowiec\KSeF\{PID} (dwa okna VATowca nie
// usuwają sobie plików). Usuwamy go przy wylogowaniu, zmianie firmy, wygaśnięciu sesji i zamknięciu
// programu; przy starcie także katalogi po programach, które już nie działają (np. po awarii).
// Plik otwarty w przeglądarce PDF bywa zablokowany — zostanie usunięty przy następnym sprzątaniu.
// Parametr root służy wyłącznie testom.
public static class DocumentTempFiles
{
    public static string DefaultRoot => Path.Combine(Path.GetTempPath(), "Vatowiec", "KSeF");
    private static string Own(string? root) => Path.Combine(root ?? DefaultRoot, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));

    public static async Task<string> Write(string name, byte[] content, string? root = null)
    {
        var directory = Own(root);
        Directory.CreateDirectory(directory);
        var safe = string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_'));
        var path = Path.Combine(directory, safe + ".pdf");
        await File.WriteAllBytesAsync(path, content);
        return path;
    }

    public static void Clear(string? root = null) => Delete(Own(root));

    public static void ClearAbandoned(string? root = null)
    {
        root ??= DefaultRoot;
        if (!Directory.Exists(root)) return;
        foreach (var file in Directory.EnumerateFiles(root)) DeleteFile(file);
        foreach (var directory in Directory.EnumerateDirectories(root))
            if (!int.TryParse(Path.GetFileName(directory), NumberStyles.None, CultureInfo.InvariantCulture, out var pid) ||
                pid == Environment.ProcessId || !IsRunningClient(pid)) Delete(directory);
    }

    private static bool IsRunningClient(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            using var current = Process.GetCurrentProcess();
            return process.ProcessName.Equals(current.ProcessName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException) { return false; }
        catch (InvalidOperationException) { return false; }
    }

    // Katalog może zniknąć w trakcie (równoległe sprzątanie, np. zmiana firmy i zamknięcie) — to nie jest błąd.
    private static void Delete(string directory)
    {
        try
        {
            foreach (var file in Directory.EnumerateFiles(directory)) DeleteFile(file);
            Directory.Delete(directory);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void DeleteFile(string file)
    {
        try { File.Delete(file); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
