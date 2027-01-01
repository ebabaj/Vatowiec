using PuppeteerSharp;
using PuppeteerSharp.Media;

namespace Vatowiec.Desktop.Services;

// Content — gotowy PDF albo null z powodem (Problem). Skipped — ile obrazów i plików z internetu pominięto.
public sealed record PdfResult(byte[]? Content, string? Problem = null, int Skipped = 0);

// ADR-111: jedyne miejsce zamiany wydruku HTML na PDF. Robi to przeglądarka z systemu (Microsoft Edge, bez niej Google Chrome) uruchomiona bez okna:
// z pustym jednorazowym profilem, bez sieci i połączona potokiem — port na tym komputerze mógłby odczytać inny użytkownik serwera pulpitu zdalnego.
public static class PdfPrinter
{
    // 50 000 wierszy (granica wydruków VAT) zajmuje około 30 s.
    private const int TimeoutMilliseconds = 300_000;

    public static AsyncLocal<Func<string, PdfResult>?> RendererForTests { get; } = new();

    public static string? Browser() => new[]
    {
        In(Environment.SpecialFolder.ProgramFilesX86, @"Microsoft\Edge\Application\msedge.exe"),
        In(Environment.SpecialFolder.ProgramFiles, @"Microsoft\Edge\Application\msedge.exe"),
        In(Environment.SpecialFolder.ProgramFiles, @"Google\Chrome\Application\chrome.exe"),
        In(Environment.SpecialFolder.ProgramFilesX86, @"Google\Chrome\Application\chrome.exe"),
        In(Environment.SpecialFolder.LocalApplicationData, @"Google\Chrome\Application\chrome.exe")
    }.FirstOrDefault(File.Exists);

    public static async Task<PdfResult> Render(string html)
    {
        if (RendererForTests.Value is { } test) return test(html);
        return Browser() is { } browser ? await Render(browser, html) : new(null, "na tym komputerze nie ma Microsoft Edge ani Google Chrome");
    }

    public static async Task<PdfResult> Render(string browser, string html)
    {
        var started = false;
        // Osobny wątek: treść dużego wydruku to dziesiątki megabajtów.
        try { return await Task.Run(() => Render(browser, html, () => started = true)); }
        // ProcessException (przeglądarka się nie uruchomiła) nie dziedziczy po PuppeteerException.
        catch (Exception error) when (error is PuppeteerException or ProcessException or TimeoutException or IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
        {
            return new(null, Failure(browser, started, Environment.IsPrivilegedProcess));
        }
    }

    // ADR-111 §10: komunikat mówi, na czym stanęło. Edge uruchomiony jako administrator potrafi sam przełączyć się na zwykłe uprawnienia i gubi wtedy połączenie.
    public static string Failure(string browser, bool started, bool elevated) =>
        $"{(browser.EndsWith("msedge.exe", StringComparison.OrdinalIgnoreCase) ? "Microsoft Edge" : "Google Chrome")} na tym komputerze nie {(started ? "utworzył pliku PDF" : "uruchomił się w tle")}"
        + (elevated ? " (VATowiec działa teraz jako administrator — zamknij go, uruchom zwykłym skrótem i zapisz wydruk jeszcze raz)" : "");

    private static async Task<PdfResult> Render(string executable, string html, Action started)
    {
        await using var browser = await Puppeteer.LaunchAsync(new LaunchOptions
        {
            ExecutablePath = executable,
            Headless = true,
            Pipe = true,
            ProtocolTimeout = TimeoutMilliseconds
        });
        started();
        await using var page = await browser.NewPageAsync();
        await page.SetOfflineModeAsync(true);
        var skipped = 0;
        page.RequestFailed += (_, _) => Interlocked.Increment(ref skipped);
        await page.SetContentAsync(html.TrimStart('\uFEFF'), new SetContentOptions { Timeout = TimeoutMilliseconds });
        var content = await page.PdfDataAsync(new PdfOptions
        {
            // Rozmiar i marginesy podaje szablon (@page); te obowiązują, gdy ich nie podał.
            PreferCSSPageSize = true,
            Format = PaperFormat.A4,
            MarginOptions = new MarginOptions { Top = "10mm", Right = "10mm", Bottom = "10mm", Left = "10mm" },
            PrintBackground = true,
            // Ze znacznikami dostępności Edge odmawia bardzo dużych wydruków albo tworzy pliki po 100 MB (ADR-111 §4).
            Tagged = false,
            Outline = false,
            Timeout = TimeoutMilliseconds
        });
        return new(content, null, skipped);
    }

    private static string In(Environment.SpecialFolder folder, string path) => Path.Combine(Environment.GetFolderPath(folder), path);
}
