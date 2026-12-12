using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-067 §3.1: nabywca oznaczony w kartotece jako podmiot powiązany → serwer dopisuje do zapisywanego
// dokumentu sprzedaży opis TP (FA(3) „TP”, dalej JPK). Każda wartość opisu TP wpisana przez użytkownika
// (także „0”) ma pierwszeństwo. Dokumentów zapisanych wcześniej oznaczenie nie zmienia — tylko nowe zapisy.
public static class RelatedPartyMarker
{
    public const string Code = "TP";

    // Zwraca rodzaj opisu TP do dopisania albo null, gdy nie trzeba nic dopisywać.
    public static async Task<int?> Needed(CompanyDbContext db, int documentKindId, IEnumerable<(int Role, int ContractorId)> parties,
        IEnumerable<int> descriptionKindIds, CancellationToken ct)
    {
        var buyers = parties.Where(x => x.Role == VatRegisterImporter.BuyerRole).Select(x => x.ContractorId).Distinct().ToArray();
        if (buyers.Length == 0) return null;
        var direction = await db.DocumentKinds.AsNoTracking().Where(x => x.Id == documentKindId).Select(x => x.Direction).SingleOrDefaultAsync(ct);
        if (direction != DocumentDirection.Sale) return null;
        if (!await db.Contractors.AsNoTracking().AnyAsync(x => buyers.Contains(x.Id) && x.IsRelatedParty, ct)) return null;
        var kinds = await db.DocumentDescriptionKinds.AsNoTracking().Where(x => x.Code == Code || x.FaField == Code)
            .Select(x => new { x.Id, x.Code }).ToListAsync(ct);
        var present = descriptionKindIds.ToHashSet();
        if (kinds.Any(x => present.Contains(x.Id))) return null;
        return kinds.Where(x => x.Code == Code).Select(x => (int?)x.Id).FirstOrDefault() ?? kinds.Select(x => (int?)x.Id).FirstOrDefault();
    }

    public static DocumentDescriptionData Description(int kindId) => new(kindId, null, null, "1", null);

    public static async Task<DocumentData> Apply(CompanyDbContext db, DocumentData data, CancellationToken ct)
    {
        var kind = await Needed(db, data.Header.DocumentKindId, (data.Parties ?? []).Select(x => (x.PartyRoleId, x.ContractorId)),
            (data.Descriptions ?? []).Where(x => x.LineIndex is null).Select(x => x.DescriptionKindId), ct);
        return kind is { } k ? data with { Descriptions = [.. data.Descriptions ?? [], Description(k)] } : data;
    }

    // Dla zapisów, które tworzą tabele zależne same (import JPK_FA): sprawdza dokument już zapisany w transakcji.
    public static async Task ApplyStored(CompanyDbContext db, int documentId, CancellationToken ct)
    {
        var kindId = await db.Documents.Where(x => x.Id == documentId).Select(x => x.DocumentKindId).SingleAsync(ct);
        var parties = await db.DocumentParties.Where(x => x.DocumentId == documentId).Select(x => new { x.PartyRoleId, x.ContractorId }).ToListAsync(ct);
        var descriptions = await db.DocumentDescriptions.Where(x => x.DocumentId == documentId && x.DocumentLineId == null)
            .Select(x => x.DescriptionKindId).ToListAsync(ct);
        if (await Needed(db, kindId, parties.Select(x => (x.PartyRoleId, x.ContractorId)), descriptions, ct) is not { } kind) return;
        db.DocumentDescriptions.Add(new DocumentDescription { DocumentId = documentId, DescriptionKindId = kind, Value = "1" });
        await db.SaveChangesAsync(ct);
    }
}
