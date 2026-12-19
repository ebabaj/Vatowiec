using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-089 §5: wartości pól własnych dla pliku JPK — tylko pól użytych w definicji. Pole bez wartości zostaje puste; o tym, co wtedy, decyduje definicja.
public sealed class OwnFieldValues(CompanyDbContext db, IReadOnlyList<OwnField> fields, JpkDefinition definition)
{
    private const int Batch = 2000;

    public static OwnField[] Used(JpkDefinition definition, IReadOnlyList<OwnField> fields, string place)
    {
        var words = JpkDefinitionAreas.Words(definition);
        return [.. fields.Where(x => x.Place == place && words.Contains(JpkDataCatalog.OwnName(x)))];
    }

    private static Dictionary<string, object?> Values(IEnumerable<OwnField> fields, IReadOnlyCollection<OwnValue> values) =>
        fields.ToDictionary(JpkDataCatalog.OwnName, x => values.FirstOrDefault(v => v.Name == x.Name)?.Value(x.Kind), StringComparer.Ordinal);

    public Dictionary<string, object?> File(OwnValue[]? values) => Values(Used(definition, fields, OwnFieldPlaces.File), values ?? []);

    private async Task<Func<int, IReadOnlyDictionary<string, object?>?>> Read(string place, int[] ids, CancellationToken ct)
    {
        var used = Used(definition, fields, place);
        if (used.Length == 0) return _ => null;
        var found = new List<OwnRecordValue>();
        foreach (var part in ids.Distinct().Chunk(Batch)) found.AddRange(await OwnFieldService.Read(db, place, part, ct));
        var values = found.ToLookup(x => x.RecordId, x => x.Value);
        return id => Values(used, [.. values[id]]);
    }

    public Task<Func<int, IReadOnlyDictionary<string, object?>?>> Assets(int[] ids, CancellationToken ct) => Read(OwnFieldPlaces.Asset, ids, ct);

    public Task<Func<int, IReadOnlyDictionary<string, object?>?>> Contractors(int[] ids, CancellationToken ct) => Read(OwnFieldPlaces.Contractor, ids, ct);

    // Wpisy księgi albo ewidencji przychodów: pola wpisu i pola kontrahenta z jego dokumentu (sprzedawca przy zakupie, nabywca przy sprzedaży).
    public async Task<Func<int, IReadOnlyDictionary<string, object?>?>> Entries(string place, (int EntryId, int? DocumentId)[] entries, CancellationToken ct)
    {
        var own = await Read(place, [.. entries.Select(x => x.EntryId)], ct);
        if (Used(definition, fields, OwnFieldPlaces.Contractor).Length == 0) return own;
        var parties = new Dictionary<int, int>();
        foreach (var part in entries.Select(x => x.DocumentId).OfType<int>().Distinct().Chunk(Batch))
        {
            var found = await (from d in db.Documents.AsNoTracking()
                               where part.Contains(d.Id)
                               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                               join p in db.DocumentParties.AsNoTracking() on d.Id equals p.DocumentId
                               join role in db.DocumentPartyRoles.AsNoTracking() on p.PartyRoleId equals role.Id
                               where role.Code == (k.Direction == "Purchase" ? "Seller" : "Buyer")
                               orderby p.Id
                               select new { p.DocumentId, p.ContractorId }).ToListAsync(ct);
            foreach (var x in found) if (x.ContractorId is { } contractor) parties.TryAdd(x.DocumentId, contractor);
        }
        var contractors = await Contractors([.. parties.Values], ct);
        var documents = entries.Where(x => x.DocumentId is not null).DistinctBy(x => x.EntryId).ToDictionary(x => x.EntryId, x => x.DocumentId!.Value);
        return id =>
        {
            var values = new Dictionary<string, object?>(own(id) ?? new Dictionary<string, object?>(), StringComparer.Ordinal);
            // Wpis bez dokumentu nie ma kontrahenta z kartoteki — pola kontrahenta są puste.
            foreach (var (name, value) in contractors(documents.TryGetValue(id, out var document) && parties.TryGetValue(document, out var contractor) ? contractor : -1)!) values[name] = value;
            return values;
        };
    }
}

// Odczyt i zapis wartości pól własnych przy rekordach firmy. Zapis atomowo z audytem (audit.DocumentChanges, RecordType „OwnFields:<miejsce>”);
// wpisów z zamkniętego miesiąca podatku dochodowego się nie zmienia.
public sealed class OwnFieldService(CompanyDbContext db, IReadOnlyList<OwnField> fields, TimeProvider clock)
{
    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    private static IQueryable<OwnFieldValue> Of(CompanyDbContext db, string place) => place switch
    {
        OwnFieldPlaces.Kpir => db.OwnFieldValues.Where(x => x.KpirEntryId != null),
        OwnFieldPlaces.Revenue => db.OwnFieldValues.Where(x => x.RevenueEntryId != null),
        OwnFieldPlaces.Asset => db.OwnFieldValues.Where(x => x.AssetId != null),
        OwnFieldPlaces.Contractor => db.OwnFieldValues.Where(x => x.ContractorId != null),
        _ => throw Error(400, "validation_failed", "Nie ma takiego miejsca pól własnych.")
    };

