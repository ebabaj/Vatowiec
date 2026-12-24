using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-082 §8: spis z natury (remanent). Zapis, zmiana i usunięcie pod blokadą księgi firmy („Kpir” — ten sam zasób co
// wpisy księgi), z wersją wiersza, audytem audit.DocumentChanges (RecordType KpirInventory, stan spisu z pozycjami)
// i — przy założeniu — trwałym wynikiem operacji (OperationKind KpirInventory). Zamknięty okres PIT (miesiąc daty spisu)
// wstrzymuje zapis. Wartość pozycji i spisu liczy program (KpirInventoryDraft), nie zapisuje.
public sealed class KpirInventoryService(CompanyDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "KpirInventory";

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    private static int Period(DateOnly date) => date.Year * 100 + date.Month;

    // Spisy z lat from–to, a także spis na 31 grudnia roku poprzedniego (spis na początek roku from, §20 ust. 2).
    public async Task<KpirInventorySummary[]> List(int from, int to, CancellationToken ct)
    {
        if (from is < 2000 or > 9999 || to < from || to - from > 10)
            throw new VatEntryException(400, "validation_failed", "Podaj lata spisów (najwyżej 11 lat).", new() { ["Year"] = ["Rok RRRR."] });
        var start = new DateOnly(from - 1, 12, 31);
        var end = new DateOnly(to, 12, 31);
        var heads = await db.KpirInventories.AsNoTracking().Where(x => x.Date >= start && x.Date <= end).OrderBy(x => x.Date).ThenBy(x => x.Id).ToListAsync(ct);
        var ids = heads.Select(x => x.Id).ToList();
        var items = await db.KpirInventoryItems.AsNoTracking().Where(x => ids.Contains(x.InventoryId))
            .Select(x => new { x.InventoryId, x.Quantity, x.UnitPrice, x.IsForeign }).ToListAsync(ct);
        var byInventory = items.ToLookup(x => x.InventoryId);
        return [.. heads.Select(x =>
        {
            var draft = Draft(x, [.. byInventory[x.Id].Select(i => new KpirInventoryItemDraft(Quantity: i.Quantity, UnitPrice: i.UnitPrice, IsForeign: i.IsForeign))]);
            return new KpirInventorySummary(x.Id, x.Date, x.Reason, x.OwnerName, draft.Items!.Length, draft.ItemsValue, draft.Reductions, draft.Total,
                x.Notes, Convert.ToBase64String(x.RowVersion), draft.Unpriced);
        })];
    }

    public async Task<KpirInventoryResponse> Read(int id, CancellationToken ct)
    {
        var head = await db.KpirInventories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct)
            ?? throw Error(404, "kpir_inventory_not_found", "Nie znaleziono spisu z natury.");
        return new(head.Id, Draft(head, await Items(id, ct)), Convert.ToBase64String(head.RowVersion));
    }

    private async Task<KpirInventoryItemDraft[]> Items(int id, CancellationToken ct) =>
        [.. (await db.KpirInventoryItems.AsNoTracking().Where(x => x.InventoryId == id).OrderBy(x => x.Ordinal).ToListAsync(ct))
            .Select(x => new KpirInventoryItemDraft(x.Kind, x.Name, x.Unit, x.Quantity, x.UnitPrice, x.OriginalUnitPrice, x.IsForeign, x.ForeignOwner, x.Notes))];

    private static KpirInventoryDraft Draft(KpirInventory x, KpirInventoryItemDraft[] items) =>
        new(x.Date, x.Reason, x.OwnerName, x.Participants, x.Reduction22p, x.ReductionUnpaid, x.Notes, items);

    private static KpirInventoryDraft Clean(KpirInventoryDraft draft)
    {
        static string? T(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        return draft with
        {
            OwnerName = T(draft.OwnerName),
            Participants = T(draft.Participants),
            Notes = T(draft.Notes),
            Reduction22p = draft.Reduction22p == 0 ? null : draft.Reduction22p,
            ReductionUnpaid = draft.ReductionUnpaid == 0 ? null : draft.ReductionUnpaid,
            Items = [.. (draft.Items ?? []).Select(x => x with
            {
                Name = x.Name?.Trim(), Unit = T(x.Unit), ForeignOwner = T(x.ForeignOwner), Notes = T(x.Notes)
            })]
        };
    }

    private static KpirInventoryDraft Valid(KpirInventoryRequestShape request)
    {
        if (request.Inventory is null) throw new VatEntryException(400, "validation_failed", "Brak spisu z natury.", new() { ["Inventory"] = ["Brak spisu."] });
        var draft = Clean(request.Inventory);
        var errors = draft.Validate();
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", "Popraw spis z natury: " + errors.Values.First()[0], errors);
        return draft;
    }

    private readonly record struct KpirInventoryRequestShape(KpirInventoryDraft? Inventory);

    private async Task EnsureOpen(IEnumerable<DateOnly> dates, CancellationToken ct)
    {
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, dates.Select(Period), ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
    }

    private static void Apply(KpirInventory head, KpirInventoryDraft draft)
    {
        head.Date = draft.Date!.Value;
        head.Reason = draft.Reason!;
        head.OwnerName = draft.OwnerName;
        head.Participants = draft.Participants;
        head.Reduction22p = draft.Reduction22p;
        head.ReductionUnpaid = draft.ReductionUnpaid;
        head.Notes = draft.Notes;
    }

    private void AddItems(int id, KpirInventoryDraft draft)
    {
        var ordinal = 0;
        foreach (var item in draft.Items ?? [])
            db.KpirInventoryItems.Add(new KpirInventoryItem
            {
                InventoryId = id,
                Ordinal = ++ordinal,
                Kind = item.Kind!,
                Name = item.Name!,
                Unit = item.Unit,
                Quantity = item.Quantity,
                UnitPrice = item.UnitPrice,
                OriginalUnitPrice = item.OriginalUnitPrice,
                IsForeign = item.IsForeign,
                ForeignOwner = item.ForeignOwner,
                Notes = item.Notes
            });
    }

    private static string Snapshot(KpirInventoryDraft draft) => JsonSerializer.Serialize(draft, Json);

    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));

    public async Task<(KpirInventoryResponse Result, bool Replay)> Create(KpirInventoryWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.OperationId is not { } operationId || operationId == Guid.Empty)
            throw new VatEntryException(400, "validation_failed", "Brak klucza operacji.", new() { ["OperationId"] = ["Brak klucza operacji."] });
        var draft = Valid(new(request.Inventory));
        var hash = Hash(draft);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == OperationKind && x.OperationId == operationId, ct);
        if (previous is not null)
        {
            if (previous.RequestHash != hash) throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
            var saved = JsonSerializer.Deserialize<CreatedInventory>(previous.ResponseJson, Json)!;
            await transaction.RollbackAsync(ct);
            return (await Read(saved.Id, ct), true);
        }
        await EnsureOpen([draft.Date!.Value], ct);
        var head = new KpirInventory();
        Apply(head, draft);
        db.KpirInventories.Add(head);
        await db.SaveChangesAsync(ct);
        AddItems(head.Id, draft);
        db.DocumentChanges.Add(new DocumentChange(OperationKind, head.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, null, Snapshot(draft)));
        db.IdempotentOperations.Add(new IdempotentOperation(operationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(new CreatedInventory(head.Id), Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (await Read(head.Id, ct), false);
    }

    private sealed record CreatedInventory(int Id);

    private async Task<KpirInventory> Locked(int id, string? rowVersion, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var head = await db.KpirInventories.SingleOrDefaultAsync(x => x.Id == id, ct) ?? throw Error(404, "kpir_inventory_not_found", "Nie znaleziono spisu z natury.");
        if (Convert.ToBase64String(head.RowVersion) != rowVersion)
            throw Error(409, "kpir_inventory_conflict", "Ktoś zmienił spis z natury. Odśwież go i ponów zmianę.");
        return head;
    }

    // Zmiana spisu: nagłówek i pozycje w całości (pozycje usuwane i dodawane od nowa w kolejności z żądania).
    public async Task<KpirInventoryResponse> Update(int id, KpirInventoryWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        var draft = Valid(new(request?.Inventory));
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var head = await Locked(id, request!.RowVersion, ct);
        var before = Draft(head, await Items(id, ct));
        if (Snapshot(before) == Snapshot(draft))
        {
            await transaction.RollbackAsync(ct);
            return new(head.Id, before, Convert.ToBase64String(head.RowVersion));
        }
        await EnsureOpen([head.Date, draft.Date!.Value], ct);
        Apply(head, draft);
        db.Entry(head).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.KpirInventoryItems.Where(x => x.InventoryId == id).ExecuteDeleteAsync(ct);
        AddItems(id, draft);
        db.DocumentChanges.Add(new DocumentChange(OperationKind, id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, Snapshot(before), Snapshot(draft)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await Read(id, ct);
    }

    // Usunięcie spisu (np. zapisanego omyłkowo) — stan sprzed usunięcia zostaje w historii zmian.
    public async Task Delete(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var head = await Locked(id, rowVersion, ct);
        await EnsureOpen([head.Date], ct);
        var before = Draft(head, await Items(id, ct));
        db.DocumentChanges.Add(new DocumentChange(OperationKind, id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, Snapshot(before), null));
        db.KpirInventories.Remove(head);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // Objaśnienia pkt 21: wskaźnik kosztów ubocznych zakupu z księgi od 1 stycznia do miesiąca daty spisu.
    public async Task<KpirIncidentalIndex> IncidentalIndex(DateOnly date, CancellationToken ct)
    {
        var january = date.Year * 100 + 1;
        var last = Period(date);
        var sums = await db.KpirEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= last)
            .GroupBy(_ => 1).Select(g => new { Goods = g.Sum(x => x.PurchaseGoods ?? 0), Incidental = g.Sum(x => x.IncidentalCosts ?? 0) }).SingleOrDefaultAsync(ct);
        var goods = sums?.Goods ?? 0; var incidental = sums?.Incidental ?? 0;
        return new(date.Year, last, goods, incidental, KpirInventoryRules.Rate(goods, incidental));
    }
}
