using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-088 §4.2–§4.3: puste pola kontrahenta we wpisach (kraj; w księdze też nazwa i adres) z karty kontrahenta na dzień dokumentu — na polecenie użytkownika.
// Tylko gdy wpis wskazuje tego samego kontrahenta co dokument: ten sam numer podatkowy, a bez numeru — ta sama nazwa. Wypełnionych pól nie zmienia,
// wpisów w zamkniętych miesiącach nie rusza. Blokada „Kpir”, audyt każdego wpisu, trwały wynik operacji.
public sealed class JpkCounterpartyFill(CompanyDbContext db, TimeProvider clock)
{
    private const string OperationKind = "JpkCounterpartyFill";
    private readonly TaxItemStore _store = new(db, clock);

    public async Task<JpkCounterpartyFillResult> Fill(JpkCounterpartyFillRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        static VatEntryException Invalid(string message, string field) => new(400, "validation_failed", message, new() { [field] = [message] });
        if (request is null || request.OperationId == Guid.Empty) throw Invalid("Brak klucza operacji.", "OperationId");
        if (request.Kind is not (JpkLedgerKinds.Kpir or JpkLedgerKinds.Revenue)) throw Invalid("Uzupełnienie dotyczy księgi albo ewidencji przychodów.", "Kind");
        if (request.From is not { } from || request.To is not { } to || from > to || from.Year != to.Year || from.Year is < 2000 or > 9998) throw Invalid("Podaj okres w jednym roku.", "From");
        var hash = TaxItemStore.Hash(request with { OperationId = Guid.Empty });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await _store.Replay<JpkCounterpartyFillResult>(OperationKind, request.OperationId, hash, actor, ct) is { } previous) return previous;
        var (first, last) = (TablePeriods.Of(from), TablePeriods.Of(to));
        var closed = (await db.ClosedPeriods.AsNoTracking().Where(x => x.Area == ClosedPeriodAreas.Pit && x.Period >= first && x.Period <= last)
            .Select(x => x.Period).ToListAsync(ct)).ToHashSet();
        var (filled, left, skipped) = request.Kind == JpkLedgerKinds.Kpir ? await Kpir(first, last, closed, actor, ct) : await Revenue(first, last, closed, actor, ct);
        var result = new JpkCounterpartyFillResult(filled, left, [.. skipped.Select(ClosedPeriodAreas.Month)]);
        _store.Remember(OperationKind, request.OperationId, hash, actor, result);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<(int Filled, int Left, SortedSet<int> Closed)> Kpir(int first, int last, HashSet<int> closed, VatEntryActor actor, CancellationToken ct)
    {
        var rows = await db.KpirEntries.Where(x => x.Period >= first && x.Period <= last
            && (x.CounterpartyTaxId != null || x.CounterpartyName != null || x.CounterpartyAddress != null)
            && (x.CounterpartyName == null || x.CounterpartyAddress == null || (x.CounterpartyTaxId != null && x.CounterpartyCountryCode == null))).ToListAsync(ct);
        var parties = await Parties([.. rows.Select(x => x.DocumentId)], ct);
        var skipped = new SortedSet<int>();
        int filled = 0, left = 0;
        foreach (var x in rows)
        {
            if (closed.Contains(x.Period)) { skipped.Add(x.Period); left++; continue; }
            var before = KpirEntryService.Snapshot(x);
            if (parties.GetValueOrDefault(x.DocumentId) is { } party && Same(party, x.CounterpartyTaxId, x.CounterpartyName))
            {
                if (x.CounterpartyTaxId is not null) x.CounterpartyCountryCode ??= KpirEntryCalculator.Country(party);
                x.CounterpartyName ??= TaxItemStore.Text(party.Name);
                x.CounterpartyAddress ??= TaxItemStore.Text(party.Address);
            }
            if (x.CounterpartyName is null || x.CounterpartyAddress is null || (x.CounterpartyTaxId is not null && x.CounterpartyCountryCode is null)) left++;
            if (KpirEntryService.Snapshot(x) is var after && after == before) continue;
            filled++;
            _store.Audit("KpirEntry", x.Id, actor, before, after);
        }
        return (filled, left, skipped);
    }

    private async Task<(int Filled, int Left, SortedSet<int> Closed)> Revenue(int first, int last, HashSet<int> closed, VatEntryActor actor, CancellationToken ct)
    {
        var rows = await db.RevenueEntries.Where(x => x.Period >= first && x.Period <= last && x.CounterpartyTaxId != null && x.CounterpartyCountryCode == null).ToListAsync(ct);
        var parties = await Parties([.. rows.Select(x => x.DocumentId).OfType<int>()], ct);
        var skipped = new SortedSet<int>();
        int filled = 0, left = 0;
        foreach (var x in rows)
        {
            if (closed.Contains(x.Period)) { skipped.Add(x.Period); left++; continue; }
            if (x.DocumentId is not { } id || parties.GetValueOrDefault(id) is not { } party || !Same(party, x.CounterpartyTaxId, null)
                || KpirEntryCalculator.Country(party) is not { } country) { left++; continue; }
            var before = RevenueEntryService.Snapshot(x);
            x.CounterpartyCountryCode = country;
            filled++;
            _store.Audit("RevenueEntry", x.Id, actor, before, RevenueEntryService.Snapshot(x));
        }
        return (filled, left, skipped);
    }

    private static bool Same(KpirCounterparty party, string? taxId, string? name) => string.IsNullOrWhiteSpace(taxId)
        ? !string.IsNullOrWhiteSpace(name) && string.Equals(JpkLedgerXml.Collapse(name), JpkLedgerXml.Collapse(party.Name), StringComparison.OrdinalIgnoreCase)
        : string.Equals(taxId.Trim(), KpirEntryCalculator.TaxId(party), StringComparison.Ordinal);

    // Strona przeciwna dokumentów na dzień ich wystawienia — ta sama reguła co propozycja wpisu (KpirEntryService.Source).
    private async Task<Dictionary<int, KpirCounterparty>> Parties(int[] documentIds, CancellationToken ct)
    {
        var result = new Dictionary<int, KpirCounterparty>();
        foreach (var chunk in documentIds.Distinct().Chunk(1000))
        {
            var rows = await (from d in db.Documents.AsNoTracking()
                              join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                              where chunk.Contains(d.Id) && k.Direction != DocumentDirection.Internal
                              select new
                              {
                                  d.Id,
                                  d.IssueDate,
                                  Party = (from p in db.DocumentParties
                                           join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                           where p.DocumentId == d.Id && r.Code == (k.Direction == DocumentDirection.Purchase ? "Seller" : "Buyer")
                                           orderby p.Id
                                           select (int?)p.ContractorId).FirstOrDefault()
                              }).ToListAsync(ct);
            var known = rows.Where(x => x.Party is not null).ToList();
            var views = await DocumentStore.PartyViews(db, known.Select(x => (x.Party!.Value, x.IssueDate)), ct);
            var kept = await KeptPartyNumbers.Read(db, known.Select(x => x.Id), ct);
            foreach (var x in known)
                if (views.GetValueOrDefault((x.Party!.Value, x.IssueDate)) is { } card && kept.Apply(x.Id, card) is var view) result[x.Id] = new(view.CountryCode, view.TaxId, view.VatEuId, view.Name, view.Address);
        }
        return result;
    }
}
