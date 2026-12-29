using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Imports;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-049 §7.4: faktura końcowa wskazuje rozliczane faktury zaliczkowe (powiązania ADV). Faktura podaje tylko numer albo numer KSeF zaliczki;
// jedyne miejsce, które dobiera do nich dokument z bazy firmy — od razu albo później, gdy zaliczka trafi do dokumentów.
// Kilka możliwości, inny wystawca albo nabywca, późniejsza data — program nie wybiera, zostaje sam numer.
public static class AdvanceLinks
{
    public const string Kind = "ADV", RecordType = "DocumentRelation";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>Zmiana powiązania w historii: osobny rodzaj zapisu, bo „Document” rozstrzyga, czy dokument poprawiono ręcznie.</summary>
    public delegate DocumentChange Audit(string recordType, int documentId, string before, string after);

    // Zaliczki wskazane przez zapisywane dokumenty; zmiana jest częścią zapisu dokumentu, więc bez osobnego wpisu historii.
    internal static Task Own(CompanyDbContext db, IReadOnlyCollection<int> documents, CancellationToken ct) =>
        Link(db, db.DocumentRelations.Where(x => documents.Contains(x.DocumentId)), null, ct);

    // Wcześniej zapisane faktury końcowe, które czekały na ten dokument.
    public static async Task Waiting(CompanyDbContext db, int documentId, Audit audit, CancellationToken ct)
    {
        var advance = await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => new { x.KsefNumber, x.NumberNormalized }).SingleOrDefaultAsync(ct);
        if (advance is null || advance.KsefNumber is null && advance.NumberNormalized is null) return;
        await Link(db, db.DocumentRelations.Where(x => x.DocumentId != documentId && (x.RelatedKsefNumber != null ? x.RelatedKsefNumber == advance.KsefNumber
            : x.RelatedNumber != null && x.RelatedNumber.Replace(" ", "").ToUpper() == advance.NumberNormalized)), audit, ct);
    }

    // Po imporcie: wszystkie czekające powiązania firmy.
    public static Task Waiting(CompanyDbContext db, Audit audit, CancellationToken ct) => Link(db, db.DocumentRelations, audit, ct);

    private static async Task Link(CompanyDbContext db, IQueryable<DocumentRelation> relations, Audit? audit, CancellationToken ct)
    {
        var open = await (from r in relations.AsNoTracking()
                          join k in db.DocumentRelationKinds on r.RelationKindId equals k.Id
                          join d in db.Documents on r.DocumentId equals d.Id
                          where k.Code == Kind && r.RelatedDocumentId == null && (r.RelatedNumber != null || r.RelatedKsefNumber != null)
                          orderby r.Id
                          select new
                          {
                              r.Id,
                              r.DocumentId,
                              r.RelatedNumber,
                              r.RelatedKsefNumber,
                              r.RelatedIssueDate,
                              d.AuthorContractorId,
                              d.IssueDate,
                              Direction = db.DocumentKinds.Where(x => x.Id == d.DocumentKindId).Select(x => x.Direction).FirstOrDefault()
                          }).ToListAsync(ct);
        if (open.Count == 0) return;
        var ksefs = open.Select(x => x.RelatedKsefNumber).OfType<string>().Distinct().ToList();
        var numbers = open.Where(x => x.RelatedKsefNumber is null).Select(x => FakturaXlMapping.Normalize(x.RelatedNumber)).Where(x => x.Length > 0).Distinct().ToList();
        var candidates = await (from d in db.Documents.AsNoTracking()
                                join k in db.DocumentKinds on d.DocumentKindId equals k.Id
                                where d.KsefNumber != null && ksefs.Contains(d.KsefNumber) || d.NumberNormalized != null && numbers.Contains(d.NumberNormalized)
                                select new { d.Id, d.KsefNumber, d.NumberNormalized, d.AuthorContractorId, d.IssueDate, k.Direction, k.InvoiceKind }).ToListAsync(ct);
        if (candidates.Count == 0) return;
        var ids = open.Select(x => x.DocumentId).Concat(candidates.Select(x => x.Id)).Distinct().ToList();
        var buyers = (await db.DocumentParties.AsNoTracking().Where(x => ids.Contains(x.DocumentId) && x.PartyRoleId == VatRegisterImporter.BuyerRole)
            .Select(x => new { x.DocumentId, x.ContractorId }).ToListAsync(ct)).ToLookup(x => x.DocumentId, x => x.ContractorId);
        // Treści faktury w trakcie wysyłki do KSeF nie zmienia się; powiązanie powstanie przy następnym zapisie albo imporcie.
        var locked = await KsefSubmissions.Locked(db, [.. open.Select(x => x.DocumentId).Distinct()], ct);
        foreach (var x in open.Where(x => !locked.Contains(x.DocumentId)))
        {
            var number = FakturaXlMapping.Normalize(x.RelatedNumber);
            var found = candidates.Where(c => c.Id != x.DocumentId && (x.RelatedKsefNumber is { } ksef ? c.KsefNumber == ksef
                : c.NumberNormalized == number && x.AuthorContractorId is { } author && c.AuthorContractorId == author && c.Direction == x.Direction &&
                    c.IssueDate <= x.IssueDate && (x.RelatedIssueDate is null || x.RelatedIssueDate == c.IssueDate) && c.InvoiceKind is null or "VAT" or "ZAL" &&
                    (!buyers[c.Id].Any() || !buyers[x.DocumentId].Any() || buyers[c.Id].Intersect(buyers[x.DocumentId]).Any()))).ToList();
            if (found is not [var advance]) continue;
            await db.DocumentRelations.Where(r => r.Id == x.Id && r.RelatedDocumentId == null).ExecuteUpdateAsync(u => u.SetProperty(r => r.RelatedDocumentId, (int?)advance.Id), ct);
            string State(int? related) => JsonSerializer.Serialize(new { relationId = x.Id, kind = Kind, x.RelatedNumber, x.RelatedKsefNumber, relatedDocumentId = related }, Json);
            if (audit is not null) db.DocumentChanges.Add(audit(RecordType, x.DocumentId, State(null), State(advance.Id)));
        }
        if (audit is not null) await db.SaveChangesAsync(ct);
    }

    // Zaliczki faktury końcowej do pokazania: to, co podaje faktura, a czego nie podaje — z powiązanego dokumentu albo z faktury o tym numerze
    // KSeF w skrzynce. Bez nich data i kwota zostają puste.
    public static async Task<DocumentAdvanceView[]> Views(CompanyDbContext db, int documentId, CancellationToken ct)
    {
        var rows = await (from r in db.DocumentRelations.AsNoTracking()
                          join k in db.DocumentRelationKinds on r.RelationKindId equals k.Id
                          where r.DocumentId == documentId && k.Code == Kind
                          orderby r.Id
                          select new { r.RelatedDocumentId, r.RelatedNumber, r.RelatedIssueDate, r.RelatedKsefNumber }).ToListAsync(ct);
        if (rows.Count == 0) return [];
        var ids = rows.Select(x => x.RelatedDocumentId).OfType<int>().Distinct().ToList();
        var documents = await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.Number, x.IssueDate, x.KsefNumber, x.TotalAmount, x.CurrencyCode }).ToDictionaryAsync(x => x.Id, ct);
        var ksefs = rows.Where(x => x.RelatedDocumentId is null).Select(x => x.RelatedKsefNumber).OfType<string>().Distinct().ToList();
        var inbox = ksefs.Count == 0 ? [] : (await db.KsefInvoices.AsNoTracking().Where(x => ksefs.Contains(x.KsefNumber))
            .Select(x => new { x.KsefNumber, x.InvoiceNumber, x.IssueDate, x.GrossAmount, x.Currency }).ToListAsync(ct))
            .GroupBy(x => x.KsefNumber, StringComparer.Ordinal).ToDictionary(x => x.Key, x => x.First(), StringComparer.Ordinal);
        return [.. rows.Select(x =>
        {
            if (x.RelatedDocumentId is { } id && documents.TryGetValue(id, out var d))
                return new DocumentAdvanceView(DocumentAdvanceSources.Document, x.RelatedNumber ?? d.Number, x.RelatedIssueDate ?? d.IssueDate, x.RelatedKsefNumber ?? d.KsefNumber, d.TotalAmount, d.CurrencyCode, id);
            return x.RelatedKsefNumber is { } ksef && inbox.TryGetValue(ksef, out var i)
                ? new DocumentAdvanceView(DocumentAdvanceSources.Ksef, x.RelatedNumber ?? i.InvoiceNumber, x.RelatedIssueDate ?? i.IssueDate, ksef, i.GrossAmount, i.Currency, null)
                : new DocumentAdvanceView(DocumentAdvanceSources.Missing, x.RelatedNumber, x.RelatedIssueDate, x.RelatedKsefNumber, null, null, null);
        })];
    }
}
