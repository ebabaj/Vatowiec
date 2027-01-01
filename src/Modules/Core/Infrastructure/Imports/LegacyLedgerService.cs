using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Application.Legacy;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Imports;

// ADR-080 §4.6, §4.8: księga, ewidencja przychodów i remanenty starego programu — plan, przeniesienie porcjami, rozstrzygnięcie zmian i uzgodnienie
// podatku dochodowego. Wpis dodany w Vatowcu poza importem zostaje. Zapis pod blokadą księgi („Kpir”), z dawną Lp. (decyzja właściciela, §9 pkt 5).
public sealed class LegacyLedgerService(CompanyDbContext db, LegacyImportService imports, TaxRuleBook rules, TimeProvider clock)
{
    internal const string SourceTable = "KP";
    public const int PortionSize = 400;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static VatEntryException Stale() => Error(409, "legacy_plan_stale", "Lista wpisów zmieniła się w tym czasie. Odśwież ją i sprawdź jeszcze raz.");
    private static string Text(object value) => JsonSerializer.Serialize(value, Json);

    private sealed record State(LegacyLedgerPlan[] Plans, LegacyTaxForm[] Forms, string Token, Func<int, LegacyFormSetting?> FormFor);

    private static string RecordType(string target) => target switch { LegacyLedgerTargets.Kpir => "KpirEntry", LegacyLedgerTargets.Revenue => "RevenueEntry", _ => "KpirInventory" };

