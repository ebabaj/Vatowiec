using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-051 pkt 3.6: stan uzupełniania z GUS, którego nie ma w bazie — bieżące zadania i powód zatrzymania zna tylko
// kolejka w pamięci procesu API (VatRegisterGusQueue). Interfejs pozwala liczyć listę importów poza API.
public interface IVatRegisterGusState
{
    bool IsRunning(Guid companyId, int importId);
    string? StopReason(Guid companyId, int importId);
}

// Lista importów rejestru VAT z postępem uzupełniania z GUS (stabilizacja 3, §5.1 — przeniesione z VatRegisterEndpoints).
public static class VatRegisterImportList
{
    public static async Task<VatImportItem[]> Items(CompanyDbContext db, Guid companyId, IVatRegisterGusState gus, IQueryable<VatRegisterImport> query, CancellationToken ct)
    {
        var rows = await query.AsNoTracking().ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var states = await db.VatRegisterImportContractors.AsNoTracking().Where(x => ids.Contains(x.ImportId))
            .GroupBy(x => new { x.ImportId, x.GusStatus }).Select(x => new { x.Key.ImportId, x.Key.GusStatus, Count = x.Count() }).ToListAsync(ct);
        int Count(int id, string status) => states.Where(x => x.ImportId == id && x.GusStatus == status).Sum(x => x.Count);
        return [.. rows.Select(x => new VatImportItem(x.Id, x.Period, x.FormCode, x.Purpose, x.FileName, x.SystemName, x.CreatedAtUtc, x.ActorName,
            x.SaleRows, x.PurchaseRows, x.DocumentsCreated, x.ContractorsCreated, x.EnrichFromGus, x.ReplacedByImportId,
            new VatImportGusProgress(Count(x.Id, VatRegisterGusStatus.Pending), Count(x.Id, VatRegisterGusStatus.Done), Count(x.Id, VatRegisterGusStatus.NotFound),
                Count(x.Id, VatRegisterGusStatus.Failed), Count(x.Id, VatRegisterGusStatus.Skipped), gus.IsRunning(companyId, x.Id), gus.StopReason(companyId, x.Id),
                Count(x.Id, VatRegisterGusStatus.Choice)), x.DocumentsCompleted, x.DateFrom, x.DateTo))];
    }
}
