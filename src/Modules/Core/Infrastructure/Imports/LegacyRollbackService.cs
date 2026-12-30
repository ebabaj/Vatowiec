using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §10.11: „Wycofaj import” — usuwa z firmy dokumenty, ewidencję VAT, księgę, ewidencję przychodów, remanenty, środki trwałe i towary założone przez import,
// jeśli nikt ich w Vatowcu nie zmienił ani nie wskazał (reguła: LegacyRollback). Podgląd niczego nie zapisuje; wycofanie jest jedną transakcją, z historią zmian,
// i otwiera zamknięte miesiące tylko za zgodą użytkownika. Kontrahenci, odpowiedniki słowników, decyzje i paczki zostają, więc import można powtórzyć.
public sealed class LegacyRollbackService(CompanyDbContext db, TaxRuleBook rules, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly string[] AuditedTypes = [LegacyDocumentService.TargetType, LegacyRollbackKinds.VatEntry, LegacyRollbackKinds.Kpir, LegacyRollbackKinds.Revenue,
        LegacyRollbackKinds.Inventory, LegacyRollbackKinds.Asset, "AssetEvent", LegacyRollbackKinds.Product];

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static string Text(object value) => JsonSerializer.Serialize(value, Json);

    private sealed record State(LegacyRollbackPlan Plan, LegacyRollbackView View, ClosedPeriod[] Closed);

    public async Task<LegacyRollbackView> View(CancellationToken ct) => (await Prepare(ct)).View;

    private async Task<State> Prepare(CancellationToken ct)
    {
        var links = await db.LegacyRecordLinks.AsNoTracking().Where(x => x.IsCreated).Select(x => new { x.SourceTable, x.TargetType, x.TargetId }).ToListAsync(ct);
        int[] Imported(string table, string type) => [.. links.Where(x => x.SourceTable == table && x.TargetType == type).Select(x => x.TargetId).Distinct()];
        var candidateIds = Imported(LegacyDocumentService.SourceTable, LegacyDocumentService.TargetType);
        var vatIds = Imported(LegacyDocumentService.EntryTable, LegacyRollbackKinds.VatEntry);
        var kpirIds = Imported(LegacyLedgerService.SourceTable, LegacyRollbackKinds.Kpir);
        var revenueIds = Imported(LegacyLedgerService.SourceTable, LegacyRollbackKinds.Revenue);
        var inventoryIds = Imported(LegacyLedgerService.SourceTable, LegacyRollbackKinds.Inventory);
        var assetIds = Imported(LegacyAssetService.SourceTable, LegacyRollbackKinds.Asset);
        var productIds = Imported(LegacyProductService.SourceTable, LegacyProductService.TargetType);

        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Symbol, ct);
        var headers = await db.Documents.AsNoTracking().Where(x => candidateIds.Contains(x.Id)).Select(x => new { x.Id, x.DocumentKindId, x.Number, x.IssueDate }).ToListAsync(ct);
        var ids = headers.Select(x => x.Id).ToArray();

        var vat = await db.VatRegisterEntries.AsNoTracking()
            .Where(x => ids.Contains(x.DocumentId) || vatIds.Contains(x.Id) || (x.RelatedEntryId != null && vatIds.Contains(x.RelatedEntryId.Value)))
            .Select(x => new { x.Id, x.DocumentId, x.Register, x.Period, x.RelatedEntryId, IsManual = x.ManualChangedAtUtc != null }).ToListAsync(ct);
        var kpir = await db.KpirEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId) || kpirIds.Contains(x.Id)).Select(x => new { x.Id, x.DocumentId, x.Period }).ToListAsync(ct);
        var revenue = await db.RevenueEntries.AsNoTracking().Where(x => (x.DocumentId != null && ids.Contains(x.DocumentId.Value)) || revenueIds.Contains(x.Id))
            .Select(x => new { x.Id, x.DocumentId, x.Period }).ToListAsync(ct);
        var inventories = await db.KpirInventories.AsNoTracking().Where(x => inventoryIds.Contains(x.Id)).Select(x => new { x.Id, x.Date }).ToListAsync(ct);
        // Środki: wszystkie wskazania dokumentów, bo środek założony w Vatowcu też trzyma dokument z importu.
        var cards = await db.Assets.AsNoTracking().Select(x => new { x.Id, x.InventoryNumber, x.DocumentId, Parts = x.ValueItems.Select(v => v.DocumentId).ToList() }).ToListAsync(ct);
        var events = await db.AssetEvents.AsNoTracking().Select(x => new { x.Id, x.AssetId, x.DocumentId }).ToListAsync(ct);
        var writeOffs = await db.AssetWriteOffs.AsNoTracking().Select(x => new { x.AssetId, x.DocumentId, x.Period, x.StatementId }).ToListAsync(ct);
        var touched = (await db.DocumentChanges.AsNoTracking().Where(x => AuditedTypes.Contains(x.RecordType) && !x.CorrelationId.StartsWith(LegacyDocumentService.AuditPrefix))
            .Select(x => new { x.RecordType, x.RecordId }).Distinct().ToListAsync(ct)).Select(x => (x.RecordType, x.RecordId)).ToHashSet();

        // Wartości pól własnych (ADR-089) usuwają się razem z rekordem, więc rekord z wartością wpisaną przez użytkownika zostaje. Wartości, które dopisał sam import
        // (cel, miejsce — §10.15), wycofaniu nie przeszkadzają.
        var ownChanges = (await db.DocumentChanges.AsNoTracking().Where(x => x.RecordType.StartsWith(OwnFieldService.AuditPrefix))
            .Select(x => new { x.RecordType, x.RecordId, IsImport = x.CorrelationId.StartsWith(LegacyDocumentService.AuditPrefix) }).Distinct().ToListAsync(ct))
            .ToLookup(x => (x.RecordType, x.RecordId), x => x.IsImport);
        async Task<HashSet<int>> Own(string place)
        {
            var column = OwnFieldRecords.Column(place);
            var values = OwnFieldRecords.Of(db, place).AsNoTracking();
            // Historia pól pozycji jest przy dokumencie.
            var records = await (place == OwnFieldPlaces.DocumentLine ? values.Join(db.DocumentLines, x => x.DocumentLineId, x => (int?)x.Id, (_, x) => x.DocumentId) : values.Select(x => EF.Property<int?>(x, column)!.Value))
                .Distinct().ToListAsync(ct);
            return [.. records.Where(id => ownChanges[(OwnFieldService.AuditType(place), id)].ToArray() is var changes && (changes.Length == 0 || changes.Contains(false)))];
        }
        var (ownKpir, ownRevenue, ownAssets) = (await Own(OwnFieldPlaces.Kpir), await Own(OwnFieldPlaces.Revenue), await Own(OwnFieldPlaces.Asset));
        var (ownVat, ownInventories, ownProducts) = (await Own(OwnFieldPlaces.VatEntry), await Own(OwnFieldPlaces.Inventory), await Own(OwnFieldPlaces.Product));
        var ownDocuments = (await Own(OwnFieldPlaces.Document)).Concat(await Own(OwnFieldPlaces.DocumentLine)).ToHashSet();

        var importedAssets = assetIds.ToHashSet();
        int[] AssetDocuments(int id) => [.. cards.Where(c => c.Id == id).SelectMany(c => c.Parts.Append(c.DocumentId)).Concat(events.Where(e => e.AssetId == id).Select(e => e.DocumentId))
            .Concat(writeOffs.Where(w => w.AssetId == id).Select(w => w.DocumentId)).OfType<int>().Distinct()];
        var used = (await db.AssetStatements.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).Select(x => x.DocumentId!.Value).ToListAsync(ct))
            .Concat(await db.TaxAdjustments.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).Select(x => x.DocumentId!.Value).ToListAsync(ct))
            .Concat(await db.LumpSumAdjustments.AsNoTracking().Where(x => x.DocumentId != null && ids.Contains(x.DocumentId.Value)).Select(x => x.DocumentId!.Value).ToListAsync(ct))
            .Concat(await db.VatRegisterEntryMarginSources.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => x.DocumentId).ToListAsync(ct))
            .Concat(await db.VatRegisterCoverage.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => x.DocumentId).ToListAsync(ct))
            .Concat(await db.FakturaXlDocumentLinks.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).Select(x => x.DocumentId).ToListAsync(ct))
            .Concat(cards.Where(c => !importedAssets.Contains(c.Id)).SelectMany(c => AssetDocuments(c.Id)))
            .ToHashSet();
        // Towar z importu użyty w pozycji dokumentu zostaje — pozycje dokumentów z importu towarów nie wskazują (§10.12).
        var products = await db.Products.AsNoTracking().Where(x => productIds.Contains(x.Id)).Select(x => new { x.Id, x.Code, x.Name }).ToListAsync(ct);
        var usedProducts = (await db.DocumentLines.AsNoTracking().Where(x => x.ProductId != null && productIds.Contains(x.ProductId.Value)).Select(x => x.ProductId!.Value).Distinct().ToListAsync(ct)).ToHashSet();
        var relations = await db.DocumentRelations.AsNoTracking().Where(x => x.RelatedDocumentId != null && ids.Contains(x.RelatedDocumentId.Value))
            .Select(x => new LegacyRollbackRelation(x.DocumentId, x.RelatedDocumentId!.Value)).ToListAsync(ct);

        var labels = headers.ToDictionary(x => x.Id, x => $"{kinds.GetValueOrDefault(x.DocumentKindId)} {x.Number ?? "bez numeru"}{(x.IssueDate is { } d ? $" z {d:dd.MM.yyyy}" : "")}".Trim());
        var linked = vat.Select(x => x.DocumentId).Concat(kpir.Select(x => x.DocumentId)).Concat(revenue.Select(x => x.DocumentId).OfType<int>()).Except(ids).Distinct().ToArray();
        var others = (await db.Documents.AsNoTracking().Where(x => linked.Contains(x.Id))
            .Select(x => new { x.Id, x.DocumentKindId, x.Number }).ToListAsync(ct)).ToDictionary(x => x.Id, x => $"{kinds.GetValueOrDefault(x.DocumentKindId)} {x.Number ?? "bez numeru"}".Trim());
        string Document(int? id) => id is { } x ? labels.GetValueOrDefault(x) ?? others.GetValueOrDefault(x) ?? $"dokument {x}" : "bez dokumentu";
        var vatSet = vatIds.ToHashSet();
        var (kpirSet, revenueSet) = (kpirIds.ToHashSet(), revenueIds.ToHashSet());
        bool Touched(string type, int id) => touched.Contains((type, id));

        LegacyRollbackItem[] items =
        [
            .. vat.Select(x => new LegacyRollbackItem(LegacyRollbackKinds.VatEntry, x.Id, $"Ewidencja VAT {ClosedPeriodAreas.Month(x.Period)} — {Document(x.DocumentId)}", [x.DocumentId],
                ClosedPeriodAreas.Vat, [x.Period], vatSet.Contains(x.Id), x.IsManual || Touched(LegacyRollbackKinds.VatEntry, x.Id), x.RelatedEntryId, ownVat.Contains(x.Id))),
            .. kpir.Select(x => new LegacyRollbackItem(LegacyRollbackKinds.Kpir, x.Id, $"Księga {ClosedPeriodAreas.Month(x.Period)} — {Document(x.DocumentId)}", [x.DocumentId],
                ClosedPeriodAreas.Pit, [x.Period], kpirSet.Contains(x.Id), Touched(LegacyRollbackKinds.Kpir, x.Id), HasOwnFields: ownKpir.Contains(x.Id))),
            .. revenue.Select(x => new LegacyRollbackItem(LegacyRollbackKinds.Revenue, x.Id, $"Ewidencja przychodów {ClosedPeriodAreas.Month(x.Period)} — {Document(x.DocumentId)}",
                x.DocumentId is { } d ? [d] : [], ClosedPeriodAreas.Pit, [x.Period], revenueSet.Contains(x.Id), Touched(LegacyRollbackKinds.Revenue, x.Id), HasOwnFields: ownRevenue.Contains(x.Id))),
            .. inventories.Select(x => new LegacyRollbackItem(LegacyRollbackKinds.Inventory, x.Id, $"Remanent z {x.Date:dd.MM.yyyy}", [], ClosedPeriodAreas.Pit, [x.Date.Year * 100 + x.Date.Month],
                true, Touched(LegacyRollbackKinds.Inventory, x.Id), HasOwnFields: ownInventories.Contains(x.Id))),
            .. cards.Where(x => importedAssets.Contains(x.Id)).Select(x => new LegacyRollbackItem(LegacyRollbackKinds.Asset, x.Id, $"Środek trwały {x.InventoryNumber}", AssetDocuments(x.Id),
                ClosedPeriodAreas.Pit, [.. writeOffs.Where(w => w.AssetId == x.Id).Select(w => w.Period).Distinct()], true,
                Touched(LegacyRollbackKinds.Asset, x.Id) || events.Any(e => e.AssetId == x.Id && Touched("AssetEvent", e.Id)) || writeOffs.Any(w => w.AssetId == x.Id && w.StatementId is not null), HasOwnFields: ownAssets.Contains(x.Id))),
            .. products.Select(x => new LegacyRollbackItem(LegacyRollbackKinds.Product, x.Id, $"Towar lub usługa {(x.Code is null ? "" : x.Code + " ")}„{x.Name}”", [], null, [], true,
                Touched(LegacyRollbackKinds.Product, x.Id) || usedProducts.Contains(x.Id), HasOwnFields: ownProducts.Contains(x.Id)))
        ];
        var plan = LegacyRollback.Plan([.. headers.Select(x => new LegacyRollbackDocument(x.Id, labels[x.Id], Touched(LegacyDocumentService.TargetType, x.Id), used.Contains(x.Id), ownDocuments.Contains(x.Id)))], items, relations);

        var periods = plan.Periods.Select(x => x.Area + x.Period).ToHashSet(StringComparer.Ordinal);
        var closed = (await db.ClosedPeriods.ToListAsync(ct)).Where(x => periods.Contains(x.Area + x.Period)).OrderBy(x => x.Area, StringComparer.Ordinal).ThenBy(x => x.Period).ToArray();
        var vatPeriods = plan.Periods.Where(x => x.Area == ClosedPeriodAreas.Vat).Select(x => (int?)x.Period).ToArray();
        var declared = await db.Declarations.AsNoTracking().Where(x => x.FormCode.StartsWith("JPK_V7") && vatPeriods.Contains(x.Period)).Select(x => x.Period!.Value).Distinct().OrderBy(x => x).ToArrayAsync(ct);
        int Count(string kind) => plan.Items.Count(x => x.Kind == kind);
        var kept = plan.Kept.Take(LegacyRollbackView.MaxKept).Select(x => new LegacyRollbackKept(x.Label, x.Reason)).ToArray();
        var months = closed.Select(x => new LegacyClosingMonth(x.Area, x.Period)).ToArray();
        var contractors = links.Count(x => x.SourceTable == LegacyContractorService.SourceTable);
        var token = Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
        {
            plan.Documents,
            Items = plan.Items.Select(x => x.Kind + x.Id),
            plan.Kept,
            Closed = closed.Select(x => new { x.Id, x.Area, x.Period }),
            declared
        }, Json)));
        return new(plan, new(plan.Documents.Length, Count(LegacyRollbackKinds.VatEntry), Count(LegacyRollbackKinds.Kpir), Count(LegacyRollbackKinds.Revenue), Count(LegacyRollbackKinds.Inventory),
            Count(LegacyRollbackKinds.Asset), kept, months, declared, contractors, token, Count(LegacyRollbackKinds.Product)), closed);
    }

    // canReopen — prawo do parametrów podatkowych firmy (otwieranie okresów), sprawdzane przez API.
    public async Task<LegacyRollbackView> Rollback(LegacyRollbackRequest? value, bool canReopen, VatEntryActor actor, CancellationToken ct)
    {
        if (value is null) throw Error(400, "validation_failed", "Nie podano, co wycofać.");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        // Te same blokady i ta sama kolejność co przy przenoszeniu i zapisie dokumentów.
        await CompanyWriteLock.Acquire(db, LegacyImportService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
        await CompanyWriteLock.Acquire(db, "DocumentDictionaries", ct); // towary
        var state = await Prepare(ct);
        if (state.View.PlanToken != value.PlanToken) throw Error(409, "legacy_plan_stale", "Dane importu zmieniły się w tym czasie. Odśwież podgląd wycofania i sprawdź go jeszcze raz.");
        if (state.View.IsEmpty) throw Error(409, "legacy_nothing_ready", "Nie ma nic do wycofania.");
        if (state.Closed.Length > 0 && !value.ReopenPeriods)
            throw Error(409, "confirmation_required", "Wycofanie usuwa zapisy z zamkniętych miesięcy. Potwierdź, że mają zostać otwarte.");
        if (state.Closed.Length > 0 && !canReopen)
            throw Error(403, "tax_settings_permission_denied", "Wycofanie usuwa zapisy z zamkniętych miesięcy, a otwiera je osoba z prawem „Parametry podatkowe firmy” albo administrator instalacji.");

        var marked = LegacyDocumentService.Marked(actor);
        var audit = new TaxItemStore(db, clock);
        var now = clock.GetUtcNow();
        foreach (var row in state.Closed)
        {
            db.DocumentChanges.Add(new DocumentChange("ClosedPeriod", row.Id, marked.Id, marked.Issuer, marked.Name, now, marked.CorrelationId, ClosedPeriodGuard.Snapshot(row), null));
            db.ClosedPeriods.Remove(row);
        }
        int[] Ids(string kind) => [.. state.Plan.Items.Where(x => x.Kind == kind).Select(x => x.Id)];
        // Kartę środka trwałego z historią usuwa AssetService.
        foreach (var x in state.Plan.Items.Where(x => x.Kind != LegacyRollbackKinds.Asset)) audit.Audit(x.Kind, x.Id, marked, Text(new { Rollback = x.Label }), null);

        var vat = Ids(LegacyRollbackKinds.VatEntry);
        await db.VatRegisterAmounts.Where(x => vat.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterMarkers.Where(x => vat.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryBases.Where(x => vat.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryLines.Where(x => vat.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryMarginSources.Where(x => vat.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntries.Where(x => vat.Contains(x.Id)).ExecuteDeleteAsync(ct);

        var kpir = Ids(LegacyRollbackKinds.Kpir);
        db.KpirEntries.RemoveRange(await db.KpirEntries.Where(x => kpir.Contains(x.Id)).ToListAsync(ct));
        var revenue = Ids(LegacyRollbackKinds.Revenue);
        db.RevenueEntries.RemoveRange(await db.RevenueEntries.Include(x => x.Amounts).Where(x => revenue.Contains(x.Id)).ToListAsync(ct));
        await db.SaveChangesAsync(ct);
        var inventories = Ids(LegacyRollbackKinds.Inventory);
        await db.KpirInventoryItems.Where(x => inventories.Contains(x.InventoryId)).ExecuteDeleteAsync(ct);
        await db.KpirInventories.Where(x => inventories.Contains(x.Id)).ExecuteDeleteAsync(ct);
        var cards = new AssetService(db, clock, rules);
        foreach (var id in Ids(LegacyRollbackKinds.Asset)) await cards.Remove(id, marked, ct);

        var products = Ids(LegacyRollbackKinds.Product);
        await db.Products.Where(x => products.Contains(x.Id)).ExecuteDeleteAsync(ct);
        await db.LegacyRecordLinks.Where(x => x.SourceTable == LegacyProductService.SourceTable && x.TargetType == LegacyProductService.TargetType && products.Contains(x.TargetId)).ExecuteDeleteAsync(ct);

        // Dokumenty po wpisach, które na nie wskazują. Faktura zostaje w skrzynce KSeF, traci tylko powiązanie (jak przy usuwaniu dokumentu).
        var documents = state.Plan.Documents;
        foreach (var id in documents) audit.Audit(LegacyDocumentService.TargetType, id, marked, Text(new { Rollback = "Wycofanie importu ze starego VATowca" }), null);
        await db.KsefInvoices.Where(x => x.DocumentId != null && documents.Contains(x.DocumentId.Value)).ExecuteUpdateAsync(u => u.SetProperty(x => x.DocumentId, (int?)null), ct);
        await DocumentStore.DeleteChildren(db, documents, ct);
        await db.Documents.Where(x => documents.Contains(x.Id)).ExecuteDeleteAsync(ct);

        // Powiązania z rekordami starego programu: usunięte rekordy wracają na listy importu jako do przeniesienia.
        await db.LegacyRecordLinks.Where(x => x.SourceTable == LegacyDocumentService.SourceTable && x.TargetType == LegacyDocumentService.TargetType && x.IsCreated && documents.Contains(x.TargetId)).ExecuteDeleteAsync(ct);
        await db.LegacyRecordLinks.Where(x => x.SourceTable == LegacyDocumentService.EntryTable && vat.Contains(x.TargetId)).ExecuteDeleteAsync(ct);
        foreach (var kind in new[] { LegacyRollbackKinds.Kpir, LegacyRollbackKinds.Revenue, LegacyRollbackKinds.Inventory })
        {
            var removed = Ids(kind);
            await db.LegacyRecordLinks.Where(x => x.SourceTable == LegacyLedgerService.SourceTable && x.TargetType == kind && removed.Contains(x.TargetId)).ExecuteDeleteAsync(ct);
        }
        var assets = Ids(LegacyRollbackKinds.Asset);
        await db.LegacyRecordLinks.Where(x => x.SourceTable == LegacyAssetService.SourceTable && x.TargetType == LegacyRollbackKinds.Asset && assets.Contains(x.TargetId)).ExecuteDeleteAsync(ct);

        // Wycofany import można przenieść jeszcze raz — kroki nie są już wstrzymane.
        foreach (var batch in await db.LegacyImportBatches.Where(x => x.State != LegacyImportBatch.Open).ToListAsync(ct))
        {
            audit.Audit("LegacyImportBatch", batch.Id, actor, Text(new { batch.State }), Text(new { State = LegacyImportBatch.Open }));
            batch.State = LegacyImportBatch.Open;
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return state.View;
    }
}
