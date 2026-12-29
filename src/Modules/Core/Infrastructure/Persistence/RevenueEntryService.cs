using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-085 §3: ewidencja przychodów — „Do ewidencji”, wpis bez dokumentu, zmiana, wycofanie, miesiące i dokumenty do ujęcia. Zasady
// zapisu jak w księdze (KpirEntryService): wspólna blokada „Kpir”, wersja wiersza, audyt RevenueEntry, trwały wynik dodania,
// zamknięty okres PIT. Dokument jest albo w księdze, albo w ewidencji przychodów.
public sealed class RevenueEntryService(CompanyDbContext db, TimeProvider clock, TaxRuleBook rules)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "RevenueEntry";
    public const int BatchLimit = 500;
    private readonly KpirEntryService _ledger = new(db, clock);
    private readonly TaxItemStore _store = new(db, clock);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    private static VatEntryException Invalid(string message, string field) => new(400, "validation_failed", message, new() { [field] = [message] });

    internal async Task<RevenueContext> Context(CancellationToken ct)
    {
        var context = await _ledger.Context(ct);
        var years = (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.LumpSumRate }).ToListAsync(ct))
            .Select(x => new { Period = x.Year * 100 + x.FromMonth, x.LumpSumRate }).ToList();
        return new(context.Categories, context.VatStatusFor, context.IncomeTaxFormFor,
            period => TaxYearSettingRules.EffectiveFor(years, x => x.Period, period)?.LumpSumRate, rules);
    }

    public async Task<RevenueProposal> Propose(int documentId, CancellationToken ct) => await Propose(documentId, await Context(ct), ct);

    private async Task<RevenueProposal> Propose(int documentId, RevenueContext context, CancellationToken ct)
    {
        var (source, version) = await _ledger.Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var row = Convert.ToBase64String(version);
        if (await Registered(documentId, ct) is { } registered) return new(documentId, row, [], [registered.Message], []);
        var result = RevenueEntryCalculator.Propose(source, context);
        return new(documentId, row, result.Entries, result.Blocking, result.Info, result.DefaultRate);
    }

    private async Task<VatEntryException?> Registered(int documentId, CancellationToken ct) =>
        await db.RevenueEntries.AnyAsync(x => x.DocumentId == documentId, ct)
            ? Error(409, "revenue_document_registered", "Dokument jest już w ewidencji przychodów — zmień istniejący wpis albo wycofaj go z ewidencji.")
            : await db.KpirEntries.AnyAsync(x => x.DocumentId == documentId, ct)
                ? Error(409, "revenue_document_in_kpir", "Dokument jest w księdze przychodów i rozchodów. Najpierw wycofaj go z księgi.")
                : null;

    public async Task<RevenueDocumentEntries> Read(int documentId, CancellationToken ct)
    {
        var entries = await db.RevenueEntries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Period).ThenBy(x => x.RevenueDate).ThenBy(x => x.Id).ToListAsync(ct);
        var positions = await Positions(entries.Select(x => x.Period / 100).Distinct(), ct);
        var document = await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => new { x.IssueDate, x.SaleDate }).SingleOrDefaultAsync(ct)
            ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var date = document.IssueDate ?? document.SaleDate;
        var keeps = date is { } d && RevenueRecordRules.KeepsRecords((await Context(ct)).IncomeTaxFormFor(d.Year * 100 + d.Month));
        return new(documentId, [.. entries.Select(x => Item(x, positions.GetValueOrDefault(x.Id).Number))], keeps);
    }

    private async Task<Dictionary<int, KpirPosition>> Positions(IEnumerable<int> years, CancellationToken ct)
    {
        var list = years.ToList();
        if (list.Count == 0) return [];
        var (first, next) = (list.Min() * 100, (list.Max() + 1) * 100);
        var rows = await db.RevenueEntries.AsNoTracking().Where(x => x.Period >= first && x.Period < next)
            .Select(x => new KpirOrderRow(x.Id, x.Period, (DateOnly?)x.RevenueDate, x.LegacyNumber)).ToListAsync(ct);
        return RevenueOrder.Positions(rows.Where(x => list.Contains(x.Period / 100)));
    }

    public static RevenueEntryDraft Draft(RevenueEntry x) => new(x.Period, x.RevenueDate,
        [.. x.Amounts.OrderByDescending(a => a.Rate).Select(a => new LumpSumAmount(a.Rate, a.Amount))], x.EntryDate, x.EntryKind, x.KsefNumber, x.ProofNumber, x.CounterpartyTaxId, x.Notes,
        x.CounterpartyCountryCode);

    private static RevenueEntryItem Item(RevenueEntry x, int lp, string? kind = null) => new(x.Id, x.DocumentId, Draft(x), Convert.ToBase64String(x.RowVersion), lp, kind);

    internal static string Snapshot(RevenueEntry x) => JsonSerializer.Serialize(Draft(x), Json);

    private void Apply(RevenueEntry entry, RevenueEntryDraft draft)
    {
        entry.Period = draft.Period;
        entry.RevenueDate = draft.RevenueDate!.Value;
        // Data wpisu: podana, dotychczasowa albo dzień zapisu.
        entry.EntryDate = draft.EntryDate ?? (entry.EntryDate == default ? PolishTime.Today(clock) : entry.EntryDate);
        entry.EntryKind = draft.EntryKind!;
        entry.KsefNumber = TaxItemStore.Text(draft.KsefNumber);
        entry.ProofNumber = TaxItemStore.Text(draft.ProofNumber);
        entry.CounterpartyCountryCode = CounterpartyCountries.Normalize(draft.CounterpartyCountryCode);
        entry.CounterpartyTaxId = TaxItemStore.Text(draft.CounterpartyTaxId);
        entry.Notes = TaxItemStore.Text(draft.Notes);
        var wanted = draft.Amounts!.Where(x => x.Amount != 0).ToList();
        entry.Amounts.RemoveAll(a => wanted.All(w => w.Rate != a.Rate));
        foreach (var item in wanted)
        {
            var amount = entry.Amounts.SingleOrDefault(a => a.Rate == item.Rate);
            if (amount is null) entry.Amounts.Add(amount = new RevenueEntryAmount { Rate = item.Rate });
            amount.Amount = item.Amount;
        }
    }

    // ADR-081 §2.2 i ADR-085 §3.2: zamknięty okres PIT i forma inna niż ryczałt wstrzymują zapis.
    private async Task EnsureWritable(IEnumerable<int> periods, RevenueEntryDraft[] entries, CancellationToken ct)
    {
        // Stawki według reguł okresu (ADR-086).
        foreach (var entry in entries)
            if (RevenueRecordRules.Problem(rules, entry.Period, entry.Amounts) is { } wrong) throw Invalid(wrong, "Amounts");
        var list = periods.Distinct().ToList();
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, list, ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        var context = await Context(ct);
        foreach (var period in list)
            if (context.IncomeTaxFormFor(period) is { } form && !RevenueRecordRules.KeepsRecords(form))
                throw Error(409, "revenue_not_applicable",
                    $"W {ClosedPeriodAreas.Month(period)} forma opodatkowania to „{IncomeTaxForms.Label(form)}” — firma nie prowadzi wtedy ewidencji przychodów.");
    }

    private static void Validate(RevenueEntryDraft?[]? entries)
    {
        if (entries is not { Length: > 0 and <= 50 }) throw Invalid("Podaj od 1 do 50 wpisów ewidencji.", "Entries");
        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < entries.Length; i++)
            foreach (var (key, value) in entries[i]?.Validate($"Entries[{i}].") ?? new() { [$"Entries[{i}]"] = ["Brak wpisu."] }) errors[key] = value;
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
    }

    // „Do ewidencji” — zapis zatwierdzonych wpisów dokumentu. Ponowienie tej samej operacji zwraca zapisany wynik; inna treść — 409.
    public async Task<(RevenueDocumentEntries Result, bool Replay)> Save(int documentId, RevenueSaveRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty) throw Invalid("Brak klucza operacji.", "OperationId");
        Validate(request.Entries);
        var hash = TaxItemStore.Hash(new { documentId, request.DocumentRowVersion, request.Entries });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await _store.Replay<RevenueDocumentEntries>(OperationKind, request.OperationId, hash, actor, ct) is { } previous) return (previous, true);
        await Insert(documentId, request.DocumentRowVersion, request.Entries, actor, ct);
        var result = await Read(documentId, ct);
        _store.Remember(OperationKind, request.OperationId, hash, actor, result);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    // Wpis bez dokumentu: raport kasy, dowód wewnętrzny, dane przepisane z zewnątrz.
    public async Task<(RevenueEntryItem Result, bool Replay)> Create(RevenueCreateRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty) throw Invalid("Brak klucza operacji.", "OperationId");
        Validate([request.Entry]);
        var hash = TaxItemStore.Hash(request.Entry);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await _store.Replay<RevenueEntryItem>(OperationKind, request.OperationId, hash, actor, ct) is { } previous) return (previous, true);
        await EnsureWritable([request.Entry.Period], [request.Entry], ct);
        var entry = (await Add(null, [request.Entry], actor, ct)).Single();
        var result = Item(entry, (await Positions([entry.Period / 100], ct)).GetValueOrDefault(entry.Id).Number);
        _store.Remember(OperationKind, request.OperationId, hash, actor, result);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    // Wspólny zapis wpisów dokumentu (pod blokadą i w transakcji wywołującego): wersja dokumentu, okres, forma, bez drugiego zwykłego wpisu.
    internal async Task Insert(int documentId, string? documentRowVersion, RevenueEntryDraft[] entries, VatEntryActor actor, CancellationToken ct)
    {
        var version = await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => x.RowVersion).SingleOrDefaultAsync(ct)
            ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        if (Convert.ToBase64String(version) != documentRowVersion)
            throw Error(409, "document_changed", "Dokument zmienił się po przygotowaniu propozycji — przygotuj ją ponownie.");
        if (await Registered(documentId, ct) is { } registered && (registered.Code != "revenue_document_registered" || entries.Any(x => x.EntryKind == KpirEntryKinds.Regular)))
            throw registered;
        await EnsureWritable(entries.Select(x => x.Period), entries, ct);
        await Add(documentId, entries, actor, ct);
    }

    // ADR-092: przeliczenie wpisów dokumentu po jego zmianie (pod blokadą i w transakcji wywołującego): wpis tej samej daty zostaje z uwagami
    // i datą wpisu, nadmiarowe są wycofane, brakujące dodane. Puste drafts — wycofanie wszystkich. Zmiana daty jednej z kilku pozycji to ten
    // sam wpis z nową datą: resztę dobieramy po tych samych kwotach, a gdy zostaje tyle samo wpisów co projektów — w kolejności dat.
    // Zwraca wycofane wpisy z uwagami albo datą wpisu, których nie ma żaden pozostały — o ich utracie decyduje użytkownik.
    internal async Task<RevenueEntryDraft[]> Replace(int documentId, RevenueEntryDraft[] drafts, VatEntryActor actor, CancellationToken ct)
    {
        var entries = await db.RevenueEntries.AsTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.RevenueDate).ThenBy(x => x.Id).ToListAsync(ct);
        await EnsureWritable(entries.Select(x => x.Period).Concat(drafts.Select(x => x.Period)), drafts, ct);
        var open = drafts.ToList();
        var matched = new Dictionary<RevenueEntry, RevenueEntryDraft>();
        void Match(Func<RevenueEntry, RevenueEntryDraft, bool> same)
        {
            foreach (var entry in entries.Where(x => !matched.ContainsKey(x)))
                if (open.FirstOrDefault(x => same(entry, x)) is { } draft)
                {
                    matched[entry] = draft;
                    open.Remove(draft);
                }
        }
        static LumpSumAmount[] Sums(RevenueEntryDraft x) => LumpSumAmount.Sum(x.Amounts ?? []);
        Match((entry, draft) => draft.RevenueDate == entry.RevenueDate);
        Match((entry, draft) => Sums(Draft(entry)).SequenceEqual(Sums(draft)));
        if (entries.Count - matched.Count == open.Count) Match((_, _) => true);
        var pairs = entries.Select(x => (Entry: x, Draft: matched.GetValueOrDefault(x))).ToList();
        var dates = matched.Keys.Select(x => x.EntryDate).ToHashSet();
        RevenueEntryDraft[] lost = [.. entries.Where(x => !matched.ContainsKey(x) && (!string.IsNullOrWhiteSpace(x.Notes) || !dates.Contains(x.EntryDate))).Select(Draft)];
        foreach (var (entry, draft) in pairs)
        {
            var before = Snapshot(entry);
            if (draft is null) { _store.Audit(OperationKind, entry.Id, actor, before, null); db.RevenueEntries.Remove(entry); continue; }
            Apply(entry, draft with { Notes = entry.Notes, EntryDate = entry.EntryDate });
            if (Snapshot(entry) is var after && after == before) continue;
            db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
            _store.Audit(OperationKind, entry.Id, actor, before, after);
        }
        await db.SaveChangesAsync(ct);
        if (open.Count > 0) await Add(documentId, [.. open], actor, ct);
        return lost;
    }

    private async Task<List<RevenueEntry>> Add(int? documentId, RevenueEntryDraft[] entries, VatEntryActor actor, CancellationToken ct)
    {
        var created = entries.Select(draft => { var entry = new RevenueEntry { DocumentId = documentId }; Apply(entry, draft); return entry; }).ToList();
        db.RevenueEntries.AddRange(created);
        await db.SaveChangesAsync(ct);
        foreach (var entry in created) _store.Audit(OperationKind, entry.Id, actor, null, Snapshot(entry));
        await db.SaveChangesAsync(ct);
        return created;
    }

    private async Task<RevenueEntry> Locked(int entryId, string? rowVersion, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var entry = await db.RevenueEntries.SingleOrDefaultAsync(x => x.Id == entryId, ct) ?? throw Error(404, "revenue_entry_not_found", "Nie znaleziono wpisu ewidencji.");
        if (Convert.ToBase64String(entry.RowVersion) != rowVersion)
            throw Error(409, "revenue_entry_conflict", "Ktoś zmienił wpis ewidencji. Odśwież ją i ponów zmianę.");
        return entry;
    }

    // Zmiana miesiąca, dat, opisu i kwot. Rodzaj wpisu i dokument się nie zmieniają.
    public async Task<RevenueEntryItem> Update(int entryId, RevenueUpdateRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Entry is null) throw Invalid("Brak wpisu.", "Entry");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entry = await Locked(entryId, request.RowVersion, ct);
        var draft = request.Entry with { EntryKind = entry.EntryKind };
        var errors = draft.Validate("Entry.");
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
        await EnsureWritable([entry.Period, draft.Period], [draft], ct);
        var before = Snapshot(entry);
        // Lp. ze starego programu należy do miesiąca — w innym nie ma znaczenia.
        if (entry.Period != draft.Period) entry.LegacyNumber = null;
        Apply(entry, draft);
        var after = Snapshot(entry);
        if (before != after)
        {
            // Zmiana samych kwot (osobna tabela) też podnosi wersję wpisu.
            db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
            _store.Audit(OperationKind, entryId, actor, before, after);
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }
        return Item(entry, (await Positions([entry.Period / 100], ct)).GetValueOrDefault(entry.Id).Number);
    }

    // „Wycofaj z ewidencji” — usuwa wpis, dokument zostaje; historia w audycie.
    public async Task Withdraw(int entryId, string? rowVersion, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entry = await Locked(entryId, rowVersion, ct);
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [entry.Period], ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        _store.Audit(OperationKind, entryId, actor, Snapshot(entry), null);
        db.RevenueEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    // Ewidencja zakresu miesięcy: wpisy z Lp. roku, sumy według stawek z zakresu i od początku roku ostatniego miesiąca.
    public async Task<RevenueMonthResponse> Month(int from, int? to, CancellationToken ct)
    {
        var last = KpirEntryService.Range(from, to);
        var january = last / 100 * 100 + 1;
        var first = Math.Min(from, january);
        var rows = await db.RevenueEntries.AsNoTracking().Where(x => x.Period >= first && x.Period <= last).ToListAsync(ct);
        var range = rows.Where(x => x.Period >= from).ToList();
        var positions = await Positions(Enumerable.Range(from / 100, last / 100 - from / 100 + 1), ct);
        var kinds = await (from d in db.Documents.AsNoTracking()
                           join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                           where db.RevenueEntries.Any(e => e.DocumentId == d.Id && e.Period >= @from && e.Period <= last)
                           select new { d.Id, k.Symbol }).ToDictionaryAsync(x => x.Id, x => x.Symbol, ct);
        var context = await Context(ct);
        var months = Enumerable.Range(0, TablePeriods.Months(from, last)).Select(x => TablePeriods.Shift(from, x)).ToList();
        var missing = months.Where(x => context.IncomeTaxFormFor(x) is null).ToList();
        var other = months.Where(x => context.IncomeTaxFormFor(x) is { } f && !RevenueRecordRules.KeepsRecords(f)).ToList();
        var notices = new List<string>();
        if (missing.Count > 0) notices.Add($"Nie ustalono formy opodatkowania na: {KpirEntryService.Months(missing)} (Ustawienia firmy → Podatki).");
        if (other.Count > 0) notices.Add($"Firma nie prowadzi ewidencji przychodów (inna forma opodatkowania) w: {KpirEntryService.Months(other)}.");
        if (from < RevenueRecordRules.FirstPeriod) notices.Add($"Program prowadzi ewidencję przychodów od {ClosedPeriodAreas.Month(RevenueRecordRules.FirstPeriod)}.");
        static LumpSumAmount[] Sum(IEnumerable<RevenueEntry> entries) => LumpSumAmount.Sum(entries.SelectMany(x => x.Amounts).Select(x => new LumpSumAmount(x.Rate, x.Amount)));
        return new(from, [.. range.OrderBy(x => x.Period / 100).ThenBy(x => positions.GetValueOrDefault(x.Id).Order)
                .Select(x => Item(x, positions.GetValueOrDefault(x.Id).Number, x.DocumentId is { } d ? kinds.GetValueOrDefault(d) : null))],
            Sum(range), Sum(rows.Where(x => x.Period >= january)), context.IncomeTaxFormFor(last), notices.Count == 0 ? null : string.Join(" ", notices), last, context.DefaultRateFor(last));
    }

    // „Dokumenty do ujęcia”: dokumenty sprzedaży i wewnętrzne zakresu bez wpisu w ewidencji i w księdze, z pozycjami przychodu albo bez
    // kategorii. Stawki i przeszkody podaje ten sam silnik co „Do ewidencji”.
    public async Task<RevenuePendingDocument[]> Pending(int from, int? to, CancellationToken ct)
    {
        var context = await Context(ct);
        var rows = await (from x in Waiting(@from, to, context)
                          let d = x.Document
                          let k = x.Kind
                          orderby x.Date, d.Id
                          select new
                          {
                              d.Id,
                              k.Symbol,
                              k.Direction,
                              k.InvoiceKind,
                              x.Correction,
                              d.Number,
                              d.IssueDate,
                              d.SaleDate,
                              d.CurrencyCode,
                              d.Attention,
                              d.RowVersion,
                              x.Date,
                              Net = db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.NetAmount),
                              Vat = db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.VatAmount),
                              Counterparty = (from p in db.DocumentParties
                                              join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                              where p.DocumentId == d.Id && r.Code == "Buyer"
                                              orderby p.Id
                                              select (int?)p.ContractorId).FirstOrDefault()
                          }).Take(2000).ToListAsync(ct);
        var ids = rows.Select(x => x.Id).ToList();
        var lines = await LedgerLines.Read(db, ids, ct);
        var rates = await _ledger.IncomeRates([.. rows.Where(x => x.CurrencyCode is not (null or "PLN")).Select(x => x.Id)], ct);
        var receipts = (await _ledger.IsInvoiceToReceipt(ids).ToListAsync(ct)).ToHashSet();
        var parties = rows.Where(x => x.Counterparty is not null && x.Direction != DocumentDirection.Internal).ToList();
        var views = await DocumentStore.PartyViews(db, parties.Select(x => (x.Counterparty!.Value, x.IssueDate)), ct);
        var names = parties.ToDictionary(x => x.Id, x => views.GetValueOrDefault((x.Counterparty!.Value, x.IssueDate))?.Name);
        return [.. rows.Select(x =>
        {
            var proposal = RevenueEntryCalculator.Propose(new(x.Id, x.Direction, x.Correction, x.Number, null, x.IssueDate, x.SaleDate, null, x.CurrencyCode, null,
                [.. lines[x.Id]], null, null, x.InvoiceKind, receipts.Contains(x.Id), x.Attention, null, rates.GetValueOrDefault(x.Id)), context);
            return new RevenuePendingDocument(x.Id, x.Symbol, x.Number, x.IssueDate, x.Date, names.GetValueOrDefault(x.Id), x.Net,
                x.Net is null && x.Vat is null ? null : (x.Net ?? 0) + (x.Vat ?? 0),
                Rates(proposal.Entries), proposal.DefaultRate is not null, proposal.Blocking.FirstOrDefault(),
                Convert.ToBase64String(x.RowVersion));
        })];
    }

    private static decimal[] Rates(RevenueEntryDraft[] entries) => [.. entries.SelectMany(e => e.Amounts!).Select(a => a.Rate).Distinct().OrderDescending()];

    private IQueryable<PendingDocument> Waiting(int from, int? to, RevenueContext context)
    {
        var start = TablePeriods.First(Math.Max(from, RevenueRecordRules.FirstPeriod));
        var end = TablePeriods.Next(KpirEntryService.Range(from, to));
        var revenue = context.Categories.Values.Where(RevenueEntryCalculator.IsRevenue).Select(x => x.Id).ToList();
        return from d in db.Documents.AsNoTracking()
               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
               let correction = k.InvoiceKind != null && k.InvoiceKind.StartsWith("KOR")
               let date = !correction && d.SaleDate != null && (d.IssueDate == null || d.SaleDate < d.IssueDate) ? d.SaleDate : d.IssueDate
               where k.Direction != DocumentDirection.Purchase && date >= start && date < end
                   && !db.RevenueEntries.Any(e => e.DocumentId == d.Id) && !db.KpirEntries.Any(e => e.DocumentId == d.Id)
                   && (!db.DocumentLines.Any(l => l.DocumentId == d.Id)
                       || db.DocumentLines.Any(l => l.DocumentId == d.Id && (l.AccountingCategoryId == null || revenue.Contains(l.AccountingCategoryId.Value))))
               select new PendingDocument { Document = d, Kind = k, Correction = correction, Date = date };
    }

    // ADR-092 §3.4: liczba dokumentów do ujęcia w każdym miesiącu zakresu (zakładki miesięcy) — całość, bez ograniczenia listy.
    public async Task<DocumentMonthCount[]> PendingMonths(int from, int? to, CancellationToken ct) => PendingMonth.Counts(
        await Waiting(from, to, await Context(ct)).GroupBy(x => x.Date!.Value.Year * 100 + x.Date!.Value.Month).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct));

    // Wpis zbiorczy: każdy dokument osobno — propozycja i zapis bez uwag wstrzymujących; reszta pominięta z powodem.
    public async Task<RevenueBatchResponse> Batch(RevenueBatchRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.DocumentIds is not { Length: > 0 } ids || ids.Length > BatchLimit) throw Invalid($"Wybierz od 1 do {BatchLimit} dokumentów.", "DocumentIds");
        var (saved, defaults) = (0, 0);
        var skipped = new List<KpirBatchSkipped>();
        foreach (var id in ids.Distinct())
        {
            var number = await db.Documents.AsNoTracking().Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct);
            if (PendingDocumentSeen.Of(request.Seen, id) is not { Rates: { } rates } before)
            {
                skipped.Add(new(id, number, PendingDocumentSeen.MissingText));
                continue;
            }
            try
            {
                // Propozycja i ustawienia firmy (stawka podstawowa) — pod blokadą, razem z zapisem.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
                var proposal = await Propose(id, await Context(ct), ct);
                if (before.RowVersion != proposal.DocumentRowVersion)
                {
                    skipped.Add(new(id, number, PendingDocumentSeen.ChangedText));
                    continue;
                }
                if (proposal.Blocking.Length > 0 || proposal.Entries.Length == 0)
                {
                    skipped.Add(new(id, number, proposal.Blocking.FirstOrDefault() ?? "Brak kwot do ewidencji."));
                    continue;
                }
                // Stawka na liście jest zatwierdzana razem z dokumentem — inna (nowa kategoria, stawka podstawowa) wymaga ponownego zaznaczenia.
                if (!rates.OrderDescending().SequenceEqual(Rates(proposal.Entries)))
                {
                    skipped.Add(new(id, number, "Stawka ryczałtu zmieniła się po wczytaniu listy — sprawdź ją i zaznacz dokument ponownie."));
                    continue;
                }
                await Insert(id, proposal.DocumentRowVersion, proposal.Entries, actor, ct);
                await transaction.CommitAsync(ct);
                saved++;
                if (proposal.DefaultRate is not null) defaults++;
            }
            catch (VatEntryException error)
            {
                db.ChangeTracker.Clear();
                skipped.Add(new(id, number, error.Message));
            }
        }
        return new(saved, defaults, [.. skipped]);
    }
}
