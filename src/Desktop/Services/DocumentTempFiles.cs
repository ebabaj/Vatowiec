using System.Diagnostics;
using System.Globalization;

namespace Vatowiec.Desktop.Services;

// ADR-064: wizualizacje PDF zawierają dane firmy, więc w katalogu tymczasowym leżą tylko na czas pracy.
// Każde uruchomienie programu ma własny katalog %TEMP%\Vatowiec\KSeF\{PID} (dwa okna VATowca nie
// usuwają sobie plików). Usuwamy go przy wylogowaniu, zmianie firmy, wygaśnięciu sesji i zamknięciu
// programu; przy starcie także katalogi po programach, które już nie działają (np. po awarii).
// Plik otwarty w przeglądarce PDF bywa zablokowany — zostanie usunięty przy następnym sprzątaniu.
// ADR-093: pliki każdej firmy są w osobnym podkatalogu, więc zmiana firmy w jednym oknie nie usuwa plików drugiego okna.
// Parametr root i RootForTests służą wyłącznie testom: RootForTests obowiązuje tylko w przebiegu (async) testu,
// który go ustawił, więc równoległe testy nie sprzątają sobie nawzajem plików.
public static class DocumentTempFiles
{
    public static AsyncLocal<string?> RootForTests { get; } = new();
    public static string DefaultRoot => RootForTests.Value ?? Path.Combine(Path.GetTempPath(), "Vatowiec", "KSeF");
    private static string Own(string? root, Guid? company = null)
    {
        var own = Path.Combine(root ?? DefaultRoot, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
        return company is { } id ? Path.Combine(own, id.ToString("N")) : own;
    }

    public static async Task<string> Write(string name, byte[] content, string? root = null, Guid? company = null)
    {
        var directory = Own(root, company);
        var safe = string.Concat(name.Select(c => char.IsAsciiLetterOrDigit(c) || c == '-' ? c : '_'));
        var path = Path.Combine(directory, safe + ".pdf");
        // Sprzątanie (np. zmiana firmy) może usunąć katalog między jego utworzeniem a zapisem — wtedy zakładamy go ponownie.
        for (var attempt = 1; ; attempt++)
        {
            Directory.CreateDirectory(directory);
            try { await File.WriteAllBytesAsync(path, content); return path; }
            catch (DirectoryNotFoundException) when (attempt < 3) { }
        }
    }

    public static void Clear(string? root = null, Guid? company = null) => Delete(Own(root, company));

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
            foreach (var inner in Directory.EnumerateDirectories(directory)) Delete(inner);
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