    public static async Task<List<OwnRecordValue>> Read(CompanyDbContext db, string place, int[]? ids, CancellationToken ct)
    {
        var query = Of(db, place).AsNoTracking();
        if (ids is not null)
            query = place switch
            {
                OwnFieldPlaces.Kpir => query.Where(x => ids.Contains(x.KpirEntryId!.Value)),
                OwnFieldPlaces.Revenue => query.Where(x => ids.Contains(x.RevenueEntryId!.Value)),
                OwnFieldPlaces.Asset => query.Where(x => ids.Contains(x.AssetId!.Value)),
                _ => query.Where(x => ids.Contains(x.ContractorId!.Value))
            };
        return [.. (await query.ToListAsync(ct)).Select(x => new OwnRecordValue((x.KpirEntryId ?? x.RevenueEntryId ?? x.AssetId ?? x.ContractorId)!.Value, Value(x)))];
    }

    private static OwnValue Value(OwnFieldValue x) => new(x.Name, x.Amount, x.Text, x.Date);

    public async Task<OwnFieldsResponse> List(string place, int[]? ids, CancellationToken ct)
    {
        var mine = fields.Where(x => x.Place == place).ToArray();
        var names = mine.Select(x => x.Name).ToHashSet(StringComparer.Ordinal);
        return new(mine, mine.Length == 0 ? [] : [.. (await Read(db, place, ids, ct)).Where(x => names.Contains(x.Value.Name))]);
    }

    public async Task<OwnFieldsResponse> Save(string place, int recordId, OwnValuesRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Changes is not { Length: > 0 and <= 200 } changes) throw Error(400, "validation_failed", "Brak zmian pól własnych.");
        _ = Of(db, place);
        foreach (var x in changes)
        {
            if (fields.FirstOrDefault(f => f.Place == place && f.Name == x.Name) is not { } field) throw Error(409, "own_field_missing", "Administrator ukrył albo zmienił to pole własne. Odśwież ekran.");
            if (x.Value is { } value && field.Problem(value) is { } problem) throw Error(400, "validation_failed", problem);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, place == OwnFieldPlaces.Contractor ? "OwnFields" : "Kpir", ct);
        var period = place switch
        {
            OwnFieldPlaces.Kpir => await db.KpirEntries.Where(x => x.Id == recordId).Select(x => (int?)x.Period).SingleOrDefaultAsync(ct),
            OwnFieldPlaces.Revenue => await db.RevenueEntries.Where(x => x.Id == recordId).Select(x => (int?)x.Period).SingleOrDefaultAsync(ct),
            OwnFieldPlaces.Asset => await db.Assets.AnyAsync(x => x.Id == recordId, ct) ? 0 : null,
            _ => await db.Contractors.AnyAsync(x => x.Id == recordId, ct) ? 0 : null
        };
        if (period is null) throw Error(404, "own_field_record_missing", "Nie ma już tego wpisu. Odśwież ekran.");
        if (period > 0 && await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [period.Value], ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        var rows = await (place switch
        {
            OwnFieldPlaces.Kpir => db.OwnFieldValues.Where(x => x.KpirEntryId == recordId),
            OwnFieldPlaces.Revenue => db.OwnFieldValues.Where(x => x.RevenueEntryId == recordId),
            OwnFieldPlaces.Asset => db.OwnFieldValues.Where(x => x.AssetId == recordId),
            _ => db.OwnFieldValues.Where(x => x.ContractorId == recordId)
        }).ToListAsync(ct);
        string Snapshot() => System.Text.Json.JsonSerializer.Serialize(rows.OrderBy(x => x.Name, StringComparer.Ordinal).Select(Value));
        var before = Snapshot();
        foreach (var x in changes)
        {
            var row = rows.Find(v => v.Name == x.Name);
            var current = row is null ? null : Value(row);
            var value = x.Value is { IsEmpty: false } given ? given with { Text = given.Text?.Trim() } : null;
            if (current is null ? value is null : current.Same(value)) continue;
            var seen = x.Seen is { IsEmpty: false } known ? known : null;
            if (current is null ? seen is not null : !current.Same(seen))
                throw Error(409, "own_field_conflict", $"Ktoś zmienił w tym czasie pole „{fields.First(f => f.Place == place && f.Name == x.Name).Label}”. Odśwież ekran.");
            if (value is null) { db.OwnFieldValues.Remove(row!); rows.Remove(row!); continue; }
            if (row is null)
            {
                row = new OwnFieldValue { Name = x.Name };
                switch (place)
                {
                    case OwnFieldPlaces.Kpir: row.KpirEntryId = recordId; break;
                    case OwnFieldPlaces.Revenue: row.RevenueEntryId = recordId; break;
                    case OwnFieldPlaces.Asset: row.AssetId = recordId; break;
                    default: row.ContractorId = recordId; break;
                }
                db.OwnFieldValues.Add(row);
                rows.Add(row);
            }
            (row.Amount, row.Text, row.Date) = (value.Amount, value.Text, value.Date);
        }
        if (Snapshot() is var after && after != before)
        {
            db.DocumentChanges.Add(new DocumentChange("OwnFields:" + place, recordId, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before == "[]" ? null : before, after));
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return await List(place, [recordId], ct);
    }
}
