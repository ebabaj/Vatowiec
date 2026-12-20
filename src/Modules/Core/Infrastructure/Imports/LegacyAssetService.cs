using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §4.6: środki trwałe i wyposażenie starego programu — plan, przeniesienie i rozstrzygnięcie zmian. Karty zapisuje AssetService pod blokadą
// „Kpir”. Dokumentów i wpisów księgi ten krok nie tworzy: odpisy są już w księdze przeniesionej w kroku 4, karta tylko na nie wskazuje.
public sealed class LegacyAssetService(CompanyDbContext db, LegacyImportService imports, TaxRuleBook rules, TimeProvider clock)
{
    internal const string SourceTable = "ST";
    private const string RecordType = "Asset", EventType = "AssetEvent";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static VatEntryException Stale() => Error(409, "legacy_plan_stale", "Lista środków zmieniła się w tym czasie. Odśwież ją i sprawdź jeszcze raz.");
    private static string Text(object value) => JsonSerializer.Serialize(value, Json);

    private sealed record State(LegacyAssetPlan[] Plans, string Token);

    private async Task<State> Plan(LegacyPackage package, int? startYear, CancellationToken ct)
    {
        var years = (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.IncomeTaxForm }).ToListAsync(ct)).Select(x => new { Period = x.Year * 100 + x.FromMonth, x.IncomeTaxForm }).ToArray();
        LegacyFormSetting? FormFor(int period) => TaxYearSettingRules.EffectiveFor(years, x => x.Period, period) is { } x ? new(x.IncomeTaxForm, x.Period) : null;

        var links = await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == SourceTable || x.SourceTable == LegacyDocumentService.SourceTable)
            .Select(x => new { x.SourceTable, x.SourceKey, x.SourceHash, x.TargetId }).ToListAsync(ct);
        // Tylko dokumenty wskazane przez środki: zakup, zmiana wartości i odpisy.
        var wanted = package["ST"].Active.Concat(package["STZ"].Active).Concat(package["STP"].Active).Select(x => x["NR_DOK"]).Concat(package["WYPOSAZ"].Active.Select(x => x["NR_DOKZ"]))
            .Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        var targets = links.Where(x => x.SourceTable == LegacyDocumentService.SourceTable && wanted.Contains(x.SourceKey)).ToDictionary(x => x.SourceKey, x => x.TargetId, StringComparer.Ordinal);
        var ids = targets.Values.Distinct().ToArray();
        var documents = await db.Documents.AsNoTracking().Where(x => ids.Contains(x.Id)).Select(x => new LegacyAssetDocument(x.Id, x.Number, x.SaleDate ?? x.IssueDate, x.KsefNumber)).ToDictionaryAsync(x => x.Id, ct);

        var own = links.Where(x => x.SourceTable == SourceTable).ToArray();
        var cards = await db.Assets.AsNoTracking().Select(x => new { x.Id, x.InventoryNumber }).ToDictionaryAsync(x => x.Id, x => x.InventoryNumber, ct);
        var writeOffs = (await db.AssetWriteOffs.AsNoTracking().Select(x => new { x.AssetId, x.Period, x.Kind, x.Amount, x.Cost, x.StatementId }).ToListAsync(ct)).ToLookup(x => x.AssetId);
        var events = await db.AssetEvents.AsNoTracking().Select(x => new { x.Id, x.AssetId, x.Kind, x.ReversesEventId }).ToListAsync(ct);
        var reversed = events.Select(x => x.ReversesEventId).OfType<int>().ToHashSet();
        var ends = events.Where(x => AssetEventKinds.IsEnd(x.Kind) && !reversed.Contains(x.Id)).ToLookup(x => x.AssetId, x => x.Kind);
        var touched = (await db.DocumentChanges.AsNoTracking().Where(x => (x.RecordType == RecordType || x.RecordType == EventType) && !x.CorrelationId.StartsWith(LegacyDocumentService.AuditPrefix))
            .Select(x => new { x.RecordType, x.RecordId }).Distinct().ToListAsync(ct)).Select(x => (x.RecordType, x.RecordId)).ToHashSet();
        var changed = touched.Where(x => x.RecordType == RecordType).Select(x => x.RecordId).Concat(events.Where(x => touched.Contains((EventType, x.Id))).Select(x => x.AssetId)).ToHashSet();
        var moved = own.Select(x => new LegacyMovedAsset(x.SourceKey, x.TargetId, Convert.ToHexString(x.SourceHash), !cards.ContainsKey(x.TargetId), changed.Contains(x.TargetId), writeOffs[x.TargetId].Any(w => w.StatementId is not null),
            [.. writeOffs[x.TargetId].Where(w => w.Kind == AssetWriteOffKinds.Opening).Select(w => new AssetOpening(w.Period, w.Amount, w.Cost))], ends[x.TargetId].FirstOrDefault())).ToArray();
        var imported = own.Select(x => x.TargetId).ToHashSet();

        var setup = new LegacyAssetSetup(FormFor, targets.Where(x => documents.ContainsKey(x.Value)).ToDictionary(x => x.Key, x => documents[x.Value], StringComparer.Ordinal),
            cards.Where(x => !imported.Contains(x.Key)).Select(x => x.Value).ToHashSet(StringComparer.CurrentCultureIgnoreCase))
        {
            SkippedDocuments = await LegacyDocumentService.Skipped(db, ct)
        };
        var plans = LegacyAssets.Plan(package, setup, moved, startYear);
        return new(plans, Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text(plans.Select(x => new { x.Row, x.Card, x.Hash, x.OnlyWriteOffs }))))));
    }

    private static LegacyAssetView Response(State state) => new([.. state.Plans.Select(x => x.Row)], state.Token);

    public async Task<LegacyAssetView> View(int batchId, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        return Response(await Plan(await imports.Package(batch, ct), batch.StartYear, ct));
    }

    public async Task<LegacyAssetMoved> Move(int batchId, LegacyAssetMove? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await Lock(batchId, ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value?.PlanToken) throw Stale();
        var ready = state.Plans.Where(x => x.Row.State == LegacyLedgerStates.Ready).ToArray();
        if (ready.Length == 0) throw Error(409, "legacy_nothing_ready", "Nie ma środków gotowych do przeniesienia.");
        foreach (var plan in ready) await Write(plan, null, batch.Id, LegacyDocumentService.Marked(actor), ct);
        var result = Response(await Plan(package, batch.StartYear, ct));
        await transaction.CommitAsync(ct);
        return new(ready.Count(x => x.Moved is null), ready.Count(x => x.Moved is not null), result);
    }

    // Karta zmieniona w obu programach, usunięta w Vatowcu albo wykreślona w starym programie (użytkownik podaje rodzaj wykreślenia).
    public async Task<LegacyAssetView> Resolve(int batchId, LegacyAssetResolve? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await Lock(batchId, ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value?.PlanToken) throw Stale();
        if (state.Plans.FirstOrDefault(x => x.Row.Key == value.Key) is not { Row.NeedsDecision: true } plan) throw Error(409, "legacy_plan_stale", "Ten środek nie wymaga już decyzji. Odśwież listę.");
        if (value.UseOld)
        {
            if (!plan.Row.CanUseOld || plan.Card is null) throw Error(409, "legacy_asset_waits", plan.Row.Remark ?? "Środka nie można teraz przenieść ze starego programu.");
            if (plan.Row.NeedsEndKind && !plan.OnlyWriteOffs && !AssetEventKinds.IsEnd(value.EndKind))
                throw new VatEntryException(400, "validation_failed", "Wybierz rodzaj wykreślenia środka.", new() { ["EndKind"] = ["Wybierz rodzaj wykreślenia."] });
            await Write(plan, value.EndKind, batch.Id, LegacyDocumentService.Marked(actor), ct);
        }
        else if (plan.Row.State == LegacyLedgerStates.Changed)
        {
            // Zostaje karta z Vatowca; zapisany skrót mówi, że tę zmianę już uwzględniono.
            var link = await db.LegacyRecordLinks.SingleAsync(x => x.SourceTable == SourceTable && x.SourceKey == value.Key, ct);
            (link.SourceHash, link.ImportBatchId) = (Convert.FromHexString(plan.Hash), batch.Id);
            new TaxItemStore(db, clock).Audit("LegacyRecordLink", link.Id, LegacyDocumentService.Marked(actor), Text(new { plan.Moved!.Hash }), Text(new { plan.Hash, Kept = true }));
            await db.SaveChangesAsync(ct);
        }
        else throw Error(409, "legacy_plan_stale", "Ten środek nie ma karty w Vatowcu, którą można zostawić.");
        var result = Response(await Plan(package, batch.StartYear, ct));
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task Lock(int batchId, CancellationToken ct)
    {
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
    }

    private async Task Write(LegacyAssetPlan plan, string? endKind, int batchId, VatEntryActor actor, CancellationToken ct)
    {
        var assets = new AssetService(db, clock, rules);
        int id;
        if (plan is { OnlyWriteOffs: true, Moved: { IsDeleted: false } card })
        {
            id = card.AssetId;
            await assets.ImportOpenings(id, plan.Card!, actor, ct);
        }
        else
        {
            // Odświeżana karta jest zastępowana nową: zdarzeń i odpisów nie da się zmienić w miejscu.
            if (plan.Moved is { IsDeleted: false } old) await assets.Remove(old.AssetId, actor, ct);
            id = await assets.Import(LegacyAssets.WithEnd(plan, endKind ?? plan.Moved?.EndKind), actor, ct);
        }
        var link = await db.LegacyRecordLinks.SingleOrDefaultAsync(x => x.SourceTable == SourceTable && x.SourceKey == plan.Row.Key, ct);
        if (link is null) db.LegacyRecordLinks.Add(link = new LegacyRecordLink { SourceTable = SourceTable, SourceKey = plan.Row.Key, IsCreated = true });
        (link.TargetType, link.TargetId, link.SourceHash, link.ImportBatchId) = (RecordType, id, Convert.FromHexString(plan.Hash), batchId);
        await db.SaveChangesAsync(ct);
    }
}
