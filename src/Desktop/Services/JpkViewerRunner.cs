using System.Diagnostics;

namespace Vatowiec.Desktop.Services;

// Podgląd HTML pliku JPK programem właściciela JpkViewer (osobne repozytorium „Wizualizacja JPK”, MIT; decyzja
// właściciela 2026-12-11 — repozytoriów nie łączymy). Wywołanie: JpkViewer.exe /nie-otwieraj plik.xml — HTML powstaje
// obok XML pod tą samą nazwą (.html), a program przenosi go do katalogu podglądów (JpkPreviews). Program szukany: VATOWIEC_JPKVIEWER, potem katalog programu\JpkViewer\JpkViewer.exe.
public static class JpkViewerRunner
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(60);
    public static readonly AsyncLocal<string?> ExecutableForTests = new();

    public static string? Executable()
    {
        if (ExecutableForTests.Value is { } test) return File.Exists(test) ? test : null;
        foreach (var candidate in new[]
        {
            Environment.GetEnvironmentVariable("VATOWIEC_JPKVIEWER"),
            Path.Combine(ProgramDirectory.Path, "JpkViewer", "JpkViewer.exe")
        })
            if (!string.IsNullOrWhiteSpace(candidate) && File.Exists(candidate)) return candidate;
        return null;
    }

    // Zwraca ścieżkę HTML albo null (brak programu, błąd, przekroczony czas). Nie otwiera przeglądarki. Podgląd powstaje od nowa przy każdym
    // wywołaniu. JpkViewer zapisuje HTML obok XML, więc dostaje kopię w katalogu tymczasowym: plik użytkownika o tej samej nazwie
    // i poprzedni podgląd zostają nietknięte, dopóki nowy podgląd nie jest gotowy.
    public static async Task<string?> Render(string companyName, string xmlPath, CancellationToken ct = default)
    {
        if (Executable() is not { } exe || !File.Exists(xmlPath)) return null;
        var work = Path.Combine(Path.GetTempPath(), $"Vatowiec-podglad-{Guid.NewGuid():N}");
        try
        {
            Directory.CreateDirectory(work);
            var xml = await File.ReadAllBytesAsync(xmlPath, ct);
            var copy = Path.Combine(work, Path.GetFileName(xmlPath));
            await File.WriteAllBytesAsync(copy, xml, ct);
            CopyQuarter(xmlPath, work);
            var html = Path.ChangeExtension(copy, JpkPreviews.Extension);
            return await Run(exe, copy, ct) && File.Exists(html)
                ? await JpkPreviews.Save(companyName, xmlPath, xml, await File.ReadAllBytesAsync(html, ct), ct) : null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        finally
        {
            try { if (Directory.Exists(work)) Directory.Delete(work, true); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { }
        }
    }

    // Deklarację kwartalną JpkViewer porównuje z ewidencją pozostałych miesięcy, których szuka w katalogu pliku.
    private static void CopyQuarter(string xmlPath, string work)
    {
        if (!IsQuarterly(xmlPath)) return;
        foreach (var other in Directory.GetFiles(Path.GetDirectoryName(Path.GetFullPath(xmlPath))!, "*.xml"))
        {
            var target = Path.Combine(work, Path.GetFileName(other));
            try { if (!File.Exists(target) && IsQuarterly(other)) File.Copy(other, target); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { } // Tego miesiąca podgląd nie uwzględni i sam to napisze.
        }
    }

    // Kod formularza stoi w nagłówku, na początku pliku.
    private static bool IsQuarterly(string path)
    {
        using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete));
        var start = new char[8192];
        return new string(start, 0, reader.ReadBlock(start)).Contains("JPK_V7K", StringComparison.Ordinal);
    }

    private static async Task<bool> Run(string exe, string xmlPath, CancellationToken ct)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("/nie-otwieraj");
        start.ArgumentList.Add(xmlPath);
        try
        {
            using var process = Process.Start(start);
            if (process is null) return false;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); await process.WaitForExitAsync(CancellationToken.None); } catch (InvalidOperationException) { }
                return false;
            }
            return process.ExitCode == 0;
        }
        catch (System.ComponentModel.Win32Exception) { return false; }
    }
}
