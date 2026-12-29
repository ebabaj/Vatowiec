using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed record VatEntryActor(Guid Id, Guid Issuer, string Name, string CorrelationId);

public sealed class VatEntryException(int status, string code, string message, Dictionary<string, string[]>? errors = null) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public Dictionary<string, string[]>? Errors { get; } = errors;
}

// ADR-069 §7.1: „Do ewidencji”, zmiana miesiąca/rejestru/kwot, wycofanie i decyzja „rozpatrzono w całości”.
// Każdy zapis: blokada ewidencji firmy (sp_getapplock), wersja wiersza, audyt audit.DocumentChanges (RecordType
// VatRegisterEntry / VatRegisterCoverage) i — przy wpisie — trwały wynik operacji (OperationKind VatEntry), atomowo.
public sealed partial class VatEntryService(CompanyDbContext db, TimeProvider clock, Func<CancellationToken, Task<JpkVatFileService>>? files = null)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "VatEntry";
    public const string LockResource = "VatRegister";

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    // ADR-081 §2.2: wiersz ewidencji w zamkniętym okresie VAT — bez zapisu, zmiany i wycofania.
    private async Task EnsureOpen(IEnumerable<int> periods, CancellationToken ct)
    {
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Vat, periods, ct) is { } problem)
            throw Error(409, ClosedPeriodGuard.Code, problem);
    }

    private DateOnly Today => PolishTime.Today(clock);

    private static bool IsSet(string? value) => value is null || value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);

    // Dokument w postaci dla silnika: pozycje w kolejności zapisu (Ordinal od 1), kurs pozycji i dokumentu, kody opisów.
    public async Task<(VatEntrySource Source, byte[] RowVersion)?> Source(int documentId, CancellationToken ct)
    {
        var document = await db.Documents.AsNoTracking().Where(x => x.Id == documentId)
            .Select(x => new { x.Id, x.DocumentKindId, x.IssueDate, x.SaleDate, x.ReceivedDate, x.KsefAssignedAt, x.CurrencyCode, x.Attention, x.TotalAmount, x.RowVersion })
            .SingleOrDefaultAsync(ct);
        if (document is null) return null;
        var kind = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Id == document.DocumentKindId, ct);
        var lines = await db.DocumentLines.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id).ToListAsync(ct);
        var rates = await db.DocumentExchangeRates.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id).ToListAsync(ct);
        var gtu = await db.GtuCodes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var procedures = await db.ProcedureCodes.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        var summaries = await db.DocumentVatSummaries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Id)
            .Select(x => new VatSourceSummary(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.VatAmountPLN)).ToListAsync(ct);
        var descriptions = await (from d in db.DocumentDescriptions.AsNoTracking()
                                  join k in db.DocumentDescriptionKinds.AsNoTracking() on d.DescriptionKindId equals k.Id
                                  where d.DocumentId == documentId && d.DocumentLineId == null
                                  select new { k.Code, d.Value }).ToListAsync(ct);
        // ADR-095: do VAT wyłącznie kurs dokumentu albo — na fakturze zaliczkowej z KSeF — jej kurs; nigdy kurs do podatku dochodowego.
        var rateKinds = await db.ExchangeRateKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct);
        decimal? RateOf(string code, int? line = null) =>
            rates.FirstOrDefault(x => x.DocumentLineId == line && x.DocumentPaymentId is null && x.Rate is not null && rateKinds.GetValueOrDefault(x.ExchangeRateKindId) == code)?.Rate;
        var documentRate = RateOf(DocumentRateKinds.Document) ?? RateOf(DocumentRateKinds.Advance);
        var paid = await db.DocumentPayments.AsNoTracking().Where(x => x.DocumentId == documentId && (x.PaymentKind == DocumentPaymentKind.Paid || x.PaymentKind == DocumentPaymentKind.Advance))
            .OrderBy(x => x.Id).Select(x => new VatSourcePayment(x.Date, x.Amount)).ToListAsync(ct);
        var byReceipt = kind.Direction == DocumentDirection.Purchase && await (from p in db.DocumentParties
                                                                               join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                                                               join c in db.Contractors on p.ContractorId equals c.Id
                                                                               where p.DocumentId == documentId && r.Code == "Seller" && c.VatByReceipt
                                                                               select p.Id).AnyAsync(ct);
        VatCorrectionSource? correction = null;
        if (kind.InvoiceKind?.StartsWith("KOR", StringComparison.Ordinal) == true)
        {
            // Zaliczka rozliczona w korygowanej fakturze końcowej nie jest fakturą korygowaną i nie wyznacza miesiąca korekty.
            var relations = await db.DocumentRelations.AsNoTracking().Where(x => x.DocumentId == documentId && !db.DocumentRelationKinds.Any(k => k.Id == x.RelationKindId && k.Code == AdvanceLinks.Kind)).OrderBy(x => x.Id)
                .Select(x => new { x.RelatedDocumentId, x.CorrectionEffect, x.CorrectedPeriod }).ToListAsync(ct);
            var originals = relations.Select(x => x.RelatedDocumentId).OfType<int>().Where(x => x != documentId).Distinct().ToList();
            var periods = await db.VatRegisterEntries.AsNoTracking()
                .Where(x => originals.Contains(x.DocumentId) && (x.EventKind == VatEntryEventKind.Regular || x.EventKind == VatEntryEventKind.Imported))
                .Select(x => new { x.Register, x.Period }).Distinct().ToListAsync(ct);
            correction = new VatCorrectionSource(relations.Select(x => x.CorrectionEffect).FirstOrDefault(x => x is not null),
                relations.Select(x => x.CorrectedPeriod).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x)),
                periods.GroupBy(x => x.Register).ToDictionary(x => x.Key, x => x.Select(p => p.Period).Order().ToArray()));
        }
        var source = new VatEntrySource(document.Id, kind.Direction, document.IssueDate, document.SaleDate, document.ReceivedDate, document.KsefAssignedAt,
            document.CurrencyCode, documentRate, kind.JpkProofCode, kind.DefaultSaleVatRegisterId, kind.DefaultPurchaseVatRegisterId,
            [.. lines.Select((x, i) => new VatSourceLine(i + 1, x.LineNumber, x.LineUid, x.Name, x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount,
                x.LineSaleDate, x.IsBeforeCorrection, RateOf(DocumentRateKinds.Line, x.Id),
                x.GtuCodeId is { } g && gtu.TryGetValue(g, out var gc) ? gc : null,
                x.ProcedureCodeId is { } p && procedures.TryGetValue(p, out var pc) ? pc : null, x.GrossAmount))],
            summaries, descriptions.Where(x => IsSet(x.Value)).Select(x => x.Code).ToHashSet(StringComparer.Ordinal), kind.InvoiceKind, correction,
            document.Attention, byReceipt, paid, document.TotalAmount);
        return (source, document.RowVersion);
    }

    private async Task<List<VatMapRow>> MapRows(CancellationToken ct) =>
        await db.VatFaMappings.AsNoTracking().Where(x => x.SchemaVersion == JpkV7Fields.SchemaVersion)
            .Select(x => new VatMapRow(x.VatCategoryId, x.VatRateId, x.NetField, x.VatField, x.NetSubsetField, x.BuyerNetField, x.BuyerVatField,
                x.AnnotationField, x.OutsideJpk)).ToListAsync(ct);

    private async Task<Dictionary<int, VatRegisterSetup>> Registers(CancellationToken ct) =>
        await db.VatRegisters.AsNoTracking().ToDictionaryAsync(x => x.Id, x => new VatRegisterSetup(x.Id, x.Name ?? x.Code, x.Kind, x.DeductionPercent,
            x.FixedAssets, x.ApplyProportion, x.ReduceNetAmount, x.MarginPurchases), ct);

    internal sealed record StoredEntry(VatRegisterEntry Entry, List<VatRegisterAmount> Amounts, List<string> Markers, List<VatRegisterEntryBase> Bases,
        List<VatRegisterEntryLine> Lines);

    private async Task<List<StoredEntry>> Stored(int documentId, CancellationToken ct)
    {
        var entries = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == documentId)
            .OrderBy(x => x.Period).ThenBy(x => x.Register).ThenBy(x => x.Id).ToListAsync(ct);
        var ids = entries.Select(x => x.Id).ToList();
        var amounts = await db.VatRegisterAmounts.AsNoTracking().Where(x => ids.Contains(x.EntryId)).ToListAsync(ct);
        var markers = await db.VatRegisterMarkers.AsNoTracking().Where(x => ids.Contains(x.EntryId)).ToListAsync(ct);
        var bases = await db.VatRegisterEntryBases.AsNoTracking().Where(x => ids.Contains(x.EntryId)).OrderBy(x => x.Id).ToListAsync(ct);
        var lines = await db.VatRegisterEntryLines.AsNoTracking().Where(x => ids.Contains(x.EntryId)).OrderBy(x => x.Ordinal).ToListAsync(ct);
        return [.. entries.Select(e => new StoredEntry(e, [.. amounts.Where(x => x.EntryId == e.Id).OrderBy(x => JpkV7Fields.Order(x.Field))],
            [.. markers.Where(x => x.EntryId == e.Id).Select(x => x.Code).Order(StringComparer.Ordinal)],
            [.. bases.Where(x => x.EntryId == e.Id)], [.. lines.Where(x => x.EntryId == e.Id)]))];
    }

    private static VatStoredLine Stored(VatRegisterEntryLine x) => new(x.Ordinal, x.LineNumber, x.LineUid, x.NetAmount, x.VatAmount, x.VatCategoryId, x.VatRateId);

    internal const string ConsentRecord = "DocumentConsent";

    // ADR-092 §4.4: o wysłaniu świadczy wyłącznie status w tabeli Deklaracje.
    internal async Task<int[]> SentMonths(IReadOnlyCollection<int> months, CancellationToken ct)
    {
        if (months.Count == 0) return [];
        int?[] wanted = [.. months.Select(x => (int?)x)];
        string[] statuses = [DeclarationStatus.Sent, DeclarationStatus.Processing, DeclarationStatus.Accepted];
        return [.. (await db.Declarations.AsNoTracking().Where(x => wanted.Contains(x.Period) && x.FormCode.StartsWith("JPK_V7") && statuses.Contains(x.Status))
            .Select(x => x.Period!.Value).Distinct().ToListAsync(ct)).Order()];
    }

    private JpkVatFileService? _files;

    // ADR-092 §11.25: z wysłanych miesięcy tylko te, w których ewidencja dokumentu po zmianie różni się od wysłanego pliku. Zmiany są już w bazie (transakcja
    // wywołującego), numbers — numery dokumentu przed zmianą i po niej. Bez dostępu do plików pytanie dotyczy każdego wysłanego miesiąca.
    internal async Task<int[]> CorrectionMonths(IReadOnlyCollection<int> months, IReadOnlyCollection<string?> numbers, CancellationToken ct)
    {
        var sent = await SentMonths(months, ct);
        if (sent.Length == 0 || files is null) return sent;
        _files ??= await files(ct);
        var result = new List<int>();
        foreach (var month in sent)
            if (!await _files.MatchesSent(month, numbers, ct)) result.Add(month);
        return [.. result];
    }

    internal static DocumentQuestion SentQuestion(int month) =>
        new("vat_sent", $"Ewidencja za {ClosedPeriodAreas.Month(month)} została wysłana. Zmiana będzie wymagała korekty JPK. Zmienić?");

    // Zmiana wierszy trafiających do JPK w miesiącu z wysłanym plikiem pyta o zgodę, nigdy nie blokuje; zgoda dotyczy dokładnie tej zmiany.
    // Wywoływana po zapisie wierszy w transakcji — porównuje ewidencję po zmianie z wysłanym plikiem.
    private async Task Consent(int documentId, IEnumerable<int> months, object change, string? agreement, VatEntryActor actor, CancellationToken ct)
    {
        var number = await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => x.Number ?? x.InternalNumber).SingleAsync(ct);
        var sent = await CorrectionMonths([.. months.Distinct()], [number], ct);
        if (sent.Length == 0) return;
        DocumentQuestion[] questions = [.. sent.Select(SentQuestion)];
        var token = Hash(new { documentId, sent, change });
        if (agreement != token) throw new DocumentConfirmationException(new(token, questions));
        db.DocumentChanges.Add(new DocumentChange(ConsentRecord, documentId, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId,
            null, JsonSerializer.Serialize(new { Questions = questions, SentMonths = sent }, Json)));
    }

    // Znacznik stanu ewidencji dokumentu: wiersze i ich wersje.
    private static string State(List<StoredEntry> stored) => Hash(stored.OrderBy(x => x.Entry.Id).Select(x => new { x.Entry.Id, x.Entry.RowVersion }));

    // Zapis według propozycji sprzed zmiany ewidencji dokumentu (np. przez drugą osobę) zdublowałby wiersze. Bez znacznika — wiersze bez
    // przypisanych pozycji przyjmujemy tylko, gdy ta strona ewidencji jest pusta; pozycje sprawdza dalej osobna kontrola.
    private static void EnsureState(VatEntrySaveRequest request, List<StoredEntry> stored)
    {
        var changed = request.RegisterState is { } seen ? seen != State(stored)
            : request.Entries.Any(x => x.EventKind is null or VatEntryEventKind.Regular or VatEntryEventKind.Correction && x.Lines is not { Length: > 0 } && stored.Any(y => y.Entry.Register == x.Register));
        if (changed) throw Error(409, "vat_register_changed", "Ewidencja VAT tego dokumentu zmieniła się po przygotowaniu propozycji. Odśwież dokument i przygotuj ją ponownie.");
    }

    // Pozycje ujęte po każdej stronie (tylko zwykłe wiersze, przypisania dopasowane). Strona z wierszem bez przypisanych
    // pozycji (np. import JPK) — wszystkie pozycje uznane za ujęte, żeby propozycja nie zdublowała dokumentu.
    private static (Dictionary<string, IReadOnlySet<int>> Registered, HashSet<string> Sides) Registered(VatEntrySource source, List<StoredEntry> stored)
    {
        var registered = new Dictionary<string, IReadOnlySet<int>>();
        var sides = new HashSet<string>();
        foreach (var side in new[] { VatRegisterKind.Sale, VatRegisterKind.Purchase })
        {
            var own = stored.Where(x => x.Entry.Register == side &&
                x.Entry.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction or VatEntryEventKind.Imported).ToList();
            if (own.Count == 0) { registered[side] = new HashSet<int>(); continue; }
            sides.Add(side);
            if (own.Any(x => x.Lines.Count == 0)) { registered[side] = source.Lines.Select(x => x.Ordinal).ToHashSet(); continue; }
            var assigned = own.SelectMany(x => x.Lines).Select(Stored).ToList();
            registered[side] = VatEntryRules.Match(assigned, source.Lines).OfType<int>().ToHashSet();
        }
        return (registered, sides);
    }

    private async Task<VatEntryContext> Context(VatEntrySource source, List<StoredEntry> stored, CancellationToken ct)
    {
        var (registered, sides) = Registered(source, stored);
        var profile = await db.CompanyProfiles.AsNoTracking().Select(x => new { x.JpkVatForm }).SingleOrDefaultAsync(ct);
        return new VatEntryContext(await MapRows(ct), await Registers(ct),
            await db.VatRates.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Rate, ct),
            await db.VatCategories.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Code, ct),
            await db.VatDeductionProportions.AsNoTracking().ToDictionaryAsync(x => (int)x.Year, x => x.PreliminaryPercent, ct),
            profile?.JpkVatForm switch { JpkVatForm.Monthly => JpkVatForms.Monthly, JpkVatForm.Quarterly => JpkVatForms.Quarterly, _ => null },
            Today, registered, sides,
            [.. stored.Where(x => x.Entry.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction)
                .Select(x => new VatPriorPart(x.Entry.Register, x.Entry.SaleDate,
                    [.. x.Bases.Select(b => new VatEntryBaseItem(b.VatCategoryId, b.VatRateId, b.NetAmount, b.VatAmount))],
                    x.Entry.ManualChangedAtUtc is not null))]);
    }

    public async Task<VatEntryProposal> Propose(int documentId, VatEntryProposalRequest? request, CancellationToken ct)
    {
        foreach (var period in new[] { request?.SalePeriod, request?.PurchasePeriod }.OfType<int>())
            if (!VatEntryRules.ValidPeriod(period)) throw new VatEntryException(400, "validation_failed", "Miesiąc w postaci RRRRMM.",
                new() { ["Period"] = ["Miesiąc w postaci RRRRMM."] });
        var loaded = await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var stored = await Stored(documentId, ct);
        var result = VatEntryCalculator.Propose(loaded.Source, await Context(loaded.Source, stored, ct), request);
        return new(documentId, Convert.ToBase64String(loaded.RowVersion), result.Entries, result.Lines, result.Warnings, result.Blocking, result.HasBuyerRate, result.HasMargin,
            State(stored));
    }

    // §7.11: propozycja wiersza ulgi na złe długi (wierzyciel) albo korekty dłużnika i zwiększeń po zapłacie. Nic nie zapisuje.
    public async Task<VatEntryProposal> BadDebtProposal(int documentId, VatBadDebtRequest? request, CancellationToken ct)
    {
        if (request is null || string.IsNullOrWhiteSpace(request.Kind))
            throw new VatEntryException(400, "validation_failed", "Wybierz rodzaj korekty.", new() { ["Kind"] = ["Wybierz rodzaj korekty."] });
        if (request.Period is { } period && !VatEntryRules.ValidPeriod(period))
            throw new VatEntryException(400, "validation_failed", "Miesiąc w postaci RRRRMM.", new() { ["Period"] = ["Miesiąc w postaci RRRRMM."] });
        var loaded = await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var source = loaded.Source;
        var stored = await Stored(documentId, ct);
        var entries = stored.Select(x => Adjustment(x, source)).ToList();
        var dues = await db.DocumentPayments.AsNoTracking()
            .Where(x => x.DocumentId == documentId && x.PaymentKind == DocumentPaymentKind.Due && x.Date != null)
            .Select(x => x.Date!.Value).Distinct().ToListAsync(ct);
        var result = VatBadDebtCalculator.Propose(source, entries, request, dues, Today);
        return new(documentId, Convert.ToBase64String(loaded.RowVersion), result.Entries, result.Lines, result.Warnings, result.Blocking,
            RegisterState: State(stored));
    }

    private static VatAdjustmentEntry Adjustment(StoredEntry x, VatEntrySource source) => new(x.Entry.Id, x.Entry.Register, x.Entry.EventKind,
        x.Entry.VatRegisterId, x.Entry.Period, x.Entry.RelatedEntryId, [.. x.Amounts.Select(a => new VatRegisterAmountItem(a.Field, a.Amount))],
        x.Entry.Register == VatRegisterKind.Sale && source.Direction == DocumentDirection.Purchase);

    // §7.11: propozycja mogła powstać przed innym zapisem, a kwoty da się poprawić ręcznie — sumę korekt sprawdzamy na tym, co zostanie w ewidencji.
    private static void EnsureBadDebtLimit(IEnumerable<VatAdjustmentEntry> entries)
    {
        if (VatBadDebtCalculator.Exceeded([.. entries]) is { } problem) throw Error(409, "vat_bad_debt_exceeded", problem);
    }

    // §7.11: zmiana wierszy, od których policzono ulgę — kwoty wiersza (null: wiersz znika) porównujemy z ulgami pod tą samą blokadą.
    private async Task EnsureBadDebtBasis(int entryId, VatRegisterAmountItem[]? amounts, VatEntrySource source, CancellationToken ct)
    {
        var before = (await Stored(source.DocumentId, ct)).Select(x => Adjustment(x, source)).ToList();
        EnsureBadDebtBasis(before, [.. before.Where(x => x.Id != entryId || amounts is not null).Select(x => x.Id == entryId ? x with { Amounts = amounts! } : x)]);
    }

    private static void EnsureBadDebtBasis(IReadOnlyList<VatAdjustmentEntry> before, IReadOnlyList<VatAdjustmentEntry> after)
    {
        if (VatBadDebtCalculator.BasisProblem(before, after) is { } problem) throw Error(409, "vat_bad_debt_basis", problem);
    }

    public async Task<VatDocumentRegister> Read(int documentId, CancellationToken ct)
    {
        var loaded = await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        return await Read(loaded.Source, ct);
    }

    private async Task<VatDocumentRegister> Read(VatEntrySource source, CancellationToken ct)
    {
        var stored = await Stored(source.DocumentId, ct);
        var names = await db.VatRegisters.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name ?? x.Code, ct);
        var items = stored.Select(x => Item(x, names, source)).ToArray();
        var reviews = await db.VatRegisterCoverage.AsNoTracking().Where(x => x.DocumentId == source.DocumentId).ToListAsync(ct);
        var map = await MapRows(ct);
        var coverageEntries = stored.Select(x => new VatCoverageEntry(x.Entry.Register, x.Entry.EventKind,
            x.Entry.ManualChangedAtUtc is not null && x.Bases.Count > 0,
            [.. x.Bases.Select(b => new VatEntryBaseItem(b.VatCategoryId, b.VatRateId, b.NetAmount, b.VatAmount))])).ToList();
        var sides = new List<string>();
        if (source.Direction == DocumentDirection.Sale || source.DefaultSaleRegisterId is not null || stored.Any(x => x.Entry.Register == VatRegisterKind.Sale))
            sides.Add(VatRegisterKind.Sale);
        if (source.Direction == DocumentDirection.Purchase || stored.Any(x => x.Entry.Register == VatRegisterKind.Purchase))
            sides.Add(VatRegisterKind.Purchase);
        var coverage = sides.Select(side =>
        {
            var review = reviews.FirstOrDefault(x => x.Register == side);
            return VatEntryRules.Coverage(side, source, map, coverageEntries, review?.Note, review is null ? null : Convert.ToBase64String(review.RowVersion));
        }).Where(x => x.State != VatCoverageStates.NotApplicable || source.Direction == DocumentDirection.Sale && x.Register == VatRegisterKind.Sale).ToArray();
        return new(items, coverage);
    }

    private static VatRegisterEntryItem Item(StoredEntry x, IReadOnlyDictionary<int, string> names, VatEntrySource source)
    {
        var e = x.Entry;
        var unmatched = x.Lines.Count == 0 ? 0 : VatEntryRules.Match([.. x.Lines.Select(Stored)], source.Lines).Count(o => o is null);
        return new VatRegisterEntryItem(e.Id, e.Register, e.Period, e.ImportId, e.LineNumber, e.PaymentDueDate, e.PaidDate,
            [.. x.Amounts.Select(a => new VatRegisterAmountItem(a.Field, a.Amount))], [.. x.Markers])
        {
            DocumentId = e.DocumentId,
            VatRegisterId = e.VatRegisterId,
            VatRegisterName = names.TryGetValue(e.VatRegisterId, out var name) ? name : null,
            SaleDate = e.SaleDate,
            IssueDate = e.IssueDate,
            ReceivedDate = e.ReceivedDate,
            EventKind = e.EventKind,
            ExportToJpk = e.ExportToJpk,
            ExclusionReason = e.ExclusionReason,
            DeductionPercent = e.DeductionPercent,
            ProportionYear = e.ProportionYear,
            ProportionPercent = e.ProportionPercent,
            ReduceNetAmount = e.ReduceNetAmount,
            ExchangeRate = e.ExchangeRate,
            ManualChangedAtUtc = e.ManualChangedAtUtc,
            Notes = e.Notes,
            RowVersion = Convert.ToBase64String(e.RowVersion),
            Bases = [.. x.Bases.Select(b => new VatEntryBaseItem(b.VatCategoryId, b.VatRateId, b.NetAmount, b.VatAmount))],
            Lines = [.. x.Lines.Select(l => new VatEntryLineItem(l.Ordinal, l.LineNumber, l.LineUid, l.Name, l.NetAmount, l.VatAmount, l.VatCategoryId,
                l.VatRateId, l.IsBeforeCorrection, l.ExchangeRate, l.ExchangeRateSource, l.NetAmountPln, l.VatAmountPln))],
            UnmatchedLines = unmatched,
            RelatedEntryId = e.RelatedEntryId,
            MarginPurchaseValue = e.MarginPurchaseValue,
            MarginNote = e.MarginNote
        };
    }

    private static string Snapshot(VatRegisterEntryItem item) => JsonSerializer.Serialize(item with { RowVersion = "" }, Json);

    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));

    // Wpis wierszy dokumentu (§7.1). Ponowienie tej samej operacji zwraca zapisany wynik; inna treść — 409.
    public async Task<(VatDocumentRegister Result, bool Replay)> Save(int documentId, VatEntrySaveRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty || request.Entries is not { Length: > 0 and <= 400 })
            throw new VatEntryException(400, "validation_failed", "Brak wierszy albo klucza operacji.", new() { ["Entries"] = ["Podaj od 1 do 400 wierszy i klucz operacji."] });
        var registers = await Registers(ct);
        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < request.Entries.Length; i++)
            foreach (var (key, value) in VatEntryRules.Validate(request.Entries[i], registers.GetValueOrDefault(request.Entries[i]?.VatRegisterId ?? 0), $"Entries[{i}]."))
                errors[key] = value;
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", "Popraw wiersze ewidencji.", errors);
        var hash = Hash(new { documentId, request.DocumentRowVersion, request.Entries });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == OperationKind && x.OperationId == request.OperationId, ct);
        if (previous is not null)
            return previous.RequestHash == hash ? (JsonSerializer.Deserialize<VatDocumentRegister>(previous.ResponseJson, Json)!, true)
                : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
        var loaded = await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        if (Convert.ToBase64String(loaded.RowVersion) != request.DocumentRowVersion)
            throw Error(409, "document_changed", "Dokument zmienił się po przygotowaniu propozycji — przygotuj ją ponownie.");
        await EnsureOpen(request.Entries.Select(x => x.Period), ct);
        var source = loaded.Source;
        var storedEntries = await Stored(documentId, ct);
        EnsureState(request, storedEntries);
        var (registered, _) = Registered(source, storedEntries);
        // Starszy klient mógł wysłać wyliczenie z domyślną stawką bez decyzji operatora.
        var ordinary = request.Entries.Where(x => x.EventKind is null or VatEntryEventKind.Regular or VatEntryEventKind.Correction).ToArray();
        if (ordinary.Length > 0)
        {
            if (source.SaleDate is null && source.IssueDate is null && (source.Direction != DocumentDirection.Sale ||
                source.IsCorrection || source.Lines.Count == 0 || source.Lines.Any(x => x.SaleDate is null)))
                throw Error(400, "vat_date_required", "Uzupełnij datę dokumentu przed zapisem w ewidencji VAT.");
            var context = await Context(source, storedEntries, ct);
            foreach (var draft in ordinary)
            {
                var choice = new VatEntryProposalRequest(BuyerRateId: draft.BuyerRateId, MarginPurchaseValue: draft.MarginPurchaseValue,
                    MarginRateId: draft.MarginRateId);
                VatEntryCalculator.CheckRates(source, context, choice,
                    source.Direction == DocumentDirection.Purchase ? VatRegisterKind.Purchase : draft.Register,
                    message => throw Error(400, "vat_rate_required", message));
            }
        }
        // §7.11: zwiększenie po zapłacie wskazuje zmniejszenie tego samego dokumentu i tej samej strony.
        for (var i = 0; i < request.Entries.Length; i++)
        {
            var draft = request.Entries[i];
            if (draft.RelatedEntryId is not { } relatedId) continue;
            var expected = draft.EventKind == VatEntryEventKind.BadDebtPaid ? VatEntryEventKind.BadDebt : VatEntryEventKind.DebtorCorr;
            if (!storedEntries.Any(x => x.Entry.Id == relatedId && x.Entry.EventKind == expected && x.Entry.Register == draft.Register))
                throw new VatEntryException(400, "validation_failed", "Zapłata musi wskazywać korektę tej faktury.",
                    new() { [$"Entries[{i}].RelatedEntryId"] = ["Wskaż wiersz ulgi albo korekty tej faktury."] });
        }
        List<VatAdjustmentEntry> adjustments = [.. storedEntries.Select(x => Adjustment(x, source))];
        List<VatAdjustmentEntry> saved = [.. adjustments, .. request.Entries.Select(x => new VatAdjustmentEntry(0, x.Register, x.EventKind ?? VatEntryEventKind.Regular,
            x.VatRegisterId, x.Period, x.RelatedEntryId, x.Amounts ?? [], x.Register == VatRegisterKind.Sale && source.Direction == DocumentDirection.Purchase))];
        if (request.Entries.Any(x => VatBadDebtCalculator.Kinds.Contains(x.EventKind ?? ""))) EnsureBadDebtLimit(saved);
        else EnsureBadDebtBasis(adjustments, saved);
        foreach (var side in request.Entries.GroupBy(x => x.Register))
        {
            var ordinals = side.SelectMany(x => x.Lines ?? []).Select(x => x.Ordinal).ToList();
            if (ordinals.Count != ordinals.Distinct().Count() || ordinals.Any(registered[side.Key].Contains))
                throw Error(409, "vat_entry_line_registered", "Pozycja jest już ujęta w ewidencji tej strony — przygotuj propozycję ponownie.");
            foreach (var line in side.SelectMany(x => x.Lines ?? []))
            {
                var current = source.Lines.FirstOrDefault(x => x.Ordinal == line.Ordinal);
                if (current is null || current.CategoryId != line.VatCategoryId || current.RateId != line.VatRateId || current.Net != line.NetAmount || current.Vat != line.VatAmount)
                    throw Error(409, "document_changed", "Pozycje dokumentu zmieniły się po przygotowaniu propozycji — przygotuj ją ponownie.");
            }
        }
        var created = await Insert(source, request.Entries, ct);
        await Consent(documentId, request.Entries.Where(x => x.ExportToJpk).Select(x => x.Period), new { hash, State = State(storedEntries) }, request.Agreement, actor, ct);
        var result = await Read(source, ct);
        AuditCreated(created, result, actor);
        db.IdempotentOperations.Add(new IdempotentOperation(request.OperationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(result, Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    private void AuditCreated(IEnumerable<VatRegisterEntry> created, VatDocumentRegister result, VatEntryActor actor)
    {
        foreach (var entry in created)
            db.DocumentChanges.Add(new DocumentChange("VatRegisterEntry", entry.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId,
                null, Snapshot(result.Entries.Single(x => x.Id == entry.Id))));
    }

    // Nowe wiersze ewidencji (pod blokadą i w transakcji wywołującego, po sprawdzeniu okresów i pozycji).
    private async Task<List<VatRegisterEntry>> Insert(VatEntrySource source, VatEntryDraft[] drafts, CancellationToken ct)
    {
        var created = new List<VatRegisterEntry>();
        foreach (var draft in drafts)
        {
            var entry = new VatRegisterEntry
            {
                DocumentId = source.DocumentId,
                Register = draft.Register,
                Period = draft.Period,
                VatRegisterId = draft.VatRegisterId,
                SaleDate = draft.SaleDate ?? source.SaleDate ?? source.IssueDate,
                IssueDate = source.IssueDate,
                ReceivedDate = source.ReceivedDate,
                EventKind = draft.EventKind ?? VatEntryEventKind.Regular,
                MarginPurchaseValue = draft.MarginPurchaseValue,
                MarginNote = string.IsNullOrWhiteSpace(draft.MarginNote) ? null : draft.MarginNote.Trim(),
                RelatedEntryId = draft.RelatedEntryId,
                PaymentDueDate = draft.PaymentDueDate,
                PaidDate = draft.PaidDate,
                ExportToJpk = draft.ExportToJpk,
                ExclusionReason = draft.ExclusionReason,
                DeductionPercent = draft.DeductionPercent,
                ProportionYear = draft.ProportionYear,
                ProportionPercent = draft.ProportionPercent,
                ReduceNetAmount = draft.ReduceNetAmount,
                ExchangeRate = draft.ExchangeRate,
                Notes = string.IsNullOrWhiteSpace(draft.Notes) ? null : draft.Notes.Trim()
            };
            db.VatRegisterEntries.Add(entry);
            created.Add(entry);
        }
        await db.SaveChangesAsync(ct);
        for (var i = 0; i < created.Count; i++) AddChildren(created[i].Id, drafts[i].Amounts, drafts[i].Markers, drafts[i].Bases, drafts[i].Lines);
        await db.SaveChangesAsync(ct);
        return created;
    }

    private void AddChildren(int entryId, VatRegisterAmountItem[]? amounts, string[]? markers, VatEntryBaseItem[]? bases, VatEntryLineItem[]? lines)
    {
        foreach (var amount in amounts ?? []) db.VatRegisterAmounts.Add(new VatRegisterAmount { EntryId = entryId, Field = amount.Field, Amount = amount.Amount });
        foreach (var marker in (markers ?? []).Distinct()) db.VatRegisterMarkers.Add(new VatRegisterMarker { EntryId = entryId, Code = marker });
        foreach (var b in bases ?? [])
            db.VatRegisterEntryBases.Add(new VatRegisterEntryBase { EntryId = entryId, VatCategoryId = b.VatCategoryId, VatRateId = b.VatRateId, NetAmount = b.NetAmount, VatAmount = b.VatAmount });
        foreach (var l in lines ?? [])
            db.VatRegisterEntryLines.Add(new VatRegisterEntryLine
            {
                EntryId = entryId,
                Ordinal = l.Ordinal,
                LineNumber = l.LineNumber,
                LineUid = l.LineUid,
                Name = l.Name is { Length: > 256 } name ? name[..256] : l.Name,
                NetAmount = l.NetAmount,
                VatAmount = l.VatAmount,
                VatCategoryId = l.VatCategoryId,
                VatRateId = l.VatRateId,
                IsBeforeCorrection = l.IsBeforeCorrection,
                ExchangeRate = l.ExchangeRate,
                ExchangeRateSource = l.ExchangeRateSource,
                NetAmountPln = l.NetAmountPln,
                VatAmountPln = l.VatAmountPln
            });
    }

    private async Task<(VatRegisterEntry Entry, VatEntrySource Source, VatRegisterEntryItem Before)> Locked(int entryId, string? rowVersion, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var entry = await db.VatRegisterEntries.SingleOrDefaultAsync(x => x.Id == entryId, ct) ?? throw Error(404, "vat_entry_not_found", "Nie znaleziono wiersza ewidencji.");
        if (Convert.ToBase64String(entry.RowVersion) != rowVersion)
            throw Error(409, "vat_entry_conflict", "Ktoś zmienił wiersz ewidencji. Odśwież ewidencję dokumentu i ponów zmianę.");
        var source = (await Source(entry.DocumentId, ct))!.Value.Source;
        var before = (await Read(source, ct)).Entries.Single(x => x.Id == entryId);
        return (entry, source, before);
    }

    // Zmiana miesiąca, rejestru (tej samej strony), daty, kwot i oznaczeń. Ręczna zmiana wiersza z importu albo kwot bez
    // objętej części stopki ustawia znacznik ręcznej zmiany (§7.1, §9 „konflikt”).
    public async Task<VatDocumentRegister> Update(int entryId, VatEntryUpdateRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (entry, source, before) = await Locked(entryId, request?.RowVersion, ct);
        var errors = VatEntryRules.ValidateUpdate(request, entry.Register, (await Registers(ct)).GetValueOrDefault(request?.VatRegisterId ?? 0));
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", "Popraw wiersz ewidencji.", errors);
        var value = request!;
        await EnsureOpen([entry.Period, value.Period], ct);
        var amounts = value.Amounts ?? [];
        if (entry.Register == VatRegisterKind.Sale)
        {
            var marked = (value.Markers ?? []).Contains(JpkV7Fields.BasisCorrection);
            if (marked != (entry.EventKind is VatEntryEventKind.BadDebt or VatEntryEventKind.BadDebtPaid))
                throw Error(400, "validation_failed", "Oznaczenie ulgi nie odpowiada rodzajowi zdarzenia.");
            if (JpkV7Writer.ReliefError(marked, entry.PaymentDueDate, entry.PaidDate, amounts.Select(x => x.Amount)) is { } problem)
                throw Error(400, "validation_failed", problem);
        }
        var amountsChanged = !before.Amounts.OrderBy(x => x.Field).SequenceEqual(amounts.OrderBy(x => x.Field));
        if (amountsChanged && VatBadDebtCalculator.Kinds.Contains(entry.EventKind))
            EnsureBadDebtLimit((await Stored(entry.DocumentId, ct)).Select(x => Adjustment(x, source)).Select(x => x.Id == entryId ? x with { Amounts = amounts } : x));
        else if (amountsChanged) await EnsureBadDebtBasis(entryId, amounts, source, ct);
        entry.Period = value.Period;
        entry.VatRegisterId = value.VatRegisterId;
        entry.SaleDate = value.SaleDate;
        entry.ExportToJpk = value.ExportToJpk;
        entry.ExclusionReason = value.ExclusionReason;
        entry.Notes = string.IsNullOrWhiteSpace(value.Notes) ? null : value.Notes.Trim();
        if (entry.ImportId is not null) entry.ManualChangedAtUtc = clock.GetUtcNow();
        else if (value.Bases is not null) entry.ManualChangedAtUtc = null;
        else if (amountsChanged && before.Bases.Length > 0) entry.ManualChangedAtUtc = clock.GetUtcNow();
        db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.VatRegisterAmounts.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
        await db.VatRegisterMarkers.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
        if (value.Bases is not null) await db.VatRegisterEntryBases.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
        AddChildren(entryId, amounts, value.Markers, value.Bases, null);
        await db.SaveChangesAsync(ct);
        var result = await Read(source, ct);
        var after = result.Entries.Single(x => x.Id == entryId);
        if (Snapshot(before) != Snapshot(after with { ManualChangedAtUtc = before.ManualChangedAtUtc }))
        {
            // Sama uwaga nie zmienia pliku JPK.
            if (Snapshot(before with { Notes = null }) != Snapshot(after with { Notes = null, ManualChangedAtUtc = before.ManualChangedAtUtc }))
                await Consent(source.DocumentId, new[] { before, after }.Where(x => x.ExportToJpk).Select(x => x.Period), new { entryId, value.RowVersion, After = Snapshot(after with { ManualChangedAtUtc = null }) },
                    value.Agreement, actor, ct);
            db.DocumentChanges.Add(new DocumentChange("VatRegisterEntry", entryId, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId,
                Snapshot(before), Snapshot(after)));
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return result;
        }
        // Bez zmian: bez nowej wersji i historii.
        await transaction.RollbackAsync(ct);
        db.ChangeTracker.Clear();
        return await Read(source, ct);
    }

    // „Wycofaj z ewidencji” — usuwa wiersz, dokument zostaje; historia w audycie. Zmniejszenia wskazywanego przez
    // zwiększenie (ulga na złe długi) nie wycofuje się (§7.1, §7.11).
    public async Task<VatDocumentRegister> Withdraw(int entryId, string? rowVersion, VatEntryActor actor, CancellationToken ct, string? agreement = null)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var (entry, source, before) = await Locked(entryId, rowVersion, ct);
        if (await db.VatRegisterEntries.AnyAsync(x => x.RelatedEntryId == entryId, ct))
            throw Error(409, "vat_entry_related", "Z tym wierszem są powiązane późniejsze wiersze (np. zwiększenie po zapłacie) — najpierw wycofaj je.");
        await EnsureOpen([entry.Period], ct);
        await EnsureBadDebtBasis(entryId, null, source, ct);
        await Remove(entry, before, actor, ct);
        await Consent(entry.DocumentId, entry.ExportToJpk ? [entry.Period] : [], new { Withdrawn = entryId, rowVersion }, agreement, actor, ct);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await Read(source, ct);
    }

    // ADR-092 §11.24: wszystkie wiersze usuwanego dokumentu, w transakcji i pod blokadą wywołującego. Zgodę na usunięcie daje DocumentWriter.
    internal async Task WithdrawDocument(int documentId, VatEntryActor actor, CancellationToken ct)
    {
        var rows = await Stored(documentId, ct);
        if (rows.Count == 0) return;
        await EnsureOpen(rows.Select(x => x.Entry.Period), ct);
        var items = (await Read(documentId, ct)).Entries;
        // Najpierw wiersze wskazujące inny wiersz dokumentu (zwiększenie po zapłacie).
        foreach (var row in rows.OrderByDescending(x => x.Entry.RelatedEntryId is not null))
            await Remove(await db.VatRegisterEntries.SingleAsync(x => x.Id == row.Entry.Id, ct), items.Single(x => x.Id == row.Entry.Id), actor, ct);
    }

    private async Task Remove(VatRegisterEntry entry, VatRegisterEntryItem before, VatEntryActor actor, CancellationToken ct)
    {
        await DeleteCalculated(entry.Id, ct);
        await db.VatRegisterEntryMarginSources.Where(x => x.EntryId == entry.Id).ExecuteDeleteAsync(ct);
        db.VatRegisterEntries.Remove(entry);
        db.DocumentChanges.Add(new DocumentChange("VatRegisterEntry", entry.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId,
            Snapshot(before), null));
        await db.SaveChangesAsync(ct);
    }

    private async Task DeleteCalculated(int entryId, CancellationToken ct)
    {
        await db.VatRegisterAmounts.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
        await db.VatRegisterMarkers.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryBases.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
        await db.VatRegisterEntryLines.Where(x => x.EntryId == entryId).ExecuteDeleteAsync(ct);
    }

    // Decyzja „rozpatrzono w całości” (§7.1, §9 pkt 16): nowa (RowVersion null) albo zmiana uwagi; Remove — wycofanie decyzji.
    public async Task<VatDocumentRegister> Review(int documentId, string register, VatCoverageRequest? request, bool remove, VatEntryActor actor, CancellationToken ct)
    {
        if (register is not (VatRegisterKind.Sale or VatRegisterKind.Purchase)) throw Error(404, "vat_register_side_unknown", "Strona: Sale albo Purchase.");
        if (request?.Note?.Length > 500)
            throw new VatEntryException(400, "validation_failed", "Uwaga: najwyżej 500 znaków.", new() { ["Note"] = ["Najwyżej 500 znaków."] });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var loaded = await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var row = await db.VatRegisterCoverage.SingleOrDefaultAsync(x => x.DocumentId == documentId && x.Register == register, ct);
        if (row is null ? remove || request?.RowVersion is not null : Convert.ToBase64String(row.RowVersion) != request?.RowVersion)
            throw Error(409, "vat_coverage_conflict", "Ktoś zmienił decyzję o tym dokumencie. Odśwież ewidencję dokumentu.");
        string? before = row is null ? null : JsonSerializer.Serialize(new { row.DocumentId, row.Register, row.Note }, Json);
        if (remove) db.VatRegisterCoverage.Remove(row!);
        else
        {
            if (row is null) { row = new VatRegisterCoverage { DocumentId = documentId, Register = register }; db.VatRegisterCoverage.Add(row); }
            row.Note = string.IsNullOrWhiteSpace(request?.Note) ? null : request.Note.Trim();
            if (row.Id != 0) db.Entry(row).Property(x => x.UpdatedAtUtc).IsModified = true;
        }
        await db.SaveChangesAsync(ct);
        var after = remove ? null : JsonSerializer.Serialize(new { row!.DocumentId, row.Register, row.Note }, Json);
        if (before != after)
        {
            db.DocumentChanges.Add(new DocumentChange("VatRegisterCoverage", row!.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, after));
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        return await Read(loaded.Source, ct);
    }

    // Lista pomocnicza (§7.1): dokumenty poza ewidencją, ujęte częściowo, „nie ustalono” i „do sprawdzenia” po jednej
    // stronie, z tą samą regułą kompletności co zakładka dokumentu (VatEntryRules.Coverage), liczone zbiorczo.
    // Miesiąc dokumentu: sprzedaż — data sprzedaży (bez niej wystawienia), zakup — data wpływu (bez niej wystawienia);
    // dokumenty bez dat — w każdym miesiącu.
    public Task<VatPendingDocument[]> Pending(VatPendingRequest? request, CancellationToken ct) => Pending(request, true, ct);

    // ADR-092 §3.4: liczba dokumentów do ujęcia w każdym miesiącu zakresu (zakładki miesięcy); dokumenty bez dat — Period null.
    public async Task<DocumentMonthCount[]> PendingMonths(VatPendingRequest? request, CancellationToken ct) =>
        PendingMonth.Counts((await Pending(request, false, ct)).GroupBy(x => x.PeriodDate is { } date ? TablePeriods.Of(date) : 0).ToDictionary(x => x.Key, x => x.Count()));

    // Ile dokumentów miesięcy program sprawdza i ile „do ujęcia” pokazuje naraz. Dokumenty już ujęte nie zajmują miejsca na liście (ADR-109).
    private const int PendingChecked = 200_000, PendingShown = 5000;

    private async Task<VatPendingDocument[]> Pending(VatPendingRequest? request, bool names, CancellationToken ct)
    {
        if (request is null || request.Register is not (VatRegisterKind.Sale or VatRegisterKind.Purchase) || !TablePeriods.ValidMonth(request.From) ||
            !TablePeriods.ValidMonth(request.To) || request.From > request.To || TablePeriods.Months(request.From, request.To) > TablePeriods.MaxMonths)
            throw Error(400, "vat_pending_invalid", "Nieprawidłowa strona albo miesiące listy.");
        var side = request.Register;
        var (first, next) = (TablePeriods.First(request.From), TablePeriods.Next(request.To));
        var candidates = DocumentTableQuery.Rows(db).Where(x => side == VatRegisterKind.Purchase
            ? x.Direction == DocumentDirection.Purchase
            : x.Direction == DocumentDirection.Sale || db.DocumentKinds.Any(k => k.Id == x.Document.DocumentKindId && k.DefaultSaleVatRegisterId != null));
        candidates = candidates.Where(x => (x.Direction == DocumentDirection.Sale ? x.Document.SaleDate ?? x.Document.IssueDate : x.Document.ReceivedDate ?? x.Document.IssueDate) == null ||
            (x.Direction == DocumentDirection.Sale ? x.Document.SaleDate ?? x.Document.IssueDate : x.Document.ReceivedDate ?? x.Document.IssueDate) >= first &&
            (x.Direction == DocumentDirection.Sale ? x.Document.SaleDate ?? x.Document.IssueDate : x.Document.ReceivedDate ?? x.Document.IssueDate) < next);
        var docs = await candidates.OrderBy(x => x.Document.Id).Select(x => new
        {
            x.Document.Id,
            x.Document.DocumentKindId,
            x.Symbol,
            x.Direction,
            x.Document.Number,
            x.Document.IssueDate,
            x.Document.SaleDate,
            x.Document.ReceivedDate,
            x.Document.CurrencyCode,
            x.Document.TotalAmount,
            x.Document.Attention
        }).Take(PendingChecked + 1).ToListAsync(ct);
        if (docs.Count > PendingChecked) throw Error(400, "vat_pending_too_many", "Za dużo dokumentów w wybranych miesiącach — wybierz krótszy okres.");
        var ids = docs.Select(x => x.Id).ToList();
        var kinds = await db.DocumentKinds.AsNoTracking().ToDictionaryAsync(x => x.Id, x => new { x.DefaultSaleVatRegisterId, x.DefaultPurchaseVatRegisterId }, ct);
        var summaries = (await db.DocumentVatSummaries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).OrderBy(x => x.Id)
            .Select(x => new { x.DocumentId, Item = new VatSourceSummary(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.VatAmountPLN) }).ToListAsync(ct))
            .ToLookup(x => x.DocumentId, x => x.Item);
        var withoutSummary = ids.Where(id => !summaries.Contains(id)).ToList();
        var lines = (await db.DocumentLines.AsNoTracking().Where(x => withoutSummary.Contains(x.DocumentId) && x.VatCategoryId != null).OrderBy(x => x.Id)
            .Select(x => new { x.DocumentId, x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, x.IsBeforeCorrection }).ToListAsync(ct))
            .ToLookup(x => x.DocumentId, x => new VatSourceLine(0, null, null, null, x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount, null,
                x.IsBeforeCorrection, null, null, null));
        var entries = await db.VatRegisterEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId) && x.Register == side)
            .Select(x => new { x.Id, x.DocumentId, x.EventKind, Manual = x.ManualChangedAtUtc != null }).ToListAsync(ct);
        var entryIds = entries.Select(x => x.Id).ToList();
        var bases = (await db.VatRegisterEntryBases.AsNoTracking().Where(x => entryIds.Contains(x.EntryId)).ToListAsync(ct))
            .ToLookup(x => x.EntryId, x => new VatEntryBaseItem(x.VatCategoryId, x.VatRateId, x.NetAmount, x.VatAmount));
        var byDocument = entries.ToLookup(x => x.DocumentId, x => new VatCoverageEntry(side, x.EventKind, x.Manual && bases[x.Id].Any(), [.. bases[x.Id]]));
        var reviewed = (await db.VatRegisterCoverage.AsNoTracking().Where(x => ids.Contains(x.DocumentId) && x.Register == side)
            .Select(x => x.DocumentId).ToListAsync(ct)).ToHashSet();
        var map = await MapRows(ct);
        var pending = new List<VatPendingDocument>();
        foreach (var d in docs)
        {
            if (reviewed.Contains(d.Id)) continue;
            var kind = kinds.GetValueOrDefault(d.DocumentKindId);
            var source = new VatEntrySource(d.Id, d.Direction, d.IssueDate, d.SaleDate, d.ReceivedDate, null, d.CurrencyCode, null, null,
                kind?.DefaultSaleVatRegisterId, kind?.DefaultPurchaseVatRegisterId, [.. lines[d.Id]], [.. summaries[d.Id]], new HashSet<string>(),
                Attention: d.Attention);
            var coverage = VatEntryRules.Coverage(side, source, map, [.. byDocument[d.Id]], null, null);
            if (coverage.State is not (VatCoverageStates.None or VatCoverageStates.Partial or VatCoverageStates.Unknown or VatCoverageStates.Check)) continue;
            pending.Add(new VatPendingDocument(d.Id, d.Symbol, d.Number, d.IssueDate,
                d.Direction == DocumentDirection.Sale ? d.SaleDate ?? d.IssueDate : d.ReceivedDate ?? d.IssueDate, null, d.TotalAmount,
                d.CurrencyCode, coverage.State, coverage.Groups.Sum(g => g.NetAmount - g.CoveredNet), coverage.Groups.Sum(g => g.VatAmount - g.CoveredVat)));
        }
        if (!names) return [.. pending];
        if (pending.Count > PendingShown) throw Error(400, "vat_pending_too_many", "Za dużo dokumentów do ujęcia w wybranych miesiącach — wybierz krótszy okres.");
        // Nazwy tylko dla dokumentów, które zostały na liście.
        var shown = pending.Select(x => x.DocumentId).ToList();
        var counterparties = await DocumentTableQuery.Rows(db).Where(x => shown.Contains(x.Document.Id)).Select(x => new { x.Document.Id, x.CounterpartyName })
            .ToDictionaryAsync(x => x.Id, x => x.CounterpartyName, ct);
        return [.. pending.Select(x => x with { CounterpartyName = counterparties.GetValueOrDefault(x.DocumentId) })];
    }

    // §7.11: podpowiedzi ulgi na złe długi (sprzedaż) i korekty niezapłaconego zakupu: dokumenty strony z terminem płatności
    // (rata), którego 90. dzień przypada w wybranych miesiącach, ujęte w ewidencji (wiersze zwykłe, korekty, import), bez
    // wcześniejszego zmniejszenia dla tego terminu. Zakupy z VAT należnym nabywcy (WNT, RC) pominięte — art. 89b ich nie
    // dotyczy. O zapłacie program nie wie — listę przegląda użytkownik.
    public async Task<VatBadDebtCandidate[]> BadDebtCandidates(VatPendingRequest? request, CancellationToken ct)
    {
        if (request is null || request.Register is not (VatRegisterKind.Sale or VatRegisterKind.Purchase) || !TablePeriods.ValidMonth(request.From) ||
            !TablePeriods.ValidMonth(request.To) || request.From > request.To || TablePeriods.Months(request.From, request.To) > TablePeriods.MaxMonths)
            throw Error(400, "vat_pending_invalid", "Nieprawidłowa strona albo miesiące listy.");
        var side = request.Register;
        var sale = side == VatRegisterKind.Sale;
        var (dueFrom, dueTo) = (TablePeriods.First(request.From).AddDays(-90), TablePeriods.Next(request.To).AddDays(-90));
        var dues = await db.DocumentPayments.AsNoTracking()
            .Where(x => x.PaymentKind == DocumentPaymentKind.Due && x.Date != null && x.Date >= dueFrom && x.Date < dueTo)
            .Select(x => new { x.DocumentId, Date = x.Date!.Value }).Distinct().ToListAsync(ct);
        var ids = dues.Select(x => x.DocumentId).Distinct().ToList();
        var direction = sale ? DocumentDirection.Sale : DocumentDirection.Purchase;
        var docs = await DocumentTableQuery.Rows(db).Where(x => ids.Contains(x.Document.Id) && x.Direction == direction)
            .Select(x => new { x.Document.Id, x.Symbol, x.Document.Number, x.Document.IssueDate, x.CounterpartyName, x.Document.TotalAmount, x.Document.CurrencyCode })
            .ToListAsync(ct);
        var entries = await db.VatRegisterEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId))
            .Select(x => new { x.Id, x.DocumentId, x.Register, x.EventKind, x.PaymentDueDate }).ToListAsync(ct);
        var basisIds = entries.Where(x => x.Register == side && x.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction or VatEntryEventKind.Imported)
            .Select(x => x.Id).ToList();
        string[] taxFields = sale ? [.. JpkV7Fields.DomesticRatePairs.Select(x => x.Vat)] : [.. JpkV7Fields.DeductedTax];
        var tax = (await db.VatRegisterAmounts.AsNoTracking().Where(x => basisIds.Contains(x.EntryId) && taxFields.Contains(x.Field))
            .Select(x => new { x.EntryId, x.Amount }).ToListAsync(ct)).ToLookup(x => x.EntryId, x => x.Amount);
        var byDocument = entries.ToLookup(x => x.DocumentId);
        var reduction = sale ? VatEntryEventKind.BadDebt : VatEntryEventKind.DebtorCorr;
        var result = new List<VatBadDebtCandidate>();
        foreach (var d in docs)
        {
            var own = byDocument[d.Id].ToList();
            if (!sale && own.Any(x => x.Register == VatRegisterKind.Sale)) continue;
            var vat = own.Where(x => basisIds.Contains(x.Id)).Sum(x => tax[x.Id].Sum());
            if (vat <= 0) continue;
            var documentDues = dues.Where(x => x.DocumentId == d.Id).Select(x => x.Date).Order().ToList();
            foreach (var due in documentDues)
            {
                // Zmniejszenie z tym terminem (albo bez terminu, gdy dokument ma jeden termin) — już rozpatrzone.
                if (own.Any(x => x.EventKind == reduction && (x.PaymentDueDate == due || x.PaymentDueDate is null && documentDues.Count == 1))) continue;
                result.Add(new VatBadDebtCandidate(d.Id, d.Symbol, d.Number, d.IssueDate, d.CounterpartyName, d.TotalAmount, d.CurrencyCode,
                    due, VatBadDebtCalculator.Day90(due), vat));
            }
        }
        return [.. result.OrderBy(x => x.Day90).ThenBy(x => x.DocumentId)];
    }
}
