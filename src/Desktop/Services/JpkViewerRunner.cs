using System.Diagnostics;

namespace Vatowiec.Desktop.Services;

// Podgląd HTML pliku JPK programem właściciela JpkViewer (osobne repozytorium „Wizualizacja JPK”, MIT; decyzja
// właściciela 2026-12-11 — repozytoriów nie łączymy). Wywołanie: JpkViewer.exe /nie-otwieraj plik.xml — HTML powstaje
// obok XML pod tą samą nazwą (.html). Program szukany: VATOWIEC_JPKVIEWER, potem katalog programu\JpkViewer\JpkViewer.exe.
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
    // wywołaniu: o tym, że istniejący HTML jest podglądem tego pliku, nie świadczy ani jego nazwa, ani czas zapisu.
    public static async Task<string?> Render(string xmlPath, CancellationToken ct = default)
    {
        if (Executable() is not { } exe || !File.Exists(xmlPath)) return null;
        var start = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true };
        start.ArgumentList.Add("/nie-otwieraj");
        start.ArgumentList.Add(xmlPath);
        var html = Path.ChangeExtension(xmlPath, ".html");
        try { File.Delete(html); }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { return null; }
        try
        {
            using var process = Process.Start(start);
            if (process is null) return null;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(Timeout);
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException)
            {
                try { process.Kill(true); } catch (InvalidOperationException) { }
                return null;
            }
            return process.ExitCode == 0 && File.Exists(html) ? html : null;
        }
        catch (System.ComponentModel.Win32Exception) { return null; }
    }
}
