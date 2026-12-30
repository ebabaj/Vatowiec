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

// ADR-080 §4.5, §4.8, §4.9: dokumenty starego programu z ewidencją VAT — plan, decyzje, przeniesienie porcjami i uzgodnienie VAT. Dokument połączony
// z istniejącym zostaje bez zmian; dochodzą najwyżej brakujące wiersze ewidencji.
public sealed class LegacyDocumentService(CompanyDbContext db, LegacyImportService imports, TimeProvider clock)
{
    internal const string SourceTable = "KD", EntryTable = "RV", TargetType = "Document", EntryType = "VatRegisterEntry", AuditPrefix = "legacy-";
    // Zmiana dokumentu w Vatowcu to także zmiana jego pól własnych i pól jego pozycji.
    private static readonly string[] OwnTypes = [TargetType, OwnFieldService.AuditType(OwnFieldPlaces.Document), OwnFieldService.AuditType(OwnFieldPlaces.DocumentLine)];
    // Porcja jednego żądania: dokumenty, ewidencja, powiązania i historia zapisują się razem, a klient widzi postęp zamiast czekać na całość.
    public const int PortionSize = 400;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);
    private static VatEntryException Stale() => Error(409, "legacy_plan_stale", "Lista dokumentów zmieniła się w tym czasie. Odśwież ją i sprawdź jeszcze raz.");
    private static string Text(object value) => JsonSerializer.Serialize(value, Json);

    private sealed record State(LegacyDocumentPlan[] Plans, Dictionary<int, string> Known, int? StartYear, int[] Years, string Token);

    private async Task<LegacyDocumentSetup> Setup(CancellationToken ct)
    {
        var mappings = await db.LegacyMappings.AsNoTracking().ToListAsync(ct);
        return new(
            mappings.Where(x => x.Kind == LegacyMappingKinds.DocumentKind).ToDictionary(x => x.SourceKey, x => x.DocumentKindId!.Value, StringComparer.Ordinal),
            await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Direction, ct),
            mappings.Where(x => x.Kind == LegacyMappingKinds.Vat).ToDictionary(x => x.SourceKey, x => new LegacyVatTarget(x.VatCategoryId!.Value, x.VatRateId, x.VatRegisterId), StringComparer.Ordinal),
            await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == LegacyContractorService.SourceTable).ToDictionaryAsync(x => x.SourceKey, x => x.TargetId, StringComparer.Ordinal, ct),
            (await db.Currencies.AsNoTracking().Select(x => x.Code).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal),
            await db.VatRegisters.AsNoTracking().ToDictionaryAsync(x => x.Id, x => new VatRegisterSetup(x.Id, x.Name ?? x.Code, x.Kind, x.DeductionPercent, x.FixedAssets,
                x.ApplyProportion, x.ReduceNetAmount, x.MarginPurchases), ct),
            await db.VatFaMappings.AsNoTracking().Where(x => x.SchemaVersion == JpkV7Fields.SchemaVersion).OrderBy(x => x.Id)
                .Select(x => new VatMapRow(x.VatCategoryId, x.VatRateId, x.NetField, x.VatField, x.NetSubsetField, x.BuyerNetField, x.BuyerVatField, x.AnnotationField, x.OutsideJpk)).ToListAsync(ct))
        {
            ReceiptInvoices = mappings.Where(x => x.IsReceiptInvoice).Select(x => x.SourceKey).ToHashSet(StringComparer.Ordinal),
            ReceiptInvoiceDescription = await db.DocumentDescriptionKinds.AsNoTracking().Where(x => x.Code == JpkV7Fields.InvoiceToReceipt).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct),
            PaymentMethods = await PaymentMethods.Load(db, ct),
            OwnFields = mappings.Where(x => x.Kind == LegacyMappingKinds.OwnField).Select(x => x.SourceKey).ToHashSet(StringComparer.Ordinal),
            SkippedContractors = (await db.LegacyContractorDecisions.AsNoTracking().Where(x => x.Action == LegacyContractorActions.Skip).Select(x => x.SourceKey).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal)
        };
    }

    // Dokumenty z decyzją „nie przenoś” — dla księgi i środków trwałych.
    internal static async Task<HashSet<string>> Skipped(CompanyDbContext db, CancellationToken ct) =>
        (await db.LegacyDocumentDecisions.AsNoTracking().Where(x => x.Action == LegacyDocumentActions.Skip).Select(x => x.SourceKey).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);

    // Znacznik zapisów importu w historii zmian.
    internal static VatEntryActor Marked(VatEntryActor actor) => (AuditPrefix + actor.CorrelationId) is var x ? actor with { CorrelationId = x.Length > 128 ? x[..128] : x } : actor;

    private async Task<State> Plan(LegacyPackage package, int? startYear, CancellationToken ct)
    {
        var sources = LegacyDocuments.Read(package, await Setup(ct));
        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => new { x.Symbol, x.Direction }, ct);
        var documents = await db.Documents.AsNoTracking().OrderBy(x => x.Id)
            .Select(x => new { x.Id, x.DocumentKindId, x.Number, x.NumberNormalized, x.IssueDate, x.KsefNumber, x.AuthorContractorId }).ToListAsync(ct);
        var parties = (await db.DocumentParties.AsNoTracking().Select(x => new { x.DocumentId, x.ContractorId }).ToListAsync(ct)).ToLookup(x => x.DocumentId, x => x.ContractorId);
        var entries = (await db.VatRegisterEntries.AsNoTracking().Select(x => new { x.Id, x.DocumentId, x.Register, x.Period, IsManual = x.ManualChangedAtUtc != null }).ToListAsync(ct)).ToLookup(x => x.DocumentId);
        var known = documents.Select(x => new LegacyKnownDocument(x.Id, kinds[x.DocumentKindId].Direction, x.NumberNormalized, x.IssueDate, x.KsefNumber,
            parties[x.Id].Append(x.AuthorContractorId ?? 0).ToHashSet(), entries[x.Id].Select(e => e.Register).ToHashSet(StringComparer.Ordinal))).ToArray();

        var links = await db.LegacyRecordLinks.AsNoTracking().Where(x => x.SourceTable == SourceTable || x.SourceTable == EntryTable).ToListAsync(ct);
        var entryLinks = links.Where(x => x.SourceTable == EntryTable).ToLookup(x => x.SourceKey[..x.SourceKey.IndexOf('|', StringComparison.Ordinal)], x => x.TargetId, StringComparer.Ordinal);
        var existing = documents.Select(x => x.Id).ToHashSet();
        var byKey = sources.ToDictionary(x => x.Key, StringComparer.Ordinal);
        // Zmian w Vatowcu szukamy tylko dla dokumentów zmienionych w starym programie.
        var suspects = links.Where(x => x.SourceTable == SourceTable && byKey.TryGetValue(x.SourceKey, out var source) && !source.IsUnchanged(Convert.ToHexString(x.SourceHash))).Select(x => x.TargetId).ToArray();
        var touched = (await db.DocumentChanges.AsNoTracking().Where(x => OwnTypes.Contains(x.RecordType) && suspects.Contains(x.RecordId) && !x.CorrelationId.StartsWith(AuditPrefix))
            .Select(x => x.RecordId).Distinct().ToListAsync(ct)).ToHashSet();
        var moved = links.Where(x => x.SourceTable == SourceTable).Select(x => new LegacyMovedDocument(x.SourceKey, x.TargetId, Convert.ToHexString(x.SourceHash), x.IsCreated,
            touched.Contains(x.TargetId) || entries[x.TargetId].Any(e => e.IsManual) || !entries[x.TargetId].Select(e => e.Id).ToHashSet().SetEquals(entryLinks[x.SourceKey]),
            [.. entries[x.TargetId].Select(e => e.Period).Distinct()], !existing.Contains(x.TargetId))).ToArray();
        var decisions = await db.LegacyDocumentDecisions.AsNoTracking().ToDictionaryAsync(x => x.SourceKey, x => new LegacyDocumentChoice(x.Action, x.DocumentId), StringComparer.Ordinal, ct);
        var closed = (await db.ClosedPeriods.AsNoTracking().Where(x => x.Area == ClosedPeriodAreas.Vat).Select(x => x.Period).ToListAsync(ct)).ToHashSet();
        var plans = LegacyDocumentPlanner.Plan(sources, known, moved, decisions, closed, startYear);
        // Skrót planu: to, co użytkownik widzi i zatwierdza, razem z treścią do zapisu — zmiana odpowiedników słowników też daje inny skrót.
        var token = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Text(plans.Select(x => new { x.Key, x.State, x.Choice, x.Proposal, x.DocumentId, x.Source?.Data, x.Source?.Entries })))));
        return new(plans, documents.ToDictionary(x => x.Id, x => $"{kinds[x.DocumentKindId].Symbol} {x.Number ?? "bez numeru"}{(x.IssueDate is { } d ? $" z {d:dd.MM.yyyy}" : "")}"), startYear,
            [.. sources.Select(x => x.Year).Distinct().Order()], token);
    }

    private static LegacyDocumentView Response(State state)
    {
        string Existing(int id) => state.Known.GetValueOrDefault(id) ?? $"dokument {id}";
        string Label(LegacyDocumentChoice x) => x.Action switch
        {
            LegacyDocumentActions.Create => "Nowy dokument",
            LegacyDocumentActions.Link => $"Ten sam co {Existing(x.DocumentId ?? 0)}",
            LegacyDocumentActions.Replace => "Zastąp treścią ze starego programu",
            LegacyDocumentActions.Skip => "Nie przenoś",
            _ => "Zostaw treść z Vatowca"
        };
        return new([.. state.Plans.Select(x =>
        {
            var s = x.Source;
            var hasVat = s?.VatPeriod is not null;
            return new LegacyDocumentRow(x.Key, s?.Date, s?.Kind ?? "", s?.Number ?? "", s?.ContractorName ?? "", s?.Amount, s?.VatPeriod, hasVat ? s!.Net : null, hasVat ? s!.Vat : null, x.State, x.Choice, x.Proposal,
                [.. x.Options.Select(o => new LegacyDocumentOption(o, Label(o)))], x.Choice is { } choice ? Label(choice) : x.DocumentId is { } id ? Existing(id) : "", x.Remark, x.IsDecided,
                x.DocumentId is { } known && state.Known.ContainsKey(known) ? known : null);
        })], state.Token, state.StartYear, state.Years);
    }

    public async Task<LegacyDocumentView> View(int batchId, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        return Response(await Plan(await imports.Package(batch, ct), batch.StartYear, ct));
    }

    // Pełny zapis dokumentu w starym programie — tylko do wglądu.
    public async Task<LegacySourceRecord> Source(int batchId, string? key, CancellationToken ct) =>
        LegacySource.Read(await imports.Package(batchId, ct), key ?? "") ?? throw Error(404, "legacy_document_not_found", "Nie ma takiego dokumentu w danych starego programu.");

    public async Task<LegacyDocumentView> SetStartYear(int batchId, LegacyStartYear? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value is null || value.Year is < 1990 or > 2100) throw Error(400, "validation_failed", "Podaj rok, od którego przenieść dokumenty, albo wybierz całą historię.");
        var package = await imports.Package(batchId, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        var batch = await db.LegacyImportBatches.SingleAsync(x => x.Id == batchId, ct);
        if (batch.StartYear != value.Year)
        {
            new TaxItemStore(db, clock).Audit("LegacyImportBatch", batch.Id, actor, Text(new { batch.StartYear }), Text(new { StartYear = value.Year }));
            batch.StartYear = (short?)value.Year;
            await db.SaveChangesAsync(ct);
        }
        var result = Response(await Plan(package, batch.StartYear, ct));
        await transaction.CommitAsync(ct);
        return result;
    }

    // Decyzje wielu dokumentów jednym zapisem; Choice = null cofa decyzję.
    public async Task<LegacyDocumentView> Decide(int batchId, LegacyDocumentDecisions? value, VatEntryActor actor, CancellationToken ct)
    {
        if (value?.Items is not { Length: > 0 and <= 50000 } items || items.Any(x => string.IsNullOrEmpty(x?.Key)) || items.Select(x => x.Key).Distinct(StringComparer.Ordinal).Count() != items.Length)
            throw Error(400, "validation_failed", "Wskaż dokumenty, każdy raz.");
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value.PlanToken) throw Stale();
        var plans = state.Plans.ToDictionary(x => x.Key, StringComparer.Ordinal);
        var rows = await db.LegacyDocumentDecisions.ToDictionaryAsync(x => x.SourceKey, StringComparer.Ordinal, ct);
        var audit = new TaxItemStore(db, clock);
        var changed = new List<(LegacyDocumentDecision Row, string? Before)>();
        foreach (var (key, choice) in items)
        {
            if (plans.GetValueOrDefault(key) is not { Source: not null } plan) throw Error(400, "validation_failed", $"Dokumentu {key} nie ma na liście.");
            var row = rows.GetValueOrDefault(key);
            var before = row is null ? null : Snapshot(row);
            if (choice is null)
            {
                if (row is null) continue;
                audit.Audit("LegacyDocumentDecision", row.Id, actor, before, null);
                db.LegacyDocumentDecisions.Remove(row);
                continue;
            }
            if (!plan.Options.Contains(choice)) throw Error(400, "validation_failed", $"Dokument {key}: wybierz jedną z możliwości z listy.");
            if (row is null) db.LegacyDocumentDecisions.Add(row = new LegacyDocumentDecision { SourceKey = key });
            (row.Action, row.DocumentId) = (choice.Action, choice.DocumentId);
            changed.Add((row, before));
        }
        await db.SaveChangesAsync(ct);
        foreach (var (row, before) in changed) audit.Audit("LegacyDocumentDecision", row.Id, actor, before, Snapshot(row));
        await db.SaveChangesAsync(ct);
        var result = Response(await Plan(package, batch.StartYear, ct));
        await transaction.CommitAsync(ct);
        return result;
    }

    private static string Snapshot(LegacyDocumentDecision x) => Text(new { x.SourceKey, x.Action, x.DocumentId });

    // Przenosi porcję gotowych dokumentów w jednej transakcji. Powtórzone żądanie nie utworzy drugiego dokumentu — po przeniesieniu zmienia się skrót planu.
    public async Task<LegacyDocumentMoved> Move(int batchId, LegacyDocumentMove? value, VatEntryActor actor, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await imports.Lock(batchId, ct);
        await CompanyWriteLock.Acquire(db, "DocumentCreate", ct);
        await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
        var state = await Plan(package, batch.StartYear, ct);
        if (state.Token != value?.PlanToken) throw Stale();
        var portion = LegacyDocumentPlanner.Portion(state.Plans, PortionSize);
        if (portion.Length == 0) throw Error(409, "legacy_nothing_ready", "Nie ma dokumentów gotowych do przeniesienia.");

        var marked = Marked(actor);
        var audit = new TaxItemStore(db, clock);
        var targets = state.Plans.Where(x => x.DocumentId is not null).ToDictionary(x => x.Key, x => x.DocumentId!.Value, StringComparer.Ordinal);
        LegacyDocumentPlan[] With(string action) => [.. portion.Where(x => x.Choice!.Action == action)];

        var created = With(LegacyDocumentActions.Create).Select(x => (Plan: x, Row: new Document())).ToArray();
        foreach (var (plan, row) in created) Header(row, plan.Source!.Data!.Header);
        db.Documents.AddRange(created.Select(x => x.Row));
        await db.SaveChangesAsync(ct);
        foreach (var (plan, row) in created) targets[plan.Key] = row.Id;
        foreach (var plan in With(LegacyDocumentActions.Link)) targets[plan.Key] = plan.Choice!.DocumentId!.Value;

        var replaced = With(LegacyDocumentActions.Replace);
        var own = await OwnLineValues.Keep(db, [.. replaced.Select(x => targets[x.Key])], ct);
        var before = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var plan in replaced)
        {
            var id = targets[plan.Key];
            before[plan.Key] = Text((await DocumentStore.Load(db, db.CurrentCompanyId!.Value, id, ct))!.Data);
            await RemoveEntries(id, plan.Key, marked, audit, ct);
            await DocumentStore.DeleteChildren(db, id, ct);
            Header(await db.Documents.SingleAsync(x => x.Id == id, ct), plan.Source!.Data!.Header);
        }
        var related = (await db.Contractors.AsNoTracking().Where(x => x.IsRelatedParty).Select(x => x.Id).ToListAsync(ct)).ToHashSet();
        var written = new List<(int Id, DocumentData Data)>();
        foreach (var plan in created.Select(x => x.Plan).Concat(replaced))
        {
            var data = plan.Source!.Data!;
            if (plan.Source.CorrectedKey is { } key && targets.TryGetValue(key, out var original)) data = data with { Relations = [.. data.Relations!.Select(x => x with { RelatedDocumentId = original })] };
            if (data.Parties!.Any(x => related.Contains(x.ContractorId))) data = await RelatedPartyMarker.Apply(db, data, ct);
            written.Add((targets[plan.Key], data));
            audit.Audit(TargetType, targets[plan.Key], marked, before.GetValueOrDefault(plan.Key), Text(data));
        }
        await DocumentStore.AddChildren(db, written, ct, own);
        foreach (var id in own.Lost.Select(x => x.DocumentId).Distinct())
        {
            var row = await db.Documents.SingleAsync(x => x.Id == id, ct);
            row.Attention = own.Attention(id, row.Attention);
        }
        own.Audit(db, (record, id, was, next) => new(record, id, marked.Id, marked.Issuer, marked.Name, clock.GetUtcNow(), marked.CorrelationId, was, next));
        await AddEntries(portion, targets, batch.Id, marked, audit, ct);
        await LegacyOwnFields.Fill(db, package, await LegacyOwnFields.Decisions(db, ct), SourceTable, created.Select(x => x.Plan).Concat(replaced).ToDictionary(x => x.Key, x => targets[x.Key], StringComparer.Ordinal),
            replaced.Select(x => targets[x.Key]).ToHashSet(), marked, clock.GetUtcNow(), ct);

        var keys = portion.Select(x => x.Key).ToArray();
        var links = await db.LegacyRecordLinks.Where(x => x.SourceTable == SourceTable && keys.Contains(x.SourceKey)).ToDictionaryAsync(x => x.SourceKey, StringComparer.Ordinal, ct);
        foreach (var plan in portion)
        {
            if (!links.TryGetValue(plan.Key, out var link))
                db.LegacyRecordLinks.Add(link = new LegacyRecordLink { SourceTable = SourceTable, SourceKey = plan.Key, TargetType = TargetType, IsCreated = plan.Choice!.Action == LegacyDocumentActions.Create });
            (link.SourceHash, link.TargetId, link.ImportBatchId) = (plan.Source!.Hash, targets[plan.Key], batch.Id);
        }
        foreach (var row in await db.LegacyDocumentDecisions.Where(x => keys.Contains(x.SourceKey)).ToListAsync(ct))
        {
            audit.Audit("LegacyDocumentDecision", row.Id, marked, Snapshot(row), null);
            db.LegacyDocumentDecisions.Remove(row);
        }
        await Settlements(package, batch.Id, ct);
        await db.SaveChangesAsync(ct);
        await KsefDocumentLinks.LinkByNumber(db, ct);
        var now = clock.GetUtcNow();
        await AdvanceLinks.Waiting(db, (record, id, was, linked) => new(record, id, marked.Id, marked.Issuer, marked.Name, now, marked.CorrelationId, was, linked), ct);
        var after = await Plan(package, batch.StartYear, ct);
        await transaction.CommitAsync(ct);
        return new(created.Length, With(LegacyDocumentActions.Link).Length, replaced.Length, after.Plans.Count(x => x.State == LegacyDocumentStates.Ready), Response(after));
    }

    private static void Header(Document x, DocumentHeaderData h)
    {
        (x.DocumentKindId, x.KsefNumber, x.CurrencyCode, x.AuthorContractorId, x.Number, x.TotalAmount) = (h.DocumentKindId, h.KsefNumber ?? x.KsefNumber, h.CurrencyCode, h.AuthorContractorId, h.Number, h.TotalAmount);
        (x.IssueDate, x.SaleDate, x.ReceivedDate, x.Description, x.Notes) = (h.IssueDate, h.SaleDate, h.ReceivedDate, h.Description, h.Notes);
    }

    private async Task RemoveEntries(int documentId, string key, VatEntryActor actor, TaxItemStore audit, CancellationToken ct)
    {
        var entries = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == documentId).ToListAsync(ct);
        var ids = entries.Select(x => x.Id).ToArray();
        if (await db.VatRegisterEntries.AnyAsync(x => x.RelatedEntryId != null && ids.Contains(x.RelatedEntryId.Value), ct))
            throw Error(409, "legacy_entry_used", $"Wiersz ewidencji VAT dokumentu {key} jest podstawą innego wiersza (np. zapłaty po uldze na złe długi). Najpierw wycofaj tamten wiersz.");
        foreach (var entry in entries) audit.Audit(EntryType, entry.Id, actor, Text(new { entry.DocumentId, entry.Register, entry.Period, entry.VatRegisterId, entry.EventKind }), null);
        await db.VatRegisterAmounts.Where(x => ids.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterMarkers.Where(x => ids.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryBases.Where(x => ids.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryLines.Where(x => ids.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryMarginSources.Where(x => ids.Contains(x.EntryId)).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntries.Where(x => ids.Contains(x.Id)).ExecuteDeleteAsync(ct);
        await db.LegacyRecordLinks.Where(x => x.SourceTable == EntryTable && x.SourceKey.StartsWith(key + "|")).ExecuteDeleteAsync(ct);
    }

    private async Task AddEntries(LegacyDocumentPlan[] portion, Dictionary<string, int> targets, int batchId, VatEntryActor actor, TaxItemStore audit, CancellationToken ct)
    {
        // Dokument połączony ma już ewidencję po tej stronie — zostaje ta z Vatowca.
        var linked = portion.Where(x => x.Choice!.Action == LegacyDocumentActions.Link).Select(x => targets[x.Key]).ToArray();
        var sides = (await db.VatRegisterEntries.AsNoTracking().Where(x => linked.Contains(x.DocumentId)).Select(x => new { x.DocumentId, x.Register }).ToListAsync(ct)).Select(x => (x.DocumentId, x.Register)).ToHashSet();
        var rows = portion.Where(x => x.Choice!.Action != LegacyDocumentActions.Keep)
            .SelectMany(x => x.Source!.Entries.Where(e => !sides.Contains((targets[x.Key], e.Register))).Select(e => (Plan: x, Source: e, Row: Entry(targets[x.Key], e)))).ToArray();
        // Dokument przywrócony po usunięciu w Vatowcu: powiązania dawnych wierszy ewidencji są już nieaktualne.
        foreach (var plan in portion.Where(x => x.Choice!.Action == LegacyDocumentActions.Create && x.DocumentId is not null))
            await db.LegacyRecordLinks.Where(x => x.SourceTable == EntryTable && x.SourceKey.StartsWith(plan.Key + "|")).ExecuteDeleteAsync(ct);
        db.VatRegisterEntries.AddRange(rows.Select(x => x.Row));
        await db.SaveChangesAsync(ct);
        foreach (var (plan, source, row) in rows)
        {
            db.VatRegisterAmounts.AddRange(source.Amounts.Select(x => new VatRegisterAmount { EntryId = row.Id, Field = x.Field, Amount = x.Amount }));
            db.VatRegisterMarkers.AddRange(source.Markers.Select(x => new VatRegisterMarker { EntryId = row.Id, Code = x }));
            db.VatRegisterEntryBases.AddRange(source.Bases.Select(x => new VatRegisterEntryBase
            { EntryId = row.Id, VatCategoryId = x.VatCategoryId, VatRateId = x.VatRateId, NetAmount = x.NetAmount, VatAmount = x.VatAmount }));
            db.LegacyRecordLinks.Add(new LegacyRecordLink
            {
                SourceTable = EntryTable,
                SourceKey = source.Key(plan.Key),
                SourceHash = plan.Source!.Hash,
                TargetType = EntryType,
                TargetId = row.Id,
                IsCreated = true,
                ImportBatchId = batchId
            });
            audit.Audit(EntryType, row.Id, actor, null, Text(new { row.DocumentId, Entry = source }));
        }
        await db.SaveChangesAsync(ct);
    }

    private static VatRegisterEntry Entry(int documentId, LegacyVatEntry x) => new()
    {
        DocumentId = documentId,
        Register = x.Register,
        VatRegisterId = x.VatRegisterId,
        Period = x.Period,
        LineNumber = x.LineNumber,
        SaleDate = x.SaleDate,
        IssueDate = x.IssueDate,
        ReceivedDate = x.ReceivedDate,
        EventKind = VatEntryEventKind.Imported,
        ExportToJpk = x.ExclusionReason is null,
        ExclusionReason = x.ExclusionReason,
        DeductionPercent = x.DeductionPercent,
        ExchangeRate = x.ExchangeRate
    };

    // Historia rozliczeń VAT starego programu: zawsze taka, jak w ostatnio przenoszonej paczce.
    private async Task Settlements(LegacyPackage package, int batchId, CancellationToken ct)
    {
        var rows = await db.LegacyVatSettlements.ToDictionaryAsync(x => (x.Period, x.IsQuarterly), ct);
        foreach (var x in LegacyVatComparison.Settlements(package))
        {
            if (!rows.TryGetValue((x.Period, x.IsQuarterly), out var row)) db.LegacyVatSettlements.Add(row = new LegacyVatSettlement { Period = x.Period, IsQuarterly = x.IsQuarterly, ImportBatchId = batchId });
            if ((row.OutputTax, row.InputTax, row.CarryForward) == (x.OutputTax, x.InputTax, x.CarryForward)) continue;
            (row.OutputTax, row.InputTax, row.CarryForward, row.ImportBatchId) = (x.OutputTax, x.InputTax, x.CarryForward, batchId);
        }
    }

    public async Task<LegacyVatCheck> VatCheck(int batchId, CancellationToken ct)
    {
        var batch = await imports.Batch(batchId, ct);
        var package = await imports.Package(batch, ct);
        var state = await Plan(package, batch.StartYear, ct);
        var entries = await db.VatRegisterEntries.AsNoTracking().Select(x => new { x.Id, x.DocumentId, x.Register, x.Period, x.ExchangeRate }).ToListAsync(ct);
        var bases = (await db.VatRegisterEntryBases.AsNoTracking().Select(x => new { x.EntryId, x.NetAmount, x.VatAmount }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => (x.NetAmount, x.VatAmount));
        var amounts = (await db.VatRegisterAmounts.AsNoTracking().Select(x => new { x.EntryId, x.Field, x.Amount }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => new VatRegisterAmountItem(x.Field, x.Amount));
        var current = entries.Select(x =>
        {
            var (net, vat) = LegacyVatComparison.Amounts(x.Register, x.ExchangeRate, [.. bases[x.Id]], [.. amounts[x.Id]]);
            return new LegacyVatNewEntry(x.DocumentId, x.Register, x.Period, net, vat);
        }).ToArray();
        var isQuarterly = await db.CompanyProfiles.AsNoTracking().Select(x => x.JpkVatForm).SingleOrDefaultAsync(ct) == JpkVatForm.Quarterly;
        var last = LegacyVatComparison.Settlements(package).LastOrDefault(x => x.IsQuarterly == isQuarterly && x.CarryForward >= 0);
        return new(LegacyVatComparison.Compare(package, state.Plans, current, batch.StartYear), last?.CarryForward > 0 ? last.Period : null, last?.CarryForward > 0 ? last.CarryForward : null);
    }
}
