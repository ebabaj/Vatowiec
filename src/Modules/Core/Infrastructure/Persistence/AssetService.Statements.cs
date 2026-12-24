using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.SharedContracts;

using static Vatowiec.Core.Infrastructure.Persistence.TaxItemStore;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-087 §5, §7: „Odpisy miesiąca” i korekty. Zestawienie, dokument, wpis księgi i odpisy zapisują się razem albo wcale; na ryczałcie
// dokumentu i wpisu nie ma. Ponowienie operacji zwraca zapisane zestawienie.
public sealed partial class AssetService
{
    private sealed record Row(Loaded Asset, AssetPlanRow Plan, AssetPlan All, string? Problem)
    {
        public AssetProposalRow Item => new(Asset.Card.Id, Asset.Card.InventoryNumber, Asset.Card.Name, Plan.Kind, Plan.Amount, Plan.Cost, Plan.Notes, Problem);
    }

    public async Task<AssetProposal> Propose(int period, CancellationToken ct) => (await Prepare(period, ct)).Proposal;

    private async Task<(AssetProposal Proposal, Row[] Rows)> Prepare(int period, CancellationToken ct)
    {
        if (!TablePeriods.ValidMonth(period)) throw new VatEntryException(400, "validation_failed", "Wybierz miesiąc odpisów.", new() { ["Period"] = ["Miesiąc RRRRMM."] });
        var all = await LoadAll(ct);
        var form = await Forms(ct);
        var (inLedger, blocking) = await Writable(period, form, ct);
        var info = new List<string>();
        var rows = new List<Row>();
        foreach (var asset in all.Where(x => x.Data.IsDepreciated))
        {
            var plan = AssetCard.Plan(asset.Data, asset.Active, asset.Booked, Context(book, form, all, asset.Card.Id));
            if (plan.Blocking.Length > 0)
            {
                if (asset.Data.EntryPeriod is not { } entry || entry < period) rows.Add(new(asset, new(period, AssetWriteOffKinds.Regular, 0, 0, false, asset.Data.InitialValue, 0), plan, string.Join(" ", plan.Blocking)));
                continue;
            }
            if (plan.Difference != 0 || plan.CostDifference != 0) info.Add($"{asset.Card.InventoryNumber} {asset.Card.Name}: zatwierdzone odpisy różnią się od planu — zapisz korektę na karcie.");
            var due = plan.Rows.Where(x => !x.Booked && x.Period == period).ToArray();
            if (due.Length == 0) continue;
            var earlier = plan.Rows.FirstOrDefault(x => !x.Booked && x.Period < period);
            var problem = earlier is not null ? $"Najpierw zatwierdź odpisy za {ClosedPeriodAreas.Month(earlier.Period)}." : inLedger && due.Any(x => x.Cost > 0) ? await CostInLedger(asset.Data, ct) : null;
            rows.AddRange(due.Select(x => new Row(asset, x, plan, problem)));
        }
        if (period > Today) info.Add($"{ClosedPeriodAreas.Month(period)} jeszcze się nie zaczął — zatwierdzasz odpisy z góry.");
        if (!inLedger && blocking.Count == 0 && rows.Count > 0) info.Add("W tym miesiącu firma nie prowadzi księgi: odpisy zmniejszą wartość netto środków, ale nie będą kosztem i nie powstanie dokument (art. 22n ust. 5).");
        var ready = rows.Where(x => x.Problem is null).ToArray();
        var token = Hash(new { period, inLedger, Rows = ready.Select(x => new { x.Asset.Card.Id, x.Plan.Kind, Amount = Amount(x.Plan.Amount), Cost = Amount(x.Plan.Cost) }) });
        var (kind, category) = inLedger ? await Suggested(ct) : (null, null);
        return (new(period, [.. rows.Select(x => x.Item)], inLedger, [.. blocking], [.. info], token, ready.Length == 0 ? null : await Number(period, "AM", ct), kind, category), ready);
    }

