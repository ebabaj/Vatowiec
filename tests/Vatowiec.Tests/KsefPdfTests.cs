using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;

namespace Vatowiec.Tests;

// Uruchamia zbudowany artifacts\ksef-pdf\ksef-pdf.exe (tools/ksef-pdf/Build-KsefPdf.ps1) na fikcyjnej fakturze.
public sealed class KsefPdfExeFactAttribute : FactAttribute
{
    public KsefPdfExeFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("VATOWIEC_KSEF_PDF") != "1")
            Skip = "Wymaga zbudowanego artifacts\\ksef-pdf\\ksef-pdf.exe i VATOWIEC_KSEF_PDF=1.";
    }
}

// ADR-064: wizualizacja PDF faktury z KSeF.
public sealed class KsefPdfTests
{
    [Fact]
    public void Link_FollowsMfExampleForEachEnvironment()
    {
        // Przykład z dokumentacji MF (kody-qr.md): NIP 1111111111, P_1 01-02-2026, skrót UtQp9…
        const string hash = "UtQp9Gpc51y-u3xApZjIjgkpZ01js-J8KflSPW8WzIE";
        Assert.Equal("https://qr-test.ksef.mf.gov.pl/invoice/1111111111/01-02-2026/" + hash,
            KsefVerificationLink.Build(KsefEnvironments.Test, "1111111111", new DateOnly(2026, 2, 1), hash));
        Assert.StartsWith("https://qr-demo.ksef.mf.gov.pl/invoice/", KsefVerificationLink.Build(KsefEnvironments.Demo, "1111111111", new DateOnly(2026, 2, 1), hash));
        Assert.StartsWith("https://qr.ksef.mf.gov.pl/invoice/", KsefVerificationLink.Build(KsefEnvironments.Production, "1111111111", new DateOnly(2026, 2, 1), hash));
        Assert.Throws<ArgumentOutOfRangeException>(() => KsefVerificationLink.BaseUrl("Inne"));
    }

    [Fact]
    public void Hash_IsSha256OfFileInBase64UrlWithoutPadding()
    {
        var content = KsefApiSqlTests.Fa("1111111111", "Dostawca fikcyjny", KsefTests.CompanyNip, "Firma fikcyjna", "FV 1/2099", "2099-01-05");
        var hash = KsefVerificationLink.Hash(content);
        Assert.Equal(43, hash.Length);
        Assert.DoesNotContain('=', hash);
        Assert.DoesNotContain('+', hash);
        Assert.DoesNotContain('/', hash);
        // Ten sam skrót co InvoiceHash w metadanych KSeF (Base64), tylko w alfabecie URL.
        Assert.Equal(Convert.ToBase64String(SHA256.HashData(content)).TrimEnd('=').Replace('+', '-').Replace('/', '_'), hash);
    }

    [Fact]
    public void ForInvoice_TakesSellerNipAndP1FromContentThenMetadata()
    {
        var content = KsefApiSqlTests.Fa("1111111111", "Dostawca fikcyjny", KsefTests.CompanyNip, "Firma fikcyjna", "FV 1/2099", "2099-01-05");
        Assert.Equal($"https://qr.ksef.mf.gov.pl/invoice/1111111111/05-01-2099/{KsefVerificationLink.Hash(content)}",
            KsefVerificationLink.ForInvoice(KsefEnvironments.Production, content, "9999999999", new DateOnly(2000, 1, 1)));
        var unreadable = "<Inny/>"u8.ToArray();
        Assert.Equal($"https://qr-test.ksef.mf.gov.pl/invoice/9999999999/01-01-2000/{KsefVerificationLink.Hash(unreadable)}",
            KsefVerificationLink.ForInvoice(KsefEnvironments.Test, unreadable, "9999999999", new DateOnly(2000, 1, 1)));
        Assert.Null(KsefVerificationLink.ForInvoice(KsefEnvironments.Test, unreadable, null, new DateOnly(2000, 1, 1)));
        Assert.Null(KsefVerificationLink.ForInvoice(KsefEnvironments.Test, unreadable, "9999999999", null));
    }