    private async Task<State> Plan(LegacyPackage package, int? startYear, CancellationToken ct)
    {
        var categories = await db.AccountingCategories.AsNoTracking().Select(x => new KpirCategory(x.Id, x.Code, x.Name, x.KpirField, x.ResearchCost, x.LumpSumRate, x.CostPercent)).ToDictionaryAsync(x => x.Id, ct);
        var mappings = await db.LegacyMappings.AsNoTracking().Where(x => x.Kind == LegacyMappingKinds.Category).Select(x => new { x.SourceKey, x.AccountingCategoryId }).ToListAsync(ct);
        var years = (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.IncomeTaxForm }).ToListAsync(ct)).Select(x => new { Period = x.Year * 100 + x.FromMonth, x.IncomeTaxForm }).ToArray();
        LegacyFormSetting? FormFor(int period) => TaxYearSettingRules.EffectiveFor(years, x => x.Period, period) is { } x ? new(x.IncomeTaxForm, x.Period) : null;

        var links = await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == SourceTable || x.SourceTable == LegacyDocumentService.SourceTable || x.SourceTable == LegacyContractorService.SourceTable)
            .Select(x => new { x.SourceTable, x.SourceKey, x.SourceHash, x.TargetType, x.TargetId }).ToListAsync(ct);
        var ledger = await db.KpirEntries.AsNoTracking().Select(x => new { x.Id, x.DocumentId }).ToListAsync(ct);
        var revenue = await db.RevenueEntries.AsNoTracking().Select(x => new { x.Id, x.DocumentId }).ToListAsync(ct);
        var inventories = await db.KpirInventories.AsNoTracking().Select(x => new { x.Id, x.Date }).ToListAsync(ct);
        var present = new Dictionary<string, HashSet<int>>
        {
            [RecordType(LegacyLedgerTargets.Kpir)] = [.. ledger.Select(x => x.Id)],
            [RecordType(LegacyLedgerTargets.Revenue)] = [.. revenue.Select(x => x.Id)],
            [RecordType(LegacyLedgerTargets.Inventory)] = [.. inventories.Select(x => x.Id)]
        };
        var types = present.Keys.ToArray();
        var touched = (await db.DocumentChanges.AsNoTracking().Where(x => types.Contains(x.RecordType) && !x.CorrelationId.StartsWith(LegacyDocumentService.AuditPrefix))
            .Select(x => new { x.RecordType, x.RecordId }).Distinct().ToListAsync(ct)).Select(x => (x.RecordType, x.RecordId)).ToHashSet();
        var own = links.Where(x => x.SourceTable == SourceTable).ToArray();
        var moved = own.Select(x => new LegacyMovedEntry(x.SourceKey, Target(x.TargetType), x.TargetId, x.SourceHash.All(b => b == 0) ? "" : Convert.ToHexString(x.SourceHash),
            !present[x.TargetType].Contains(x.TargetId), touched.Contains((x.TargetType, x.TargetId)))).ToArray();
        // Wpisy spoza importu: dokument, który już je ma, zostaje bez zmian.
        var imported = own.Select(x => (x.TargetType, x.TargetId)).ToHashSet();
        var existing = new Dictionary<int, string>();
        foreach (var x in ledger.Where(x => !imported.Contains(("KpirEntry", x.Id)))) existing[x.DocumentId] = LegacyLedgerTargets.Label(LegacyLedgerTargets.Kpir);
        foreach (var x in revenue.Where(x => x.DocumentId is not null && !imported.Contains(("RevenueEntry", x.Id)))) existing[x.DocumentId!.Value] = LegacyLedgerTargets.Label(LegacyLedgerTargets.Revenue);

        var documents = (await db.Documents.AsNoTracking().Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        var closed = (await db.ClosedPeriods.AsNoTracking().Where(x => x.Area == ClosedPeriodAreas.Pit).Select(x => x.Period).ToListAsync(ct)).ToHashSet();
        var setup = new LegacyLedgerSetup(mappings.ToDictionary(x => x.SourceKey, x => x.AccountingCategoryId is { } id ? categories.GetValueOrDefault(id) : null, StringComparer.Ordinal), FormFor, rules, closed,
            links.Where(x => x.SourceTable == LegacyDocumentService.SourceTable && documents.Contains(x.TargetId)).ToDictionary(x => x.SourceKey, x => x.TargetId, StringComparer.Ordinal),
            links.Where(x => x.SourceTable == LegacyContractorService.SourceTable).ToDictionary(x => x.SourceKey, x => x.TargetId, StringComparer.Ordinal), existing,
            inventories.Where(x => !imported.Contains(("KpirInventory", x.Id))).Select(x => x.Date).ToHashSet())
        {
            SkippedDocuments = await LegacyDocumentService.Skipped(db, ct)
        };
        var plans = LegacyLedger.Plan(package, setup, moved, startYear);
        var forms = LegacyLedger.Forms(package, startYear, FormFor);
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text(new { Plans = plans.Select(x => new { x.Key, x.State, x.Hash, x.DocumentId, Target = x.Moved?.TargetId }), forms }))));
        return new(plans, forms, token, FormFor);
    }

    private static string Target(string type) => type switch { "KpirEntry" => LegacyLedgerTargets.Kpir, "RevenueEntry" => LegacyLedgerTargets.Revenue, _ => LegacyLedgerTargets.Inventory };

    private static LegacyLedgerView Response(State state) => new([.. state.Plans.Select(x => new LegacyLedgerRow(x.Key, x.State, x.Target.Length == 0 ? null : x.Target, x.Period, x.Number, x.Date, x.Kind,
        x.ProofNumber, x.Contractor, x.Revenue, x.Cost, x.Remark, x.DocumentId) { CanUseOld = x.Entry is not null })], state.Forms, state.Token);

    public async Task<LegacyLedgerView> View(int batchId, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        return Response(await Plan(await imports.Package(batch, ct), batch.StartYear, ct));
    }

    // Formy opodatkowania ze starego programu dla miesięcy, dla których w Vatowcu nic nie ustalono. Istniejących ustawień nie zmienia.
    public async Task<LegacyLedgerView> AcceptForms(int batchId, LegacyLedgerMove? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, "CompanyProfile", ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value?.PlanToken) throw Stale();
        var missing = state.Forms.Where(x => x.IsMissing).ToArray();
        if (missing.Length == 0) throw Error(409, "legacy_nothing_ready", "Formy opodatkowania są już ustalone.");
        foreach (var form in missing)
        {
            var row = new TaxYearSetting { Year = (short)(form.Period / 100), FromMonth = (byte)(form.Period % 100), IncomeTaxForm = form.Form!, Notes = "Ze starego VATowca" };
            db.TaxYearSettings.Add(row);
            db.CompanyProfileChanges.Add(new CompanyProfileChange(actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), Marked(actor).CorrelationId, "{}",
                JsonSerializer.Serialize(new { TaxYearSetting = new { row.Year, row.FromMonth, row.IncomeTaxForm, row.AdvancePayments, row.VatStatus, row.LumpSumRate, row.Notes } })));
        }
        await db.SaveChangesAsync(ct);
        var result = Response(await Plan(package, batch.StartYear, ct));
        await transaction.CommitAsync(ct);
        return result;
    }

    private static VatEntryActor Marked(VatEntryActor actor) => LegacyDocumentService.Marked(actor);

    // Przenosi porcję gotowych wpisów, od najstarszych miesięcy, w jednej transakcji.
    public async Task<LegacyLedgerMoved> Move(int batchId, LegacyLedgerMove? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value?.PlanToken) throw Stale();
        var portion = state.Plans.Where(x => x.State == LegacyLedgerStates.Ready).Take(PortionSize).ToArray();
        if (portion.Length == 0) throw Error(409, "legacy_nothing_ready", "Nie ma wpisów gotowych do przeniesienia.");
        await Write(portion, batch.Id, Marked(actor), ct);
        var after = await Plan(package, batch.StartYear, ct);
        await transaction.CommitAsync(ct);
        return new(portion.Count(x => x.Moved is null), portion.Count(x => x.Moved is not null), after.Plans.Count(x => x.State == LegacyLedgerStates.Ready), Response(after));
    }

    // Wpis zmieniony w obu programach albo wycofany w Vatowcu: wraca wersja ze starego programu albo zostaje stan z Vatowca.
    public async Task<LegacyLedgerView> Resolve(int batchId, LegacyLedgerResolve? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value?.PlanToken) throw Stale();
        if (state.Plans.FirstOrDefault(x => x.Key == value.Key) is not { Moved: { } moved, State: LegacyLedgerStates.Changed or LegacyLedgerStates.Withdrawn } plan)
            throw Error(409, "legacy_plan_stale", "Ten wpis nie wymaga już decyzji. Odśwież listę.");
        if (value.UseOld)
        {
            if (plan.Entry is null) throw Error(409, "legacy_entry_waits", plan.Remark ?? "Wpisu nie można teraz przenieść ze starego programu.");
            if (plan.Target != LegacyLedgerTargets.Inventory && plan.DocumentId is null) throw Error(409, "legacy_entry_waits", "Najpierw przenieś dokument w zakładce „Dokumenty”.");
            await Write([plan], batch.Id, Marked(actor), ct);
        }
        else if (plan.State == LegacyLedgerStates.Changed)
        {
            // Zostaje wersja z Vatowca; zapisany skrót mówi, że tę zmianę już uwzględniono.
            var link = await db.LegacyRecordLinks.SingleAsync(x => x.SourceTable == SourceTable && x.SourceKey == plan.Key, ct);
            (link.SourceHash, link.ImportBatchId) = (HashBytes(plan.Hash), batch.Id);
            new TaxItemStore(db, clock).Audit("LegacyRecordLink", link.Id, Marked(actor), Text(new { Hash = moved.Hash }), Text(new { plan.Hash, Kept = true }));
            await db.SaveChangesAsync(ct);
        }
        var result = Response(await Plan(package, batch.StartYear, ct));
        await transaction.CommitAsync(ct);
        return result;
    }

    // Pusty skrót — dokument nie daje już wpisu.
    private static byte[] HashBytes(string hash) => hash.Length == 0 ? new byte[32] : Convert.FromHexString(hash);

    private async Task Write(LegacyLedgerPlan[] portion, int batchId, VatEntryActor actor, CancellationToken ct)
    {
        var audit = new TaxItemStore(db, clock);
        // Inne miesiące odświeżanych wpisów też nie mogą być zamknięte.
        var old = portion.Where(x => x.Moved is { IsDeleted: false }).Select(x => x.Moved!).ToArray();
        int[] Ids(string target) => [.. old.Where(x => x.Target == target).Select(x => x.TargetId)];
        var (kpirIds, revenueIds, inventoryIds) = (Ids(LegacyLedgerTargets.Kpir), Ids(LegacyLedgerTargets.Revenue), Ids(LegacyLedgerTargets.Inventory));
        var kpir = await db.KpirEntries.AsTracking().Where(x => kpirIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var revenue = await db.RevenueEntries.AsTracking().Where(x => revenueIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var inventories = await db.KpirInventories.AsTracking().Where(x => inventoryIds.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var periods = kpir.Values.Select(x => x.Period).Concat(revenue.Values.Select(x => x.Period)).Concat(inventories.Values.Select(x => x.Date.Year * 100 + x.Date.Month)).Concat(portion.Select(x => x.Period));
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, periods.Distinct(), ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        // Odświeżany wpis jest zastępowany nowym: mógł zmienić miesiąc, formę albo stawki.
        foreach (var x in kpir.Values) { audit.Audit("KpirEntry", x.Id, actor, KpirEntryService.Snapshot(x), null); db.KpirEntries.Remove(x); }
        foreach (var x in revenue.Values) { audit.Audit("RevenueEntry", x.Id, actor, RevenueEntryService.Snapshot(x), null); db.RevenueEntries.Remove(x); }
        foreach (var x in inventories.Values) { audit.Audit("KpirInventory", x.Id, actor, Text(new { x.Date, x.Reason, x.Notes }), null); db.KpirInventories.Remove(x); }
        if (old.Length > 0) await db.SaveChangesAsync(ct);

        var views = new Dictionary<(int, DateOnly), KpirCounterparty>();
        foreach (var day in portion.Where(x => x.Entry!.ContractorId is not null).GroupBy(x => x.Entry!.PartyDate))
            foreach (var view in await DocumentStore.PartyViews(db, day.Select(x => x.Entry!.ContractorId!.Value), day.Key, ct))
                views[(view.ContractorId, day.Key)] = new(view.CountryCode, view.TaxId, view.VatEuId, view.Name, view.Address);
        var documentIds = portion.Select(x => x.DocumentId).OfType<int>().ToArray();
        var ksef = await db.Documents.AsNoTracking().Where(x => documentIds.Contains(x.Id) && x.KsefNumber != null).ToDictionaryAsync(x => x.Id, x => x.KsefNumber, ct);

        var rows = new List<(LegacyLedgerPlan Plan, object Row, Func<int> Id)>();
        var kept = await KeptPartyNumbers.Read(db, documentIds, ct);
        foreach (var plan in portion)
        {
            var x = plan.Entry!;
            var party = x.ContractorId is { } id ? views.GetValueOrDefault((id, x.PartyDate)) : null;
            if (party is not null && plan.DocumentId is { } document && kept.Of(document, x.ContractorId!.Value) is { } number) party = party with { TaxId = number.TaxId, VatEuId = number.VatEuId };
            switch (x.Target)
            {
                case LegacyLedgerTargets.Kpir:
                    var draft = x.Kpir! with
                    {
                        KsefNumber = ksef.GetValueOrDefault(plan.DocumentId!.Value),
                        CounterpartyTaxId = KpirEntryCalculator.TaxId(party),
                        CounterpartyCountryCode = KpirEntryCalculator.Country(party),
                        CounterpartyName = party?.Name,
                        CounterpartyAddress = party?.Address
                    };
                    var entry = KpirEntryService.Imported(plan.DocumentId.Value, draft, x.Number);
                    db.KpirEntries.Add(entry);
                    rows.Add((plan, entry, () => entry.Id));
                    break;
                case LegacyLedgerTargets.Revenue:
                    var record = new RevenueEntry
                    {
                        DocumentId = plan.DocumentId,
                        Period = x.Period,
                        EntryDate = x.Date,
                        RevenueDate = x.Date,
                        ProofNumber = KpirEntryCalculator.Text(x.ProofNumber, 256),
                        KsefNumber = ksef.GetValueOrDefault(plan.DocumentId!.Value),
                        CounterpartyTaxId = KpirEntryCalculator.TaxId(party),
                        CounterpartyCountryCode = KpirEntryCalculator.Country(party),
                        LegacyNumber = x.Number
                    };
                    record.Amounts.AddRange(x.Amounts!.Select(a => new RevenueEntryAmount { Rate = a.Rate, Amount = a.Amount }));
                    db.RevenueEntries.Add(record);
                    rows.Add((plan, record, () => record.Id));
                    break;
                default:
                    var inventory = new KpirInventory { Date = x.Date, Reason = x.Date.Month == 1 ? KpirInventoryReasons.YearStart : KpirInventoryReasons.YearEnd, Notes = "Wartość remanentu ze starego VATowca, bez pozycji." };
                    db.KpirInventories.Add(inventory);
                    rows.Add((plan, inventory, () => inventory.Id));
                    break;
            }
        }
        await db.SaveChangesAsync(ct);
        foreach (var (plan, row, id) in rows)
        {
            if (row is KpirInventory)
                db.KpirInventoryItems.Add(new KpirInventoryItem { InventoryId = id(), Ordinal = 1, Kind = KpirInventoryKinds.TradeGoods, Name = "Remanent ze starego VATowca", Quantity = 1, UnitPrice = plan.Entry!.InventoryValue });
            audit.Audit(RecordType(plan.Entry!.Target), id(), actor, null, row switch
            {
                KpirEntry x => KpirEntryService.Snapshot(x),
                RevenueEntry x => RevenueEntryService.Snapshot(x),
                _ => Text(new { plan.Date, plan.Entry.InventoryValue })
            });
        }
        var keys = portion.Select(x => x.Key).ToArray();
        var links = await db.LegacyRecordLinks.Where(x => x.SourceTable == SourceTable && keys.Contains(x.SourceKey)).ToDictionaryAsync(x => x.SourceKey, StringComparer.Ordinal, ct);
        foreach (var (plan, _, id) in rows)
        {
            if (!links.TryGetValue(plan.Key, out var link)) db.LegacyRecordLinks.Add(link = new LegacyRecordLink { SourceTable = SourceTable, SourceKey = plan.Key, IsCreated = true });
            (link.TargetType, link.TargetId, link.SourceHash, link.ImportBatchId) = (RecordType(plan.Entry!.Target), id(), HashBytes(plan.Hash), batchId);
        }
        await db.SaveChangesAsync(ct);
    }

    public async Task<LegacyTaxCheck> TaxCheck(int batchId, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        var state = await Plan(package, batch.StartYear, ct);
        var ledger = await db.KpirEntries.AsNoTracking().Select(x => new
        {
            x.Period,
            x.DocumentId,
            Revenue = (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0),
            Cost = (x.PurchaseGoods ?? 0) + (x.IncidentalCosts ?? 0) + (x.Salaries ?? 0) + (x.OtherExpenses ?? 0)
        }).ToListAsync(ct);
        var revenue = await db.RevenueEntries.AsNoTracking().Select(x => new { x.Period, x.DocumentId, Revenue = x.Amounts.Sum(a => a.Amount) }).ToListAsync(ct);
        return new(LegacyLedger.Compare(package, state.Plans, [.. ledger.Select(x => (x.Period, (int?)x.DocumentId, x.Revenue, x.Cost)), .. revenue.Select(x => (x.Period, x.DocumentId, x.Revenue, 0m))], state.FormFor));
    }
}
