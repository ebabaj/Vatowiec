using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// Opis jednego rodzaju danych podatnika: jak odczytać, sprawdzić i zapisać wiersz; Periods — miesiące sprawdzane w zamkniętych okresach.
internal sealed record TaxItemShape<TEntity, TDraft>(string Kind, DbSet<TEntity> Set, Func<TEntity, int> Id, Func<TEntity, byte[]> RowVersion, Func<TEntity, TDraft> Draft,
    Func<TDraft, int> Contact, Func<TDraft, Dictionary<string, string[]>> Validate, Action<TEntity, TDraft> Apply, Func<TDraft, int[]> Periods)
    where TEntity : class, ITrackedEntity, new() where TDraft : class;

internal sealed record TaxItemWritten<TDraft>(int Id, TDraft Value, string RowVersion);

// Wspólny zapis danych wpisywanych ręcznie do podatku dochodowego (ADR-084 zaliczki, ADR-085 ryczałt) i wspólny odczyt podatników,
// ustawień firmy i składek. Każdy zapis: blokada „Kpir”, wersja wiersza, zamknięte okresy PIT, audyt, trwały wynik dodania.
internal sealed class TaxItemStore(CompanyDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private sealed record Created(int Id);

    internal static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    internal static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));

    internal static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    internal static string Version(byte[] value) => Convert.ToBase64String(value);

    // Kwota do skrótu: 10 z obliczenia i 10,00 z bazy to ta sama kwota.
    internal static string? Amount(decimal? value) => value?.ToString("0.00", CultureInfo.InvariantCulture);

    // --- Odczyt wspólny ---

    public async Task<IncomeTaxOwner[]> Owners(CancellationToken ct) =>
        [.. (await db.ContractorContacts.AsNoTracking().Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).OrderBy(x => x.Id).ToListAsync(ct))
            .Select(x => new IncomeTaxOwner(x.Id, string.Join(" ", new[] { x.FirstName, x.Name }.Where(p => !string.IsNullOrWhiteSpace(p))),
                [.. x.OwnerTerms.OrderBy(t => t.FromPeriod).Select(t => new OwnerTaxTerms(t.FromPeriod, t.ShareNumerator, t.ShareDenominator, t.IncomeTaxForm, t.AdvancePayments))],
                x.TaxOfficeCode, x.TaxId))];

    public async Task<IncomeTaxFirmTerms[]> Firm(CancellationToken ct) =>
        [.. (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.IncomeTaxForm, x.AdvancePayments }).ToListAsync(ct))
            .Select(x => new IncomeTaxFirmTerms(x.Year * 100 + x.FromMonth, x.IncomeTaxForm, x.AdvancePayments))];

    public async Task<IncomeTaxOwnedContribution[]> Contributions(int year, CancellationToken ct)
    {
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        return [.. (await db.SocialContributions.AsNoTracking().Where(x => x.PaidOn >= from && x.PaidOn <= to)
                .Select(x => new { x.ContactId, x.PaidOn, x.Kind, x.Amount, x.Treatment }).ToListAsync(ct))
            .Select(x => new IncomeTaxOwnedContribution(x.ContactId, new(x.PaidOn, x.Kind, x.Amount, x.Treatment)))];
    }

    // Podatnik roku: wskazany albo pierwszy; null — firma nie ma kontaktu „Właściciel”.
    public static int? Taxpayer(int year, int? contactId, IncomeTaxOwner[] owners)
    {
        if (year is < 2001 or > 9998) throw new VatEntryException(400, "validation_failed", "Podaj rok RRRR.", new() { ["Year"] = ["Rok RRRR."] });
        if (contactId is { } wanted && owners.All(x => x.ContactId != wanted)) throw TaxpayerMissing();
        return contactId ?? owners.FirstOrDefault()?.ContactId;
    }

    internal static VatEntryException TaxpayerMissing() =>
        Error(404, "taxpayer_not_found", "Nie ma takiego podatnika. Odśwież ekran — kontakt „Właściciel” mógł się zmienić.");

    // Ostatni okres obliczenia: bieżący miesiąc albo dalszy, jeżeli są już w nim dane (np. rok przygotowywany z góry).
    public int LastPeriod(int year, IEnumerable<int> withData)
    {
        var today = PolishTime.Today(clock);
        return new[] { today.Year > year ? year * 100 + 12 : today.Year == year ? year * 100 + today.Month : 0 }.Concat(withData).Max();
    }

    public async Task<HashSet<int>> ClosedPeriods(int year, CancellationToken ct)
    {
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        return [.. await db.ClosedPeriods.AsNoTracking().Where(x => x.Area == ClosedPeriodAreas.Pit && x.Period >= january && x.Period <= december)
            .Select(x => x.Period).ToListAsync(ct)];
    }

    public async Task<Dictionary<int, string?>> DocumentNumbers(IEnumerable<int?> documentIds, CancellationToken ct)
    {
        var ids = documentIds.OfType<int>().Distinct().ToList();
        return ids.Count == 0 ? [] : await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
    }

    // --- Trwały wynik operacji i audyt ---

    public async Task<T?> Replay<T>(string kind, Guid operationId, string hash, VatEntryActor actor, CancellationToken ct) where T : class
    {
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == kind && x.OperationId == operationId, ct);
        if (previous is null) return null;
        return previous.RequestHash == hash ? JsonSerializer.Deserialize<T>(previous.ResponseJson, Json)
            : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
    }

    public void Remember(string kind, Guid operationId, string hash, VatEntryActor actor, object result) =>
        db.IdempotentOperations.Add(new IdempotentOperation(operationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(result, Json), kind));

    public void Audit(string kind, int id, VatEntryActor actor, string? before, string? after) =>
        db.DocumentChanges.Add(new DocumentChange(kind, id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, after));

    // --- Własne dane reguł podatkowych (ADR-086 §6): wspólne dla ryczałtu i zaliczek ---

    private static TaxOwnValueDraft Draft(TaxOwnValue x) => new(x.ContactId, x.Year, x.Month, x.Name, x.Amount, x.Notes);

    private TaxItemShape<TaxOwnValue, TaxOwnValueDraft> OwnShape => new("TaxOwnValue", db.TaxOwnValues, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId, x => x.Validate(),
        (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Year = (short)x.Year;
            row.Month = (byte?)x.Month;
            row.Name = x.Name!;
            row.Amount = x.Amount!.Value;
            row.Notes = Text(x.Notes);
        }, x => x.Month is { } month ? [x.Year * 100 + month] : []);

    public async Task<TaxOwnValueItem[]> OwnValues(int contactId, int year, CancellationToken ct) =>
        [.. (await db.TaxOwnValues.AsNoTracking().Where(x => x.ContactId == contactId && x.Year == year).OrderBy(x => x.Name).ThenBy(x => x.Month).ToListAsync(ct))
            .Select(x => new TaxOwnValueItem(x.Id, Draft(x), Version(x.RowVersion)))];

    public static TaxOwnAmount[] Amounts(IEnumerable<TaxOwnValueItem> items) => [.. items.Select(x => new TaxOwnAmount(x.Value.Name!, x.Value.Month, x.Value.Amount!.Value))];

    public async Task<TaxOwnValueItem> SaveOwn(int? id, IncomeTaxWriteRequest<TaxOwnValueDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await Write(OwnShape, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public Task DeleteOwn(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Remove(OwnShape, id, rowVersion, actor, ct);

    // Reguły okresów roku dla formy — bez powtórzeń, w kolejności okresów.
    public static TaxRuleSet[] Rules(TaxRuleBook book, string? form, int year) =>
        form is null ? [] : [.. Enumerable.Range(1, 12).Select(x => book.For(form, year * 100 + x)).OfType<TaxRuleSet>().Distinct()];

    public static string? Versions(TaxRuleSet[] rules) => rules.Length == 0 ? null : string.Join(", ", rules.Select(x => x.Version));

    public static string? Sources(TaxRuleSet[] rules) => rules.Length == 0 ? null : string.Join("; ", rules.Select(x => x.Source).Distinct());

    // --- Zapis wiersza ---

    public async Task<TaxItemWritten<TDraft>> Write<TEntity, TDraft>(TaxItemShape<TEntity, TDraft> shape, int? id, IncomeTaxWriteRequest<TDraft>? request,
        VatEntryActor actor, CancellationToken ct) where TEntity : class, ITrackedEntity, new() where TDraft : class
    {
        TaxItemWritten<TDraft> Result(TEntity entity) => new(shape.Id(entity), shape.Draft(entity), Version(shape.RowVersion(entity)));
        if (request?.Value is not { } draft) throw new VatEntryException(400, "validation_failed", "Brak danych.", new() { ["Value"] = ["Brak danych."] });
        if (id is null ? request.OperationId is null || request.OperationId == Guid.Empty : request.RowVersion is null)
            throw new VatEntryException(400, "validation_failed", "Dodanie wymaga klucza operacji, a zmiana — wersji wpisu.", new() { ["RowVersion"] = ["Odśwież ekran."] });
        var errors = shape.Validate(draft);
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
        var hash = Hash(draft);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (id is null && await Replay<Created>(shape.Kind, request.OperationId!.Value, hash, actor, ct) is { } previous)
            return Result(await Find(shape, previous.Id, ct));
        var contact = shape.Contact(draft);
        if (!await db.ContractorContacts.AnyAsync(x => x.Id == contact && x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId, ct)) throw TaxpayerMissing();
        TEntity row;
        string? before = null;
        var periods = shape.Periods(draft);
        if (id is { } existing)
        {
            row = await Locked(shape, existing, request.RowVersion, ct);
            var current = shape.Draft(row);
            before = JsonSerializer.Serialize(current, Json);
            periods = [.. periods, .. shape.Periods(current)];
        }
        else shape.Set.Add(row = new TEntity());
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, periods, ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        shape.Apply(row, draft);
        var after = JsonSerializer.Serialize(shape.Draft(row), Json);
        if (before == after) return Result(row);
        // Zmiana samych odliczeń straty (osobna tabela) też podnosi wersję straty.
        if (before is not null) db.Entry(row).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.SaveChangesAsync(ct);
        Audit(shape.Kind, shape.Id(row), actor, before, after);
        if (id is null) Remember(shape.Kind, request.OperationId!.Value, hash, actor, new Created(shape.Id(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result(row);
    }

    private static async Task<TEntity> Find<TEntity, TDraft>(TaxItemShape<TEntity, TDraft> shape, int id, CancellationToken ct)
        where TEntity : class, ITrackedEntity, new() where TDraft : class =>
        await shape.Set.SingleOrDefaultAsync(x => EF.Property<int>(x, "Id") == id, ct)
            ?? throw Error(404, "income_tax_item_not_found", "Nie znaleziono tego wpisu. Odśwież ekran.");

    private static async Task<TEntity> Locked<TEntity, TDraft>(TaxItemShape<TEntity, TDraft> shape, int id, string? rowVersion, CancellationToken ct)
        where TEntity : class, ITrackedEntity, new() where TDraft : class
    {
        var row = await Find(shape, id, ct);
        if (Version(shape.RowVersion(row)) != rowVersion) throw Error(409, "income_tax_item_conflict", "Ktoś zmienił ten wpis. Odśwież ekran i ponów zmianę.");
        return row;
    }

    public async Task Remove<TEntity, TDraft>(TaxItemShape<TEntity, TDraft> shape, int id, string? rowVersion, VatEntryActor actor, CancellationToken ct)
        where TEntity : class, ITrackedEntity, new() where TDraft : class
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var row = await Locked(shape, id, rowVersion, ct);
        var before = shape.Draft(row);
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, shape.Periods(before), ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        Audit(shape.Kind, id, actor, JsonSerializer.Serialize(before, Json), null);
        shape.Set.Remove(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }
}
