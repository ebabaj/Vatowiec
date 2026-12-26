using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-092 §11.24: czy dokument jest w pliku JPK wysłanym do urzędu. O wysłaniu świadczy wyłącznie status w tabeli Deklaracje (plik odrzucony
// i wysłany na środowisko TEST się nie liczą). Sprzedaż — w którymkolwiek wysłanym pliku: usunąć jej nie wolno. Pozostałe dokumenty — tylko
// w ostatnim pliku miesiąca: wycofane z ewidencji i nieobecne w wysłanej korekcie można usunąć.
internal sealed class SentDocuments(CompanyDbContext db)
{
    private static readonly string[] Statuses = [DeclarationStatus.Sent, DeclarationStatus.Processing, DeclarationStatus.Accepted];

    private sealed record Row(int EntryId, int DocumentId, int Period, DateTimeOffset? From, DateTimeOffset? Until);
    private sealed record Withdrawn(int EntryId, int? DocumentId, int? Period, DateTimeOffset OccurredAtUtc);

    /// <summary>Dokumenty z wysłanego pliku i nazwa tego pliku, np. „JPK_V7M za 12.2026”.</summary>
    public async Task<Dictionary<int, string>> Find(int[] documentIds, CancellationToken ct)
    {
        var found = new Dictionary<int, string>();
        if (documentIds.Length == 0) return found;
        var files = await db.Declarations.AsNoTracking().Where(x => Statuses.Contains(x.Status) && (x.FormCode.StartsWith("JPK_V7") || x.FormCode.StartsWith("JPK_PKPIR") || x.FormCode.StartsWith("JPK_EWP")))
            .OrderByDescending(x => x.CreatedAtUtc).ThenByDescending(x => x.Id).Select(x => new { x.Id, x.FormCode, x.Period, x.PeriodFrom, x.PeriodTo, x.IsExternal, x.CreatedAtUtc }).ToArrayAsync(ct);
        if (files.Length == 0) return found;
        static int Month(DateOnly date) => date.Year * 100 + date.Month;
        foreach (var file in files.Where(x => !x.FormCode.StartsWith("JPK_V7", StringComparison.Ordinal) && x.PeriodFrom is not null && x.PeriodTo is not null))
        {
            var (from, to) = (Month(file.PeriodFrom!.Value), Month(file.PeriodTo!.Value));
            var book = file.FormCode.StartsWith("JPK_PKPIR", StringComparison.Ordinal)
                ? await db.KpirEntries.AsNoTracking().Where(x => documentIds.Contains(x.DocumentId) && x.Period >= from && x.Period <= to).Select(x => x.DocumentId).Distinct().ToArrayAsync(ct)
                : await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId != null && documentIds.Contains(x.DocumentId.Value) && x.Period >= from && x.Period <= to).Select(x => x.DocumentId!.Value).Distinct().ToArrayAsync(ct);
            foreach (var id in book) found.TryAdd(id, $"{file.FormCode} za {ClosedPeriodAreas.Month(from)}–{ClosedPeriodAreas.Month(to)}");
        }
        var vat = files.Where(x => x.FormCode.StartsWith("JPK_V7", StringComparison.Ordinal) && x.Period is not null).ToArray();
        if (vat.Length == 0) return found;
        var rows = await db.VatRegisterEntries.AsNoTracking().Where(x => documentIds.Contains(x.DocumentId) && x.ExportToJpk)
            .Select(x => new Row(x.Id, x.DocumentId, x.Period, x.ImportId == null ? x.CreatedAtUtc : null, null)).ToListAsync(ct);
        // Wiersze wycofane z ewidencji są już tylko w historii zmian.
        rows.AddRange((await db.Database.SqlQuery<Withdrawn>($"""
            SELECT [RecordId] AS [EntryId], TRY_CAST(JSON_VALUE([BeforeJson], '$.documentId') AS int) AS [DocumentId], TRY_CAST(JSON_VALUE([BeforeJson], '$.period') AS int) AS [Period], [OccurredAtUtc]
            FROM [audit].[DocumentChanges] WHERE [RecordType] = 'VatRegisterEntry' AND [AfterJson] IS NULL AND JSON_VALUE([BeforeJson], '$.exportToJpk') = N'true'
            """).Where(x => x.DocumentId != null && documentIds.Contains(x.DocumentId.Value)).ToArrayAsync(ct)).Where(x => x.Period is not null)
            .Select(x => new Row(x.EntryId, x.DocumentId!.Value, x.Period!.Value, null, x.OccurredAtUtc)));
        if (rows.Count == 0) return found;
        var sales = await (from d in db.Documents.AsNoTracking()
                           join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                           where documentIds.Contains(d.Id) && k.Direction == DocumentDirection.Sale
                           select d.Id).ToHashSetAsync(ct);
        int[] ids = [.. vat.Select(x => x.Id)], entries = [.. rows.Select(x => x.EntryId)];
        var listed = (await db.DeclarationEntries.AsNoTracking().Where(x => ids.Contains(x.DeclarationId) && entries.Contains(x.EntryId)).Select(x => new { x.DeclarationId, x.EntryId }).ToArrayAsync(ct))
            .Select(x => (x.DeclarationId, x.EntryId)).ToHashSet();
        var own = await db.DeclarationEntries.AsNoTracking().Where(x => ids.Contains(x.DeclarationId)).Select(x => x.DeclarationId).Distinct().ToHashSetAsync(ct);
        // Plik spoza programu nie ma spisanych wierszy: dokument w nim był, jeśli był w ewidencji miesiąca, gdy plik dopisano do tabeli.
        // Korekta samej części deklaracyjnej nie ma ewidencji i niczego tu nie zmienia.
        bool In(int file, DateTimeOffset added, int period, Row row) => own.Contains(file) ? listed.Contains((file, row.EntryId))
            : row.Period == period && (row.From is null || row.From <= added) && (row.Until is null || row.Until > added);
        foreach (var month in vat.Where(x => own.Contains(x.Id) || x.IsExternal).GroupBy(x => x.Period!.Value))
            foreach (var row in rows.Where(x => !found.ContainsKey(x.DocumentId)))
                if (month.Take(sales.Contains(row.DocumentId) ? int.MaxValue : 1).Any(x => In(x.Id, x.CreatedAtUtc, month.Key, row)))
                    found.TryAdd(row.DocumentId, $"{month.First().FormCode} za {ClosedPeriodAreas.Month(month.Key)}");
        return found;
    }
}