    // Zamknięty okres PIT i nieustalona forma opodatkowania wstrzymują zapis; forma bez księgi — odpisy bez dokumentu.
    private async Task<(bool InLedger, List<string> Blocking)> Writable(int period, Func<int, string?> form, CancellationToken ct)
    {
        var blocking = new List<string>();
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [period], ct) is { } closed) blocking.Add(closed);
        if (form(period) is not { } value) blocking.Add($"Nie ustalono formy opodatkowania na {ClosedPeriodAreas.Month(period)} (Ustawienia firmy → Podatki) — od niej zależy, czy odpis jest kosztem.");
        else return (IncomeTaxForms.KeepsKpir(value), blocking);
        return (false, blocking);
    }

    // Rodzaj dokumentu i kategoria: jak w poprzednim zestawieniu, a przy pierwszym — polecenie księgowania i „Amortyzacja”.
    private async Task<(int? Kind, int? Category)> Suggested(CancellationToken ct)
    {
        var last = await db.AssetStatements.AsNoTracking().Where(x => x.DocumentId != null).OrderByDescending(x => x.Id).Select(x => x.DocumentId).FirstOrDefaultAsync(ct);
        var kind = last is null ? null : await db.Documents.AsNoTracking().Where(x => x.Id == last).Select(x => (int?)x.DocumentKindId).SingleOrDefaultAsync(ct);
        var category = last is null ? null : await (from l in db.DocumentLines.AsNoTracking()
                                                    join c in db.AccountingCategories.AsNoTracking() on l.AccountingCategoryId equals c.Id
                                                    where l.DocumentId == last && c.KpirField != null
                                                    orderby l.Id
                                                    select (int?)c.Id).FirstOrDefaultAsync(ct);
        return (kind ?? await db.DocumentKinds.AsNoTracking().Where(x => x.Symbol == AssetDictionaryCodes.DocumentKind && x.IsActive).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct),
            category ?? await db.AccountingCategories.AsNoTracking().Where(x => x.Code == AssetDictionaryCodes.Depreciation && x.IsActive).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct));
    }

    private async Task<string> Number(int period, string prefix, CancellationToken ct)
    {
        var number = $"{prefix}/{period % 100:00}/{period / 100}";
        var taken = (await db.AssetStatements.AsNoTracking().Where(x => x.Number.StartsWith(number)).Select(x => x.Number).ToListAsync(ct)).ToHashSet(StringComparer.OrdinalIgnoreCase);
        for (var n = 1; ; n++)
            if ((n == 1 ? number : $"{number}/{n}") is var candidate && !taken.Contains(candidate)) return candidate;
    }

    public async Task<AssetStatementItem> Approve(AssetStatementRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        var operation = Operation(request?.OperationId);
        var hash = Hash(new { request!.Period, request.Token, request.DocumentKindId, request.CategoryId });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await Previous<Saved>(StatementKind, operation, hash, actor, ct) is { } done) return await Statement(done.Id, ct);
        var (proposal, rows) = await Prepare(request.Period, ct);
        if (proposal.Blocking.Length > 0) throw Error(409, "assets_blocked", string.Join(" ", proposal.Blocking));
        if (rows.Length == 0) throw Error(409, "assets_nothing_to_book", $"Nie ma odpisów do zatwierdzenia za {ClosedPeriodAreas.Month(request.Period)} — mogła je już zatwierdzić inna osoba. Odśwież listę.");
        if (proposal.Token != request.Token) throw Error(409, "asset_proposal_changed", "Dane środków zmieniły się po przygotowaniu listy. Odśwież odpisy miesiąca i sprawdź je jeszcze raz.");
        var month = ClosedPeriodAreas.Month(request.Period);
        var id = await Book(request.Period, AssetStatementKinds.Monthly, proposal.Number!, proposal.InLedger, $"Zestawienie odpisów amortyzacyjnych za {month}", $"Odpisy amortyzacyjne za {month}", null,
            [.. rows.Select(x => (x.Asset, x.Plan.Kind, x.Plan.Amount, x.Plan.Cost))], request.DocumentKindId ?? proposal.DocumentKindId, request.CategoryId ?? proposal.CategoryId, actor, ct);
        Remember(StatementKind, operation, hash, new Saved(id), actor);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await Statement(id, ct);
    }

    // Korekta: różnica między zasadami z karty a zatwierdzonymi odpisami, zapisana w miesiącu wybranym przez użytkownika (§5 „Poprawki”).
    public async Task<AssetStatementItem> Correct(AssetCorrectionRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        var operation = Operation(request?.OperationId);
        var reason = Text(request!.Reason);
        if (reason is null or { Length: > 500 } || !TablePeriods.ValidMonth(request.Period))
            throw new VatEntryException(400, "validation_failed", "Podaj miesiąc i przyczynę korekty.", new() { ["Reason"] = ["Przyczyna korekty (do 500 znaków) trafia do opisu w księdze."] });
        var hash = Hash(new { request.AssetId, request.Period, reason, request.DocumentKindId, request.CategoryId });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await Previous<Saved>(StatementKind, operation, hash, actor, ct) is { } done) return await Statement(done.Id, ct);
        var all = await LoadAll(ct);
        var asset = all.SingleOrDefault(x => x.Card.Id == request.AssetId) ?? throw Missing();
        if (Version(asset.Card.RowVersion) != request.RowVersion) throw Error(409, "asset_conflict", "Ktoś zmienił tę kartę. Odśwież ją i ponów zmianę.");
        var form = await Forms(ct);
        var (inLedger, blocking) = await Writable(request.Period, form, ct);
        if (blocking.Count > 0) throw Error(409, "assets_blocked", string.Join(" ", blocking));
        var plan = AssetCard.Plan(asset.Data, asset.Active, asset.Booked, Context(book, form, all, asset.Card.Id));
        if (plan.Blocking.Length > 0) throw Error(409, "assets_blocked", string.Join(" ", plan.Blocking));
        if (plan.Difference == 0 && plan.CostDifference == 0) throw Error(409, "assets_nothing_to_book", "Zatwierdzone odpisy zgadzają się z planem — nie ma czego korygować.");
        if (plan.Rows.FirstOrDefault(x => !x.Booked && x.Period <= request.Period) is { } missing)
            throw Error(409, "assets_unbooked_months", $"Najpierw zatwierdź odpisy za {ClosedPeriodAreas.Month(missing.Period)}, potem zapisz korektę w {ClosedPeriodAreas.Month(request.Period)}.");
        if (!inLedger && plan.CostDifference != 0) throw Error(409, "assets_correction_not_in_ledger", "Różnica dotyczy także kosztów, a w tym miesiącu firma nie prowadzi księgi. Wybierz miesiąc, w którym ją prowadziła.");
        var number = await Number(request.Period, "AM-K", ct);
        var (suggestedKind, suggestedCategory) = inLedger ? await Suggested(ct) : (null, null);
        var name = $"{asset.Card.InventoryNumber} {asset.Card.Name}";
        var id = await Book(request.Period, AssetStatementKinds.Correction, number, inLedger, $"Korekta odpisów amortyzacyjnych: {name}", $"Korekta odpisów amortyzacyjnych — {name}: {reason}", reason,
            [(asset, AssetWriteOffKinds.Correction, plan.Difference, plan.CostDifference)], request.DocumentKindId ?? suggestedKind, request.CategoryId ?? suggestedCategory, actor, ct);
        Remember(StatementKind, operation, hash, new Saved(id), actor);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await Statement(id, ct);
    }

    private async Task<int> Book(int period, string kind, string number, bool inLedger, string title, string description, string? notes,
        (Loaded Asset, string Kind, decimal Amount, decimal Cost)[] rows, int? documentKindId, int? categoryId, VatEntryActor actor, CancellationToken ct)
    {
        var day = TablePeriods.Next(period).AddDays(-1);
        var now = clock.GetUtcNow();
        var (amount, cost) = (rows.Sum(x => x.Amount), rows.Sum(x => x.Cost));
        int? documentId = null;
        if (inLedger) documentId = await Document(period, day, kind, number, title, description, rows, documentKindId, categoryId, cost, actor, ct);
        var statement = new AssetStatement
        {
            Period = period,
            Kind = kind,
            Number = number,
            InLedger = inLedger,
            Amount = amount,
            Cost = cost,
            DocumentId = documentId,
            Notes = notes,
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            CreatedAtUtc = now
        };
        db.AssetStatements.Add(statement);
        await db.SaveChangesAsync(ct);
        db.AssetWriteOffs.AddRange(rows.Select(x => new AssetWriteOff
        {
            AssetId = x.Asset.Card.Id,
            StatementId = statement.Id,
            Period = period,
            Kind = x.Kind,
            Amount = x.Amount,
            Cost = x.Cost,
            CreatedAtUtc = now,
            InputJson = JsonSerializer.Serialize(new
            {
                x.Asset.Data.EnteredOn,
                x.Asset.Data.InitialValue,
                x.Asset.Data.Terms,
                x.Asset.Data.Subsidy,
                x.Asset.Data.CarKind,
                CarLimit = AssetCard.CarLimit(x.Asset.Data, book).Limit,
                Events = x.Asset.Active,
                Rules = x.Asset.Data.EntryPeriod is { } entry ? book.For(AssetRules.Form, entry)?.Version : null
            }, Json)
        }));
        Audit(StatementKind, statement.Id, null, new { period, kind, number, inLedger, documentId, notes, Rows = rows.Select(x => new { AssetId = x.Asset.Card.Id, x.Kind, x.Amount, x.Cost }) }, actor);
        await db.SaveChangesAsync(ct);
        return statement.Id;
    }

    private async Task<int> Document(int period, DateOnly day, string kind, string number, string title, string description, (Loaded Asset, string Kind, decimal Amount, decimal Cost)[] rows,
        int? documentKindId, int? categoryId, decimal cost, VatEntryActor actor, CancellationToken ct)
    {
        if (documentKindId is null || !await db.DocumentKinds.AsNoTracking().AnyAsync(x => x.Id == documentKindId && x.Direction == DocumentDirection.Internal, ct))
            throw new VatEntryException(400, "validation_failed", "Wybierz rodzaj dokumentu wewnętrznego dla zestawienia odpisów, np. PK.", new() { ["DocumentKindId"] = ["Wybierz rodzaj dokumentu wewnętrznego."] });
        var category = categoryId is null ? null : await db.AccountingCategories.AsNoTracking().SingleOrDefaultAsync(x => x.Id == categoryId, ct);
        if (category is null || !IncomeTaxRules.IsCostField(category.KpirField))
            throw new VatEntryException(400, "validation_failed", "Wybierz kategorię księgową z kolumną kosztów, np. „Amortyzacja”.", new() { ["CategoryId"] = ["Wybierz kategorię z kolumną kosztów."] });
        // Limity odpisów liczy karta środka — procent kosztu z kategorii odjąłby je drugi raz.
        if (category.CostPercent is < 100m)
            throw new VatEntryException(400, "validation_failed", "Kategoria odpisów nie może mieć procentu kosztu — część odpisu niebędącą kosztem program liczy z karty środka.", new() { ["CategoryId"] = ["Wybierz kategorię bez procentu kosztu."] });
        var notCost = await db.AccountingCategories.AsNoTracking().Where(x => x.Code == AssetDictionaryCodes.NotCost && x.KpirField == null).Select(x => (int?)x.Id).SingleOrDefaultAsync(ct);
        static string Name(string text, int max = 512) => text.Length <= max ? text : text[..max];
        var lines = new List<DocumentLineData>();
        foreach (var x in rows)
        {
            var name = $"{AssetWriteOffKinds.Label(x.Kind)}: {x.Asset.Card.InventoryNumber} {x.Asset.Card.Name}";
            if (x.Cost != 0) lines.Add(new(lines.Count + 1, Name: Name(name), NetAmount: x.Cost, AccountingCategoryId: category.Id));
            if (x.Amount != x.Cost) lines.Add(new(lines.Count + 1, Name: Name(name + " — część niebędąca kosztem"), NetAmount: x.Amount - x.Cost, AccountingCategoryId: notCost));
        }
        var document = new Document { DocumentKindId = documentKindId.Value, Number = number, IssueDate = day, CurrencyCode = "PLN", TotalAmount = rows.Sum(x => x.Amount), Description = Name(title, 256) };
        db.Documents.Add(document);
        await db.SaveChangesAsync(ct);
        await DocumentStore.AddChildren(db, document.Id, new DocumentData(new DocumentHeaderData(documentKindId.Value), [.. lines]), ct);
        Audit("Document", document.Id, null, (await DocumentStore.Load(db, Guid.Empty, document.Id, ct))!.Data, actor);
        await db.SaveChangesAsync(ct);
        if (cost != 0)
        {
            var draft = new KpirEntryDraft(period, day, kind == AssetStatementKinds.Correction ? KpirEntryKinds.Correction : KpirEntryKinds.Regular, ProofNumber: number, Description: description)
                .WithAmount(category.KpirField!, cost);
            if (category.ResearchCost) draft = draft with { ResearchAmount = cost };
            await _kpir.Insert(document.Id, Version(document.RowVersion), [draft], actor, ct);
        }
        return document.Id;
    }

    // --- Zatwierdzone zestawienia ---

    public async Task<AssetStatementItem[]> Statements(int? year, CancellationToken ct) => await Statements(x => year == null || (x.Period >= year * 100 && x.Period < year * 100 + 100), ct);

    public async Task<AssetStatementItem> Statement(int id, CancellationToken ct) =>
        (await Statements(x => x.Id == id, ct)).SingleOrDefault() ?? throw Error(404, "asset_statement_not_found", "Nie ma już takiego zestawienia. Odśwież listę.");

    private async Task<AssetStatementItem[]> Statements(System.Linq.Expressions.Expression<Func<AssetStatement, bool>> filter, CancellationToken ct)
    {
        var statements = await db.AssetStatements.AsNoTracking().Where(filter).OrderByDescending(x => x.Period).ThenByDescending(x => x.Id).ToListAsync(ct);
        var ids = statements.Select(x => x.Id).ToArray();
        var rows = await (from w in db.AssetWriteOffs.AsNoTracking()
                          join a in db.Assets.AsNoTracking() on w.AssetId equals a.Id
                          where w.StatementId != null && ids.Contains(w.StatementId.Value)
                          orderby w.Id
                          select new { w.StatementId, Row = new AssetStatementRow(a.Id, a.InventoryNumber, a.Name, w.Period, w.Kind, w.Amount, w.Cost) }).ToListAsync(ct);
        return [.. statements.Select(x => new AssetStatementItem(x.Id, x.Period, x.Kind, x.Number, x.InLedger, x.Amount, x.Cost, x.DocumentId, x.Notes, x.ActorName, x.CreatedAtUtc, Version(x.RowVersion),
            [.. rows.Where(r => r.StatementId == x.Id).Select(r => r.Row)]))];
    }

    // Wycofanie: tylko w otwartym okresie i dopóki środki nie mają późniejszych odpisów. Usuwa też dokument i wpis księgi; ślad zostaje w audycie.
    public async Task<AssetDeleted> Withdraw(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var item = await Statement(id, ct);
        if (item.RowVersion != rowVersion) throw Error(409, "asset_conflict", "Zestawienie zmieniło się. Odśwież listę i ponów.");
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [item.Period], ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        var assets = item.Rows.Select(x => x.AssetId).Distinct().ToArray();
        var later = await (from w in db.AssetWriteOffs.AsNoTracking()
                           join s in db.AssetStatements.AsNoTracking() on w.StatementId equals (int?)s.Id
                           where assets.Contains(w.AssetId) && s.Id != id && (w.Period > item.Period || (w.Period == item.Period && s.Id > id))
                           orderby w.Period descending
                           select s.Number).FirstOrDefaultAsync(ct);
        if (later is not null) throw Error(409, "asset_booked_later", $"Środki z tego zestawienia mają późniejsze odpisy ({later}). Wycofuje się od ostatniego; w zamkniętych miesiącach zostaje korekta.");
        await db.AssetWriteOffs.Where(x => x.StatementId == id).ExecuteDeleteAsync(ct);
        await db.AssetStatements.Where(x => x.Id == id).ExecuteDeleteAsync(ct);
        if (item.DocumentId is { } documentId)
        {
            await _kpir.WithdrawDocument(documentId, actor, ct);
            if (await db.VatRegisterEntries.AnyAsync(x => x.DocumentId == documentId, ct) || await db.DocumentRelations.AnyAsync(x => x.RelatedDocumentId == documentId, ct))
                throw Error(409, "document_referenced", "Na dokument zestawienia wskazuje inny dokument albo rejestr VAT. Najpierw usuń to powiązanie.");
            Audit("Document", documentId, (await DocumentStore.Load(db, Guid.Empty, documentId, ct))!.Data, null, actor);
            await DocumentStore.DeleteChildren(db, documentId, ct);
            await db.VatRegisterCoverage.Where(x => x.DocumentId == documentId).ExecuteDeleteAsync(ct);
            await db.Documents.Where(x => x.Id == documentId).ExecuteDeleteAsync(ct);
        }
        Audit(StatementKind, id, item, null, actor);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(id);
    }
}
