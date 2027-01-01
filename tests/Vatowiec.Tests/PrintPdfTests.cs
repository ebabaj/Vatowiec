using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Printing;
using Vatowiec.Desktop.Services;
using Vatowiec.Desktop.ViewModels;
using Vatowiec.SharedContracts;

namespace Vatowiec.Tests;

public sealed class PdfBrowserFactAttribute : FactAttribute
{
    public PdfBrowserFactAttribute()
    {
        if (PdfPrinter.Browser() is null) Skip = "Wymaga Microsoft Edge albo Google Chrome.";
    }
}

// ADR-111: wydruki zapisywane od razu jako PDF. Testy z przeglądarką używają tej z systemu; dane fikcyjne.
public sealed class PrintPdfTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 12, 14, 10, 30, 0, TimeSpan.Zero);
    private readonly string root = Path.Combine(Path.GetTempPath(), "vatowiec-pdf-" + Guid.NewGuid().ToString("N"));
    private readonly List<string> opened = [];

    public PrintPdfTests() => ReportFolders.DocumentsRootForTests.Value = root;

    public void Dispose()
    {
        ReportFolders.DocumentsRootForTests.Value = null;
        PdfPrinter.RendererForTests.Value = null;
        try { Directory.Delete(root, true); } catch (IOException) { }
    }

    // Rozmiary stron w punktach — po jednym na stronę.
    internal static (int Width, int Height)[] Pages(byte[] pdf)
    {
        Assert.Equal("%PDF-", Encoding.ASCII.GetString(pdf, 0, 5));
        return [.. Regex.Matches(Encoding.Latin1.GetString(pdf), @"/MediaBox\s*\[\s*0 0 ([\d.]+) ([\d.]+)\s*\]")
            .Select(x => ((int)Math.Round(double.Parse(x.Groups[1].Value, CultureInfo.InvariantCulture)), (int)Math.Round(double.Parse(x.Groups[2].Value, CultureInfo.InvariantCulture))))];
    }

    // Zaokrąglenia przeglądarki sięgają jednego punktu.
    private static void AssertSize((int Width, int Height) expected, (int Width, int Height) actual)
    {
        Assert.InRange(actual.Width, expected.Width - 1, expected.Width + 1);
        Assert.InRange(actual.Height, expected.Height - 1, expected.Height + 1);
    }

    [PdfBrowserFact]
    public async Task EveryPrintKind_BecomesPdfInPageSizeOfItsTemplate()
    {
        var shots = Environment.GetEnvironmentVariable("VATOWIEC_PDF_SHOTS");
        await Parallel.ForEachAsync(PrintKinds.All, new ParallelOptions { MaxDegreeOfParallelism = 4 }, async (kind, ct) =>
        {
            var html = await PrintEngine.Render(kind.DefaultTemplate, kind.Sample(Now), ct);
            var result = await PdfPrinter.Render(html);
            Assert.True(result is { Problem: null, Skipped: 0, Content: not null }, kind.Code + ": " + result.Problem);
            if (shots is not null) await File.WriteAllBytesAsync(Path.Combine(shots, kind.Code + ".pdf"), result.Content!, ct);
            var expected = html.Contains("landscape", StringComparison.Ordinal) ? (842, 595) : (595, 842);
            var pages = Pages(result.Content!);
            Assert.NotEmpty(pages);
            Assert.All(pages, x => AssertSize(expected, x));
            if (kind.Code == PrintKindCodes.Kpir) Assert.True(pages.Length >= 3); // strona tytułowa i dwie strony księgi; wysokie wiersze zajmują dalsze kartki
        });
    }

    // Własny szablon bez @page dostaje A4; obraz data: zostaje, a pliku z internetu program nie pobiera i to mówi.
    [PdfBrowserFact]
    public async Task OwnTemplate_DefaultsToA4_AndNeverUsesNetwork()
    {
        const string pixel = "data:image/png;base64,iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==";
        var local = await PdfPrinter.Render($"\uFEFF<html><body><img src=\"{pixel}\"><p>Zażółć gęślą jaźń</p></body></html>");
        Assert.Equal((null, 0), (local.Problem, local.Skipped));
        AssertSize((595, 842), Assert.Single(Pages(local.Content!)));

        var listener = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0);
        listener.Start();
        try
        {
            var remote = await PdfPrinter.Render($"<html><body><img src=\"http://127.0.0.1:{((System.Net.IPEndPoint)listener.LocalEndpoint).Port}/logo.png\"><p>x</p></body></html>");
            Assert.Equal((null, 1), (remote.Problem, remote.Skipped));
            Assert.False(listener.Pending());
        }
        finally { listener.Stop(); }
        Assert.Contains("data:", new PrintedFile("a.pdf", null, 1).Warning);
    }

    // ADR-111 §10: bez tego zgłoszenie „PDF nie działa” nie mówi, czy przeglądarka w ogóle się uruchomiła.
    [Theory]
    [InlineData(@"C:\x\msedge.exe", false, false, "Microsoft Edge na tym komputerze nie uruchomił się w tle")]
    [InlineData(@"C:\x\msedge.exe", true, false, "Microsoft Edge na tym komputerze nie utworzył pliku PDF")]
    [InlineData(@"C:\x\chrome.exe", false, true, "Google Chrome na tym komputerze nie uruchomił się w tle (VATowiec działa teraz jako administrator — zamknij go, uruchom zwykłym skrótem i zapisz wydruk jeszcze raz)")]
    public void Failure_SaysWhatStopped(string browser, bool started, bool elevated, string expected) => Assert.Equal(expected, PdfPrinter.Failure(browser, started, elevated));

    // Program, który kończy się od razu, i plik, którego nie ma: wynik z powodem (i zapasowy HTML), a nie nieoczekiwany błąd programu.
    [Theory]
    [InlineData("where.exe")]
    [InlineData("nie-ma-takiego-pliku.exe")]
    public async Task BrowserThatDoesNotStart_IsAProblem_NotAnError(string name)
    {
        var result = await PdfPrinter.Render(Path.Combine(Environment.SystemDirectory, name), "<p>x</p>");
        Assert.Null(result.Content);
        Assert.Contains("nie uruchomił się w tle", result.Problem);
    }

    // Granica wydruków VAT to 50 000 wierszy; ze znacznikami dostępności Edge odmawiał już 20 000 (ADR-111 §4).
    [PdfBrowserFact]
    public async Task LargePrint_IsWritten()
    {
        var html = new StringBuilder("<html><head><style>@page{size:A4 landscape;margin:8mm}td{border:1px solid #444;font:7pt Arial}.s{page-break-after:always}</style></head><body>");
        for (var page = 0; page < 200; page++)
        {
            html.Append("<div class=s><table>");
            for (var row = 0; row < 24; row++) html.Append("<tr>").Insert(html.Length, $"<td>{page}/{row}</td>", 18).Append("</tr>");
            html.Append("</table></div>");
        }
        var result = await PdfPrinter.Render(html.Append("</body></html>").ToString());
        Assert.Null(result.Problem);
        Assert.InRange(Pages(result.Content!).Length, 200, 201);
        Assert.True(result.Content!.Length < 5_000_000, $"{result.Content.Length} bajtów");
    }

    [Fact]
    public async Task Save_ReplacesPreviousPdf_KeepsItWhenBlocked_AndFallsBackToHtml()
    {
        PdfPrinter.RendererForTests.Value = _ => new([1]);
        var first = await PrintFiles.Save("Firma: Test", PrintFiles.KpirFolder, "KPiR_v1.2", "<p>x</p>");
        Assert.Equal(Path.Combine(root, "Firma_ Test", "Raporty", "KPiR", "KPiR_v1.2.pdf"), first.Path);
        Assert.Equal("", first.Warning);
        PdfPrinter.RendererForTests.Value = _ => new([2, 2]);
        Assert.Equal(first.Path, (await PrintFiles.Save("Firma: Test", PrintFiles.KpirFolder, "KPiR_v1.2", "<p>x</p>")).Path);
        Assert.Equal([2, 2], await File.ReadAllBytesAsync(first.Path));

        PdfPrinter.RendererForTests.Value = _ => new([3]);
        using (new FileStream(first.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
            Assert.Contains("otwarty w innym programie", (await Assert.ThrowsAsync<ArgumentException>(() => PrintFiles.Save("Firma: Test", PrintFiles.KpirFolder, "KPiR_v1.2", "<p>x</p>"))).Message);
        Assert.Equal([2, 2], await File.ReadAllBytesAsync(first.Path));

        PdfPrinter.RendererForTests.Value = _ => new(null, "na tym komputerze nie ma Microsoft Edge ani Google Chrome");
        var html = await PrintFiles.Save("Firma: Test", PrintFiles.KpirFolder, "KPiR_v1.2", "<p>x</p>");
        Assert.Equal((".html", "<p>x</p>"), (Path.GetExtension(html.Path), await File.ReadAllTextAsync(html.Path)));
        Assert.Contains("Zapisano HTML zamiast PDF, bo na tym komputerze nie ma", html.Warning);
        Assert.Equal(2, Directory.GetFiles(Path.GetDirectoryName(first.Path)!).Length); // bez plików tymczasowych
    }

    // Wydruk sam się nie otwiera; „Otwórz” jest przy komunikacie tylko tak długo, jak ten komunikat.
    [Fact]
    public async Task Print_ReportsPath_AndOpensOnlyOnRequest()
    {
        PdfPrinter.RendererForTests.Value = _ => new([1]);
        var model = await TableViewTests.Open(new PrintingApi { AdditionalPermissions = ["ViewDocuments", "EditDocuments"] });
        model.FileOpener = path => { opened.Add(path); return Task.CompletedTask; };
        await model.OpenKpir();
        Assert.False(model.CanOpenPrinted);
        async Task Print()
        {
            model.KpirOperations.Single(x => x.AutomationId == "KpirPrint").Command.Execute(null);
            for (var i = 0; i < 100 && (model.IsBusy || model.Message.Length == 0); i++) await Task.Delay(20);
        }
        await Print();
        Assert.StartsWith("Wydruk księgi zapisano w ", model.Message);
        Assert.Equal(MessageTone.Info, model.MessageTone);
        Assert.Empty(opened);
        Assert.True(model.CanOpenPrinted);
        var path = model.PrintedPath!;
        Assert.EndsWith(".pdf", path);
        await model.OpenPrinted();
        Assert.Equal([path], opened);
        File.Delete(path);
        await model.OpenPrinted();
        Assert.Contains("Nie znaleziono pliku", model.Message);
        Assert.False(model.CanOpenPrinted);

        PdfPrinter.RendererForTests.Value = _ => new(null, "Microsoft Edge na tym komputerze nie utworzył pliku PDF");
        await Print();
        Assert.Equal((MessageTone.Warning, true), (model.MessageTone, model.CanOpenPrinted));
        Assert.EndsWith(".html", model.PrintedPath);
        await model.Kpir!.Load();
        Assert.False(model.CanOpenPrinted);
        Assert.Single(opened);
    }

    [PdfBrowserFact]
    public async Task UpoPreview_IsOnePagePdf()
    {
        const string upo = "<Potwierdzenie xmlns='http://e-dokumenty.mf.gov.pl' wersjaSchemy='8-0E'><NazwaPodmiotuPrzyjmujacego>Ministerstwo Finansów</NazwaPodmiotuPrzyjmujacego><NumerReferencyjny>abc</NumerReferencyjny><NIP1>0000000000</NIP1></Potwierdzenie>";
        var result = await PdfPrinter.Render(JpkUpoHtml.Render(upo)!);
        AssertSize((595, 842), Assert.Single(Pages(result.Content!)));
        if (Environment.GetEnvironmentVariable("VATOWIEC_PDF_SHOTS") is { } shots) await File.WriteAllBytesAsync(Path.Combine(shots, "upo.pdf"), result.Content!);
    }

    internal sealed class PrintingApi : WorkspaceTestApi, IVatowiecApiClient
    {
        Task<string> IVatowiecApiClient.KpirPrint(Guid companyId, int from, int to) =>
            PrintEngine.Render(PrintKinds.Find(PrintKindCodes.Kpir)!.DefaultTemplate, PrintKinds.Find(PrintKindCodes.Kpir)!.Sample(Now), CancellationToken.None);
    }
}
