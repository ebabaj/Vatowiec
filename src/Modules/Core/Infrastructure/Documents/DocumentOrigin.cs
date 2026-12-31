using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.30 (właściciel 2026-12-31): skąd pochodzi dokument. Jedyne miejsce tej reguły. Świadczy o tym historia zmian: importy znakują swoje zapisy
// przedrostkiem, a dokument z FakturaXL ma też powiązanie. Dokument zaimportowany można usunąć i pobrać ponownie, bo oryginał jest poza VATowcem.
public static class DocumentOrigin
{
    public static readonly string[] ImportPrefixes = ["ksef-", "fakturaxl-", "vat-import-", "jpk-", "legacy-"];

    public static bool IsImport(string? correlation) =>
        correlation is not null && ImportPrefixes.Any(p => correlation.StartsWith(p, StringComparison.Ordinal));

    /// <summary>Zapis w historii dokumentu. Import — zrobił go import, a nie użytkownik.</summary>
    public sealed record Change(DateTimeOffset At, string Correlation, bool Creation, bool Import);

    public static async Task<ILookup<int, Change>> History(CompanyDbContext db, IReadOnlyCollection<int> documents, CancellationToken ct)
    {
        var rows = await db.DocumentChanges.AsNoTracking().Where(x => x.RecordType == "Document" && documents.Contains(x.RecordId))
            .Select(x => new { x.RecordId, x.ActorId, x.OccurredAtUtc, x.CorrelationId, Creation = x.BeforeJson == null }).ToListAsync(ct);
        // Pierwsze importy (listopad 2026) nie znakowały historii: dokument założony w chwili importu tego samego użytkownika założył import.
        var imports = rows.Any(x => x.Creation && !IsImport(x.CorrelationId))
            ? await db.VatRegisterImports.AsNoTracking().Select(x => new { x.ActorId, x.CreatedAtUtc }).ToListAsync(ct) : [];
        return rows.OrderBy(x => x.OccurredAtUtc).ToLookup(x => x.RecordId, x => new Change(x.OccurredAtUtc, x.CorrelationId, x.Creation, IsImport(x.CorrelationId) ||
            x.Creation && imports.Any(i => i.ActorId == x.ActorId && (i.CreatedAtUtc - x.OccurredAtUtc).Duration() < TimeSpan.FromSeconds(3))));
    }

    public static async Task<bool> IsImported(CompanyDbContext db, int document, CancellationToken ct) =>
        await db.FakturaXlDocumentLinks.AsNoTracking().AnyAsync(x => x.DocumentId == document, ct) || (await History(db, [document], ct))[document].Any(x => x is { Creation: true, Import: true });
}
