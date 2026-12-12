using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Integrations;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

using static Vatowiec.Api.Endpoints.EndpointResults;

namespace Vatowiec.Api.Endpoints;

// ADR-065: wizualizacja PDF dokumentu generatorem MF (ADR-064). Dokument powiązany ze skrzynką KSeF — oryginał XML
// z KSeF z numerem i kodem QR; pozostałe — plik FA(3) zbudowany wyłącznie z tabel dokumentów (KsefFaWriter), z numerem
// KSeF z nagłówka dokumentu (jeśli jest), zawsze bez kodu QR i ze znakiem wodnym (DocumentPdfWatermarks). Dokument bez danych wymaganych przez FA(3) dostaje listę braków zamiast PDF. Nic nie zapisujemy.
internal static class DocumentPdfEndpoints
{
    public static void Map(RouteGroupBuilder root)
    {
        root.MapGet("/documents/{documentId:int}/pdf-check", Check);
        root.MapGet("/documents/{documentId:int}/pdf", Pdf);
    }

    private static async Task<IResult> Check(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        TimeProvider clock)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        var ct = http.RequestAborted;
        if (await Original(access.Context, documentId, ct) is { } original)
            return Results.Ok(new DocumentPdfCheck(documentId, true, DocumentPdfSources.Ksef, original.KsefNumber, []));
        if (await DocumentFaSource.Build(access.Context, documentId, clock.GetUtcNow(), ct) is not { } built)
            return Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
        return Results.Ok(new DocumentPdfCheck(documentId, built.Xml is not null, DocumentPdfSources.Document, await HeaderKsefNumber(access.Context, documentId, ct),
            [.. built.Problems]));
    }

    private static async Task<IResult> Pdf(Guid companyId, int documentId, HttpContext http, CompanyDatabaseResolver resolver, IWebHostEnvironment env,
        TimeProvider clock, IKsefPdfRenderer renderer)
    {
        await using var access = await DocumentEndpoints.Resolve(companyId, http, resolver, env, false);
        var ct = http.RequestAborted;
        if (await Original(access.Context, documentId, ct) is { } original)
        {
            http.Response.Headers[DocumentPdfSources.Header] = DocumentPdfSources.Ksef;
            return await KsefEndpoints.RenderOriginal(access.Context, original.Id, renderer, ct);
        }
        if (await DocumentFaSource.Build(access.Context, documentId, clock.GetUtcNow(), ct) is not { } built)
            return Error(404, "document_not_found", "Nie znaleziono dokumentu w tej firmie.");
        if (built.Xml is null)
            return Results.Json(new
            {
                code = "document_pdf_incomplete",
                message = "Dokument nie ma danych wymaganych przez wzór FA(3): " + string.Join("; ", built.Problems.Take(3)) +
                    (built.Problems.Count > 3 ? $" (i {built.Problems.Count - 3} więcej)." : ""),
                problems = built.Problems
            }, statusCode: 422);
        // Numer KSeF z nagłówka (np. z FakturaXL) — bez kodu QR: link weryfikacyjny zawiera skrót oryginalnego pliku
        // z KSeF, a plik zbudowany z tabel ma inne bajty, więc kod QR prowadziłby donikąd.
        var number = await HeaderKsefNumber(access.Context, documentId, ct);
        var result = await renderer.Render(new KsefPdfRequest(built.Xml, number, null, null, DocumentPdfWatermarks.For(number)), ct);
        if (result.NotInstalled)
            return Error(503, "ksef_pdf_unavailable", "Na serwerze nie zainstalowano generatora wizualizacji PDF (ksef-pdf.exe).");
        if (result.Pdf is null)
            return Error(422, "ksef_pdf_failed", "Nie udało się utworzyć wizualizacji PDF dokumentu: " + result.Error);
        http.Response.Headers[DocumentPdfSources.Header] = DocumentPdfSources.Document;
        return Results.File(result.Pdf, "application/pdf", $"dokument-{documentId}.pdf");
    }

    // Dokument pobrany z KSeF: powiązany ze skrzynką faktur, która ma oryginał XML (najnowsze powiązanie), albo — gdy
    // powiązania nie ma (np. dokument z FakturaXL) — faktura ze skrzynki o tym samym numerze KSeF co w nagłówku.
    private static async Task<OriginalInvoice?> Original(CompanyDbContext db, int documentId, CancellationToken ct)
    {
        var linked = await db.KsefInvoices.AsNoTracking().Where(x => x.DocumentId == documentId && x.Content != null).OrderByDescending(x => x.Id)
            .Select(x => new OriginalInvoice(x.Id, x.KsefNumber)).FirstOrDefaultAsync(ct);
        if (linked is not null || await HeaderKsefNumber(db, documentId, ct) is not { } number) return linked;
        return await db.KsefInvoices.AsNoTracking().Where(x => x.KsefNumber == number && x.Content != null).OrderByDescending(x => x.Id)
            .Select(x => new OriginalInvoice(x.Id, x.KsefNumber)).FirstOrDefaultAsync(ct);
    }

    private static async Task<string?> HeaderKsefNumber(CompanyDbContext db, int documentId, CancellationToken ct) =>
        await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => x.KsefNumber).SingleOrDefaultAsync(ct) is { } n && n.Trim().Length > 0
            ? n.Trim() : null;

    private sealed record OriginalInvoice(int Id, string KsefNumber);
}