    [Fact]
    public async Task Renderer_ReportsMissingExecutable()
    {
        var renderer = new KsefPdfRenderer(Options.Create(new KsefPdfOptions { ExecutablePath = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "ksef-pdf.exe") }));
        var result = await renderer.Render(new KsefPdfRequest([1], "1", "https://qr.ksef.mf.gov.pl/invoice/x", null), CancellationToken.None);
        Assert.True(result.NotInstalled);
        Assert.Null(result.Pdf);
    }

    [Fact]
    public async Task TempFiles_AreOwnedPerProcessAndRemovedWithCompanyDataAndAfterCrash()
    {
        var root = Path.Combine(Path.GetTempPath(), "VatowiecTempFilesTest", Guid.NewGuid().ToString("N"));
        try
        {
            var path = await Vatowiec.Desktop.Services.DocumentTempFiles.Write("5260001246-20990105-0123456789AB-01", [1, 2], root);
            Assert.Equal(Path.Combine(root, Environment.ProcessId.ToString(), "5260001246-20990105-0123456789AB-01.pdf"), path);
            Assert.True(File.Exists(path));
            Vatowiec.Desktop.Services.DocumentTempFiles.Clear(root);
            Assert.False(Directory.Exists(Path.GetDirectoryName(path)));

            // Start programu: katalog nieistniejącego procesu (po awarii), luźny plik, katalog o obcej nazwie
            // i własny katalog bieżącego procesu — wszystko usuwane.
            var dead = Directory.CreateDirectory(Path.Combine(root, int.MaxValue.ToString())).FullName;
            File.WriteAllBytes(Path.Combine(dead, "x.pdf"), [1]);
            File.WriteAllBytes(Path.Combine(root, "stary.pdf"), [1]);
            Directory.CreateDirectory(Path.Combine(root, "obcy"));
            await Vatowiec.Desktop.Services.DocumentTempFiles.Write("inny", [1], root);
            Vatowiec.Desktop.Services.DocumentTempFiles.ClearAbandoned(root);
            Assert.Empty(Directory.EnumerateFileSystemEntries(root));
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    [KsefPdfExeFact]
    public async Task Renderer_BuildsPdfWithUnmodifiedMfGenerator()
    {
        var renderer = new KsefPdfRenderer(Options.Create(new KsefPdfOptions { ExecutablePath = Executable() }));
        var content = KsefApiSqlTests.Fa("1111111111", "Dostawca fikcyjny", KsefTests.CompanyNip, "Firma fikcyjna", "FV 1/2099", "2099-01-05");
        var link = KsefVerificationLink.ForInvoice(KsefEnvironments.Test, content, null, null)!;
        var result = await renderer.Render(new KsefPdfRequest(content, "1111111111-20990105-0123456789AB-01", link, "05.01.2099 10:00:00"), CancellationToken.None);
        Assert.Null(result.Error);
        Assert.True(result.Pdf!.AsSpan().StartsWith("%PDF-"u8));
        Assert.True(result.Pdf!.Length > 10_000);

        var wrong = await renderer.Render(new KsefPdfRequest("<Inny/>"u8.ToArray(), "1", link, null), CancellationToken.None);
        Assert.Null(wrong.Pdf);
        Assert.False(string.IsNullOrWhiteSpace(wrong.Error));
    }

    // ADR-065: wizualizacja dokumentu z tabel — plik FA(3) bez numeru KSeF i bez kodu QR.
    [KsefPdfExeFact]
    public async Task Renderer_BuildsPdfOfTableDocumentWithoutKsefNumber()
    {
        var renderer = new KsefPdfRenderer(Options.Create(new KsefPdfOptions { ExecutablePath = Executable() }));
        var built = KsefFaWriter.Build(KsefFaWriterTests.Sale(), KsefFaWriterTests.Dictionaries(), new DateTimeOffset(2026, 12, 7, 10, 0, 0, TimeSpan.Zero));
        Assert.Empty(built.Problems);
        var result = await renderer.Render(new KsefPdfRequest(built.Xml!, null, null, null), CancellationToken.None);
        Assert.Null(result.Error);
        Assert.True(result.Pdf!.AsSpan().StartsWith("%PDF-"u8));

        // Numer KSeF z nagłówka dokumentu bez linku KOD I (brak oryginału z KSeF) — numer w nagłówku, bez kodu QR,
        // znak wodny kopii.
        var numbered = await renderer.Render(new KsefPdfRequest(built.Xml!, "1111111111-20261130-0123456789AB-01", null, null,
            Vatowiec.SharedContracts.DocumentPdfWatermarks.NotOriginal), CancellationToken.None);
        Assert.Null(numbered.Error);
        Assert.True(numbered.Pdf!.AsSpan().StartsWith("%PDF-"u8));
        // Znak wodny wersji roboczej dokłada treść do strony.
        var draft = await renderer.Render(new KsefPdfRequest(built.Xml!, null, null, null, Vatowiec.SharedContracts.DocumentPdfWatermarks.Draft), CancellationToken.None);
        Assert.Null(draft.Error);
        Assert.True(draft.Pdf!.Length > result.Pdf!.Length);
        // Link bez numeru — odmowa nakładki.
        var linkOnly = await renderer.Render(new KsefPdfRequest(built.Xml!, null, "https://qr-test.ksef.mf.gov.pl/invoice/x", null), CancellationToken.None);
        Assert.Null(linkOnly.Pdf);
    }

    private static string Executable()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory != null; directory = directory.Parent)
        {
            var candidate = Path.Combine(directory.FullName, "artifacts", "ksef-pdf", "ksef-pdf.exe");
            if (File.Exists(candidate)) return candidate;
        }
        throw new FileNotFoundException("Nie znaleziono artifacts\\ksef-pdf\\ksef-pdf.exe — zbuduj go skryptem tools/ksef-pdf/Build-KsefPdf.ps1.");
    }
}
