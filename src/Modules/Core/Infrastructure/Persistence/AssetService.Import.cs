using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

using static Vatowiec.Core.Infrastructure.Persistence.TaxItemStore;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-080 §4.6: karty ze starego programu. Transakcję i blokadę „Kpir” zakłada usługa importu; numery, dokumenty i zakresy sprawdził już plan.
public sealed partial class AssetService
{
    internal async Task<int> Import(LegacyAssetCard card, VatEntryActor actor, CancellationToken ct)
    {
        var errors = card.Data.Validate("Data.").Concat(card.Events.SelectMany(x => x.Validate())).ToArray();
        if (errors.Length > 0) throw new VatEntryException(409, "legacy_asset_invalid", $"{card.Data.InventoryNumber}: {errors[0].Value[0]}");
        var asset = new Asset();
        db.Assets.Add(asset);
        Apply(asset, card.Data);
        await db.SaveChangesAsync(ct);
        AddOpenings(asset.Id, card.Data.Openings ?? [], card.Documents);
        var now = clock.GetUtcNow();
        var events = card.Events.Select(x => new AssetEvent
        {
            AssetId = asset.Id,
            Kind = x.Kind,
            Date = x.Date!.Value,
            FromPeriod = x.Effective,
            Amount = x.Amount,
            ResidualExcluded = x.ResidualExcluded,
            DocumentId = x.DocumentId,
            DocumentNumber = Text(x.DocumentNumber),
            Notes = Text(x.Notes),
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            CreatedAtUtc = now
        }).ToArray();
        db.AssetEvents.AddRange(events);
        await db.SaveChangesAsync(ct);
        Audit(CardKind, asset.Id, null, new { data = card.Data }, actor);
        foreach (var (draft, row) in card.Events.Zip(events)) Audit(EventKind, row.Id, null, new { draft }, actor);
        await db.SaveChangesAsync(ct);
        return asset.Id;
    }

    // Nowe odpisy starego programu na karcie, którą w Vatowcu już uzupełniono.
    internal async Task ImportOpenings(int id, LegacyAssetCard card, VatEntryActor actor, CancellationToken ct)
    {
        var current = (await LoadAll(ct, id)).Single();
        if (current.Locked) throw Error(409, "asset_locked", $"Karta {current.Card.InventoryNumber} ma w Vatowcu zatwierdzone odpisy.");
        var after = current.Data with { Openings = card.Data.Openings };
        if (after.Validate().Values.FirstOrDefault() is { } error) throw Error(409, "legacy_asset_invalid", $"{current.Card.InventoryNumber}: {error[0]}");
        await db.AssetWriteOffs.Where(x => x.AssetId == id && x.Kind == AssetWriteOffKinds.Opening).ExecuteDeleteAsync(ct);
        AddOpenings(id, card.Data.Openings ?? [], card.Documents);
        db.Entry(await db.Assets.AsTracking().SingleAsync(x => x.Id == id, ct)).Property(x => x.UpdatedAtUtc).IsModified = true;
        Audit(CardKind, id, current.Data, new { data = after }, actor);
        await db.SaveChangesAsync(ct);
    }

    internal async Task Remove(int id, VatEntryActor actor, CancellationToken ct) => await Remove((await LoadAll(ct, id)).Single(), actor, ct);

    private async Task Remove(Loaded current, VatEntryActor actor, CancellationToken ct)
    {
        var id = current.Card.Id;
        if (current.Locked) throw Error(409, "asset_locked", "Karta ma zatwierdzone odpisy, więc nie można jej usunąć. Zakończenie używania zapisuje się zdarzeniem (sprzedaż, likwidacja).");
        await db.AssetWriteOffs.Where(x => x.AssetId == id).ExecuteDeleteAsync(ct);
        await db.AssetEvents.Where(x => x.AssetId == id && x.ReversesEventId != null).ExecuteDeleteAsync(ct);
        await db.AssetEvents.Where(x => x.AssetId == id).ExecuteDeleteAsync(ct);
        db.Assets.Remove(await db.Assets.AsTracking().SingleAsync(x => x.Id == id, ct));
        Audit(CardKind, id, new { current.Data, current.Events }, null, actor);
        await db.SaveChangesAsync(ct);
    }

    private void AddOpenings(int id, AssetOpening[] openings, IReadOnlyDictionary<int, int> documents) => db.AssetWriteOffs.AddRange(openings.Select(x => new AssetWriteOff
    {
        AssetId = id,
        Period = x.Period,
        Kind = AssetWriteOffKinds.Opening,
        Amount = x.Amount,
        Cost = x.Cost,
        DocumentId = documents.TryGetValue(x.Period, out var document) ? document : null,
        CreatedAtUtc = clock.GetUtcNow()
    }));
}
