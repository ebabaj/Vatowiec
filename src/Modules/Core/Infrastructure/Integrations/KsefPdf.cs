using System.Diagnostics;
using Microsoft.Extensions.Options;

namespace Vatowiec.Core.Infrastructure.Integrations;

// ADR-064: wizualizacja PDF faktury z KSeF tworzona niezmienionym generatorem MF (ksef-pdf.exe, budowany
// skryptem tools/ksef-pdf/Build-KsefPdf.ps1). Osobny proces: XML na standardowym wejściu, PDF na wyjściu,
// bez sieci i bez plików tymczasowych. Treści faktury ani komunikatów generatora nie zapisujemy w logach.
public sealed class KsefPdfOptions
{
    public const string Section = "KsefPdf";
    // Pusta ścieżka = ksef-pdf\ksef-pdf.exe obok programu serwera.
    public string? ExecutablePath { get; set; }
    public int TimeoutSeconds { get; set; } = 30;
    public int MaxConcurrency { get; set; } = 2;
}

// Link KOD I tylko dla oryginału z KSeF. Dokument zbudowany z tabel (ADR-065): najwyżej numer KSeF z dokumentu
// i zawsze znak wodny (DocumentPdfWatermarks).
public sealed record KsefPdfRequest(byte[] Xml, string? KsefNumber, string? VerificationUrl, string? AcquisitionDate, string? Watermark = null);

public sealed record KsefPdfResult(byte[]? Pdf, bool NotInstalled = false, string? Error = null)
{
    public static readonly KsefPdfResult Missing = new(null, true);
    public static KsefPdfResult Failed(string error) => new(null, false, error);
}

public interface IKsefPdfRenderer
{
    Task<KsefPdfResult> Render(KsefPdfRequest request, CancellationToken ct);
}

public sealed class KsefPdfRenderer(IOptions<KsefPdfOptions> options) : IKsefPdfRenderer
{
    private const int MaxErrorLength = 500;
    private readonly KsefPdfOptions settings = options.Value;
    private readonly SemaphoreSlim gate = new(Math.Max(1, options.Value.MaxConcurrency));

    public string ExecutablePath => settings.ExecutablePath is { Length: > 0 } path
        ? Path.GetFullPath(path, AppContext.BaseDirectory)
        : Path.Combine(AppContext.BaseDirectory, "ksef-pdf", "ksef-pdf.exe");

    public async Task<KsefPdfResult> Render(KsefPdfRequest request, CancellationToken ct)
    {
        var exe = ExecutablePath;
        if (!File.Exists(exe)) return KsefPdfResult.Missing;
        await gate.WaitAsync(ct);
        try { return await Run(exe, request, ct); }
        finally { gate.Release(); }
    }

    private async Task<KsefPdfResult> Run(string exe, KsefPdfRequest request, CancellationToken ct)
    {
        var start = new ProcessStartInfo(exe)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            WorkingDirectory = Path.GetDirectoryName(exe)!
        };
        if (request.KsefNumber is { Length: > 0 } number) { start.ArgumentList.Add("--ksef-number"); start.ArgumentList.Add(number); }
        if (request.VerificationUrl is { Length: > 0 } url) { start.ArgumentList.Add("--qr-url"); start.ArgumentList.Add(url); }
        start.ArgumentList.Add("--creator"); start.ArgumentList.Add("VATowiec");
        if (request.AcquisitionDate is { Length: > 0 } acquired) { start.ArgumentList.Add("--acquisition-date"); start.ArgumentList.Add(acquired); }
        if (request.Watermark is { Length: > 0 } watermark) { start.ArgumentList.Add("--watermark"); start.ArgumentList.Add(watermark); }
        start.Environment.Remove("NODE_OPTIONS");

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, settings.TimeoutSeconds)));
        using var process = Process.Start(start) ?? throw new InvalidOperationException("Nie uruchomiono generatora PDF.");
        using var output = new MemoryStream();
        try
        {
            var copy = process.StandardOutput.BaseStream.CopyToAsync(output, timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.StandardInput.BaseStream.WriteAsync(request.Xml, timeout.Token);
                process.StandardInput.Close();
            }
            catch (IOException) { } // generator zakończył się przed odczytem wejścia — powód poda kod wyjścia
            await Task.WhenAll(copy, error);
            await process.WaitForExitAsync(timeout.Token);
            if (process.ExitCode != 0) return KsefPdfResult.Failed(FirstLine(await error));
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { }
            ct.ThrowIfCancellationRequested();
            return KsefPdfResult.Failed($"generator nie skończył pracy w ciągu {settings.TimeoutSeconds} s.");
        }
        var pdf = output.ToArray();
        return pdf.AsSpan().StartsWith("%PDF-"u8) ? new KsefPdfResult(pdf) : KsefPdfResult.Failed("generator nie zwrócił pliku PDF.");
    }

    private static string FirstLine(string text)
    {
        var line = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault() ?? "";
        line = line.Length > MaxErrorLength ? line[..MaxErrorLength] : line;
        return line.Length > 0 ? line : "generator zakończył się błędem.";
    }
}
