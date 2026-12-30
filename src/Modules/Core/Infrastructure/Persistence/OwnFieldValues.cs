using System.Text.Json;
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
    public const string AuditPrefix = "OwnFields:";
    public static string AuditType(string place) => AuditPrefix + place;

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    public static async Task<List<OwnRecordValue>> Read(CompanyDbContext db, string place, int[]? ids, CancellationToken ct)
    {
        if (ids is { Length: 0 }) return [];
        var column = OwnFieldRecords.Column(place);
        return [.. (await OwnFieldRecords.Of(db, place, ids).AsNoTracking().Select(x => new { Record = EF.Property<int?>(x, column)!.Value, x.Name, x.Amount, x.Text, x.Date }).ToListAsync(ct))
            .Select(x => new OwnRecordValue(x.Record, new(x.Name, x.Amount, x.Text, x.Date)))];
    }

    // Wartości porcji wierszy tabeli według rekordu — tylko gdy tabela pokazuje choć jedną kolumnę pola własnego.
    public static async Task<ILookup<int, OwnValue>> Rows(CompanyDbContext db, string place, IEnumerable<string> visible, IEnumerable<int> ids, CancellationToken ct) =>
        (visible.Any(OwnColumns.Is) ? await Read(db, place, [.. ids.Distinct()], ct) : []).ToLookup(x => x.RecordId, x => x.Value);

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
        var column = OwnFieldRecords.Column(place);
        foreach (var x in changes)
        {
            if (fields.FirstOrDefault(f => f.Place == place && f.Name == x.Name) is not { } field) throw Error(409, "own_field_missing", "Administrator ukrył albo zmienił to pole własne. Odśwież ekran.");
            if (x.Value is { } value && field.Problem(value) is { } problem) throw Error(400, "validation_failed", problem);
        }
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockOf(place), ct);
        if (await Closed(place, recordId, ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        // Pozycja dokumentu dostaje nowy numer przy każdym zapisie dokumentu, więc historia jej pól jest przy dokumencie.
        var line = place != OwnFieldPlaces.DocumentLine ? null
            : await db.DocumentLines.AsNoTracking().Where(x => x.Id == recordId)
                .Select(x => new { x.DocumentId, Ordinal = db.DocumentLines.Count(l => l.DocumentId == x.DocumentId && l.Id <= x.Id) }).SingleAsync(ct);
        var rows = await OwnFieldRecords.Of(db, place, [recordId]).ToListAsync(ct);
        string Snapshot()
        {
            var values = rows.OrderBy(x => x.Name, StringComparer.Ordinal).Select(Value).ToArray();
            return values.Length == 0 ? "[]" : line is null ? JsonSerializer.Serialize(values) : JsonSerializer.Serialize(new { Line = line.Ordinal, Values = values });
        }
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
                db.OwnFieldValues.Add(row).Property(column).CurrentValue = recordId;
                rows.Add(row);
            }
            (row.Amount, row.Text, row.Date) = (value.Amount, value.Text, value.Date);
        }
        if (Snapshot() is var after && after != before)
        {
            db.DocumentChanges.Add(new DocumentChange(AuditType(place), line?.DocumentId ?? recordId, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before == "[]" ? null : before, after));
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return await List(place, [recordId], ct);
    }

    // Ta sama blokada co przy zapisie samego rekordu, żeby zapis dokumentu albo wpisu nie rozminął się z wartością jego pola.
    private static string LockOf(string place) => place switch
    {
        OwnFieldPlaces.Document or OwnFieldPlaces.DocumentLine => "DocumentCreate",
        OwnFieldPlaces.VatEntry => VatEntryService.LockResource,
        OwnFieldPlaces.Product or OwnFieldPlaces.ProductGroup => "DocumentDictionaries",
        _ when OwnFieldPlaces.IsContractor(place) => "OwnFields",
        _ => KpirEntryService.LockResource
    };

    // Rekord musi istnieć, a wpis ewidencji należeć do otwartego miesiąca. Dokumentów i kartotek zamknięcie miesiąca nie blokuje.
    private async Task<string?> Closed(string place, int id, CancellationToken ct)
    {
        async Task<int?> Exists<T>(IQueryable<T> rows) => await rows.AnyAsync(ct) ? 0 : null;
        var period = place switch
        {
            OwnFieldPlaces.Kpir => await db.KpirEntries.Where(x => x.Id == id).Select(x => (int?)x.Period).SingleOrDefaultAsync(ct),
            OwnFieldPlaces.Revenue => await db.RevenueEntries.Where(x => x.Id == id).Select(x => (int?)x.Period).SingleOrDefaultAsync(ct),
            OwnFieldPlaces.VatEntry => await db.VatRegisterEntries.Where(x => x.Id == id).Select(x => (int?)x.Period).SingleOrDefaultAsync(ct),
            OwnFieldPlaces.Inventory => await db.KpirInventories.Where(x => x.Id == id).Select(x => (DateOnly?)x.Date).SingleOrDefaultAsync(ct) is { } date ? date.Year * 100 + date.Month : null,
            OwnFieldPlaces.Asset => await Exists(db.Assets.Where(x => x.Id == id)),
            OwnFieldPlaces.Contractor => await Exists(db.Contractors.Where(x => x.Id == id)),
            OwnFieldPlaces.Address => await Exists(db.ContractorAddresses.Where(x => x.Id == id)),
            OwnFieldPlaces.Contact => await Exists(db.ContractorContacts.Where(x => x.Id == id)),
            OwnFieldPlaces.BankAccount => await Exists(db.ContractorBankAccounts.Where(x => x.Id == id)),
            OwnFieldPlaces.Product => await Exists(db.Products.Where(x => x.Id == id)),
            OwnFieldPlaces.ProductGroup => await Exists(db.ProductGroups.Where(x => x.Id == id)),
            OwnFieldPlaces.Document => await Exists(db.Documents.Where(x => x.Id == id)),
            OwnFieldPlaces.DocumentLine => await Exists(db.DocumentLines.Where(x => x.Id == id)),
            _ => null
        };
        if (period is null) throw Error(404, "own_field_record_missing", "Nie ma już tego wpisu. Odśwież ekran.");
        return period == 0 ? null : await ClosedPeriodGuard.Problem(db, place == OwnFieldPlaces.VatEntry ? ClosedPeriodAreas.Vat : ClosedPeriodAreas.Pit, [period.Value], ct);
    }
}
