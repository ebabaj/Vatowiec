using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Documents;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-082 §3–§4: „Do księgi”, zmiana i wycofanie wpisu KPiR, księga miesiąca i dokumenty do ujęcia. Każdy zapis: blokada
// księgi firmy („Kpir”), wersja wiersza, audyt audit.DocumentChanges (RecordType KpirEntry), przy wpisie — trwały wynik
// operacji (OperationKind KpirEntry), atomowo. Wyjątki i wykonawca — wspólne z ewidencją VAT (VatEntryException, VatEntryActor).
public sealed class KpirEntryService(CompanyDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string OperationKind = "KpirEntry";
    public const string LockResource = "Kpir";
    public const int BatchLimit = 500;
    private const string InRevenueRecords = "Dokument jest w ewidencji przychodów (ryczałt). Najpierw wycofaj go z ewidencji.";

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    // Dokument w postaci dla silnika: pozycje w kolejności zapisu, strona przeciwna na dzień wystawienia, VAT odliczony.
    public async Task<(KpirSource Source, byte[] RowVersion)?> Source(int documentId, CancellationToken ct)
    {
        var document = await db.Documents.AsNoTracking().Where(x => x.Id == documentId)
            .Select(x => new { x.Id, x.DocumentKindId, x.Number, x.KsefNumber, x.IssueDate, x.SaleDate, x.ReceivedDate, x.CurrencyCode, x.Description, x.Attention, x.RowVersion })
            .SingleOrDefaultAsync(ct);
        if (document is null) return null;
        var kind = await db.DocumentKinds.AsNoTracking().SingleAsync(x => x.Id == document.DocumentKindId, ct);
        var lines = (await LedgerLines.Read(db, [documentId], ct))[documentId].ToList();
        KpirCounterparty? counterparty = null;
        if (kind.Direction != DocumentDirection.Internal)
        {
            var role = kind.Direction == DocumentDirection.Purchase ? "Seller" : "Buyer";
            var contractorId = await (from p in db.DocumentParties.AsNoTracking()
                                      join r in db.DocumentPartyRoles.AsNoTracking() on p.PartyRoleId equals r.Id
                                      where p.DocumentId == documentId && r.Code == role
                                      orderby p.Id
                                      select (int?)p.ContractorId).FirstOrDefaultAsync(ct);
            if (contractorId is { } id && (await DocumentStore.PartyViews(db, [id], document.IssueDate, ct, documentId)).FirstOrDefault() is { } view)
                counterparty = new KpirCounterparty(view.CountryCode, view.TaxId, view.VatEuId, view.Name, view.Address);
        }
        var purchaseEntries = await db.VatRegisterEntries.AsNoTracking()
            .Where(x => x.DocumentId == documentId && x.Register == VatRegisterKind.Purchase).Select(x => x.Id).ToListAsync(ct);
        decimal? deducted = purchaseEntries.Count == 0 ? null : await db.VatRegisterAmounts.AsNoTracking()
            .Where(x => purchaseEntries.Contains(x.EntryId) && JpkV7Fields.DeductedTax.Contains(x.Field)).SumAsync(x => (decimal?)x.Amount, ct) ?? 0m;
        var summaryVat = await db.DocumentVatSummaries.AsNoTracking().Where(x => x.DocumentId == documentId).SumAsync(x => x.VatAmount, ct);
        if (!await db.DocumentVatSummaries.AnyAsync(x => x.DocumentId == documentId && x.VatAmount != null, ct)) summaryVat = null;
        var currency = document.CurrencyCode is null or "PLN" ? null : await Rate(documentId, summaryVat ?? lines.Sum(x => (x.IsBeforeCorrection ? -1 : 1) * (x.Vat ?? 0)), summaryVat is null, deducted, ct);
        var source = new KpirSource(document.Id, kind.Direction, kind.InvoiceKind?.StartsWith("KOR", StringComparison.Ordinal) == true,
            document.Number, document.KsefNumber, document.IssueDate, document.SaleDate, document.ReceivedDate, document.CurrencyCode,
            document.Description, lines, counterparty, deducted, kind.InvoiceKind,
            await IsInvoiceToReceipt([documentId]).AnyAsync(ct), document.Attention, summaryVat, currency, purchaseEntries.Count == 0 ? null : await DueVat(documentId, ct));
        return (source, document.RowVersion);
    }

    private async Task<decimal?> DueVat(int documentId, CancellationToken ct)
    {
        string[] fields = [.. JpkV7Fields.BuyerVat];
        return await (from a in db.VatRegisterAmounts.AsNoTracking()
                      join e in db.VatRegisterEntries.AsNoTracking() on a.EntryId equals e.Id
                      where e.DocumentId == documentId && e.Register == VatRegisterKind.Sale && fields.Contains(a.Field)
                      select (decimal?)a.Amount).SumAsync(ct);
    }

    // Kurs do podatku dochodowego dokumentów w walucie (ADR-095) — rodzaj INCOME całego dokumentu.
    internal async Task<Dictionary<int, LedgerRate>> IncomeRates(IReadOnlyCollection<int> documentIds, CancellationToken ct) =>
        (await (from r in db.DocumentExchangeRates.AsNoTracking()
                join k in db.ExchangeRateKinds.AsNoTracking() on r.ExchangeRateKindId equals k.Id
                where documentIds.Contains(r.DocumentId) && k.Code == DocumentRateKinds.Income && r.DocumentLineId == null && r.DocumentPaymentId == null && r.Rate != null
                orderby r.Id
                select new { r.DocumentId, Item = new LedgerRate(r.Rate, r.RateTable, r.RateDate, null) }).ToListAsync(ct))
            .GroupBy(x => x.DocumentId).ToDictionary(x => x.Key, x => x.First().Item);

    private async Task<LedgerRate> Rate(int documentId, decimal vat, bool fromLines, decimal? deducted, CancellationToken ct)
    {
        var income = (await IncomeRates([documentId], ct)).GetValueOrDefault(documentId) ?? new LedgerRate(null);
        return deducted is null || vat == 0 ? income : income with { VatPln = await VatInZloty(documentId, vat, fromLines, deducted.Value, ct) };
    }

    // VAT dokumentu zakupu w złotych tak, jak przyjęła go ewidencja VAT: rejestr z pełnym odliczeniem — kwota odliczona; inaczej kwota z faktury,
    // a bez niej kursem wiersza ewidencji. fromLines — faktura bez VAT w stopce (np. import usług): VAT policzony z pozycji.
    private async Task<decimal?> VatInZloty(int documentId, decimal vat, bool fromLines, decimal deducted, CancellationToken ct)
    {
        var entries = await db.VatRegisterEntries.AsNoTracking().Where(x => x.DocumentId == documentId && x.Register == VatRegisterKind.Purchase).ToListAsync(ct);
        if (deducted != 0 && entries.All(x => x is { ImportId: null, ManualChangedAtUtc: null, DeductionPercent: 100m, ProportionYear: null } &&
            x.EventKind is VatEntryEventKind.Regular or VatEntryEventKind.Correction)) return deducted;
        var summaries = await db.DocumentVatSummaries.AsNoTracking().Where(x => x.DocumentId == documentId).Select(x => new { x.VatAmount, x.VatAmountPLN }).ToListAsync(ct);
        if (!fromLines && summaries.All(x => x.VatAmountPLN is not null || x.VatAmount is null or 0)) return summaries.Sum(x => x.VatAmountPLN ?? 0);
        return entries.Select(x => x.ExchangeRate).Distinct().ToList() is [{ } rate]
            ? fromLines ? decimal.Round(vat * rate, 2, MidpointRounding.AwayFromZero) : summaries.Sum(x => x.VatAmountPLN ?? decimal.Round((x.VatAmount ?? 0) * rate, 2, MidpointRounding.AwayFromZero)) : null;
    }

    // Dokumenty z opisem „faktura do paragonu” (FP) — sprzedaż jest już w raporcie kasy.
    internal IQueryable<int> IsInvoiceToReceipt(IReadOnlyCollection<int> documentIds) =>
        from d in db.DocumentDescriptions.AsNoTracking()
        join k in db.DocumentDescriptionKinds.AsNoTracking() on d.DescriptionKindId equals k.Id
        where documentIds.Contains(d.DocumentId) && d.DocumentLineId == null && k.Code == JpkV7Fields.InvoiceToReceipt
        select d.DocumentId;

    internal async Task<KpirContext> Context(CancellationToken ct)
    {
        var categories = await db.AccountingCategories.AsNoTracking()
            .Select(x => new KpirCategory(x.Id, x.Code, x.Name, x.KpirField, x.ResearchCost, x.LumpSumRate, x.CostPercent)).ToDictionaryAsync(x => x.Id, ct);
        // Rok jest smallint — okres RRRRMM liczymy po odczycie (w SQL Year * 100 przepełnia smallint).
        var years = (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.IncomeTaxForm, x.VatStatus }).ToListAsync(ct))
            .Select(x => new { Period = x.Year * 100 + x.FromMonth, x.IncomeTaxForm, x.VatStatus }).ToList();
        return new KpirContext(categories,
            period => TaxYearSettingRules.EffectiveFor(years.Where(x => x.VatStatus is not null), x => x.Period, period)?.VatStatus,
            period => TaxYearSettingRules.EffectiveFor(years, x => x.Period, period)?.IncomeTaxForm);
    }

    public async Task<KpirProposal> Propose(int documentId, CancellationToken ct)
    {
        var (source, version) = await Source(documentId, ct) ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var row = Convert.ToBase64String(version);
        if (await db.KpirEntries.AnyAsync(x => x.DocumentId == documentId, ct))
            return new(documentId, row, [], ["Dokument jest już w księdze — zmień istniejący wpis albo wycofaj go z księgi."], []);
        if (await db.RevenueEntries.AnyAsync(x => x.DocumentId == documentId, ct)) return new(documentId, row, [], [InRevenueRecords], []);
        var result = KpirEntryCalculator.Propose(source, await Context(ct));
        return new(documentId, row, result.Entries, result.Blocking, result.Info, VatState(source.DeductedVat));
    }

    // Odliczony VAT z ewidencji zakupu jako znacznik: „-” — dokumentu nie ma w ewidencji.
    private static string VatState(decimal? deducted) => deducted?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "-";

    public async Task<KpirDocumentEntries> Read(int documentId, CancellationToken ct)
    {
        var entries = await db.KpirEntries.AsNoTracking().Where(x => x.DocumentId == documentId).OrderBy(x => x.Period).ThenBy(x => x.Id).ToListAsync(ct);
        var positions = await Positions(entries.Select(x => x.Period / 100).Distinct(), ct);
        return new(documentId, [.. entries.Select(x => Item(x, positions.GetValueOrDefault(x.Id).Number))]);
    }

    private async Task<Dictionary<int, KpirPosition>> Positions(IEnumerable<int> years, CancellationToken ct)
    {
        var list = years.ToList();
        if (list.Count == 0) return [];
        // Zakres okresów zamiast dzielenia kolumny: baza korzysta z indeksu po okresie.
        var (first, next) = (list.Min() * 100, (list.Max() + 1) * 100);
        var rows = await db.KpirEntries.AsNoTracking().Where(x => x.Period >= first && x.Period < next)
            .Select(x => new KpirOrderRow(x.Id, x.Period, (DateOnly?)x.EventDate, x.LegacyNumber)).ToListAsync(ct);
        return KpirOrder.Positions(rows.Where(x => list.Contains(x.Period / 100)));
    }

    public static KpirEntryDraft Draft(KpirEntry x) => new(x.Period, x.EventDate, x.EntryKind, x.KsefNumber, x.ProofNumber, x.CounterpartyTaxId,
        x.CounterpartyName, x.CounterpartyAddress, x.Description, x.SalesRevenue, x.OtherRevenue, x.PurchaseGoods, x.IncidentalCosts, x.Salaries,
        x.OtherExpenses, x.FreeAmount, x.FreeText, x.ResearchAmount, x.ResearchDescription, x.Notes, x.CounterpartyCountryCode);

    private static KpirEntryItem Item(KpirEntry x, int lp, string? kind = null) => new(x.Id, x.DocumentId, Draft(x), Convert.ToBase64String(x.RowVersion), lp, kind);

    internal static string Snapshot(KpirEntry x) => JsonSerializer.Serialize(Draft(x), Json);

    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));

    // Wpis przeniesiony ze starego VATowca (zapisuje LegacyLedgerService pod blokadą księgi).
    internal static KpirEntry Imported(int documentId, KpirEntryDraft draft, int number)
    {
        var entry = new KpirEntry { DocumentId = documentId, LegacyNumber = number };
        Apply(entry, draft);
        return entry;
    }

    // Wpis w postaci, w jakiej zostałby zapisany (porównanie z zapisanym — DocumentLedger).
    internal static KpirEntry Unsaved(KpirEntryDraft draft)
    {
        var entry = new KpirEntry();
        Apply(entry, draft);
        return entry;
    }

    private static void Apply(KpirEntry entry, KpirEntryDraft draft)
    {
        static string? T(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        entry.Period = draft.Period;
        entry.EventDate = draft.EventDate!.Value;
        entry.EntryKind = draft.EntryKind!;
        entry.KsefNumber = T(draft.KsefNumber);
        entry.ProofNumber = T(draft.ProofNumber);
        entry.CounterpartyCountryCode = CounterpartyCountries.Normalize(draft.CounterpartyCountryCode);
        entry.CounterpartyTaxId = T(draft.CounterpartyTaxId);
        entry.CounterpartyName = T(draft.CounterpartyName);
        entry.CounterpartyAddress = T(draft.CounterpartyAddress);
        entry.Description = T(draft.Description);
        entry.SalesRevenue = draft.SalesRevenue;
        entry.OtherRevenue = draft.OtherRevenue;
        entry.PurchaseGoods = draft.PurchaseGoods;
        entry.IncidentalCosts = draft.IncidentalCosts;
        entry.Salaries = draft.Salaries;
        entry.OtherExpenses = draft.OtherExpenses;
        entry.FreeAmount = draft.FreeAmount;
        entry.FreeText = T(draft.FreeText);
        entry.ResearchAmount = draft.ResearchAmount;
        entry.ResearchDescription = T(draft.ResearchDescription);
        entry.Notes = T(draft.Notes);
    }

    // ADR-081 §2.2 i ADR-082 §3: zamknięty okres PIT i forma opodatkowania bez księgi wstrzymują zapis.
    private async Task EnsureWritable(IEnumerable<int> periods, CancellationToken ct)
    {
        var list = periods.Distinct().ToList();
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, list, ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        var context = await Context(ct);
        foreach (var period in list)
            if (context.IncomeTaxFormFor(period) is { } form && !IncomeTaxForms.KeepsKpir(form))
                throw Error(409, "kpir_not_applicable",
                    $"W {ClosedPeriodAreas.Month(period)} forma opodatkowania to „{IncomeTaxForms.Label(form)}” — firma nie prowadzi wtedy księgi przychodów i rozchodów.");
    }

    private static void Validate(KpirEntryDraft[]? entries)
    {
        if (entries is not { Length: > 0 and <= 50 })
            throw new VatEntryException(400, "validation_failed", "Podaj od 1 do 50 wpisów księgi.", new() { ["Entries"] = ["Od 1 do 50 wpisów."] });
        var errors = new Dictionary<string, string[]>();
        for (var i = 0; i < entries.Length; i++)
            foreach (var (key, value) in entries[i]?.Validate($"Entries[{i}].") ?? new() { [$"Entries[{i}]"] = ["Brak wpisu."] }) errors[key] = value;
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", "Popraw wpis księgi.", errors);
    }

    // „Do księgi” — zapis zatwierdzonych wpisów dokumentu. Ponowienie tej samej operacji zwraca zapisany wynik; inna treść — 409.
    public async Task<(KpirDocumentEntries Result, bool Replay)> Save(int documentId, KpirSaveRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty)
            throw new VatEntryException(400, "validation_failed", "Brak klucza operacji.", new() { ["OperationId"] = ["Brak klucza operacji."] });
        Validate(request.Entries);
        // Koszt zależy od odliczonego VAT, więc zapis propozycji bez jej stanu VAT nie dałby się sprawdzić. Bez niego przyjmujemy tylko wpis ręczny.
        if (request.VatState is null && request.Entries.Any(x => x.EntryKind != KpirEntryKinds.Manual))
            throw new VatEntryException(400, "validation_failed", "Brak stanu ewidencji VAT, z którego policzono propozycję — przygotuj propozycję ponownie.",
                new() { ["VatState"] = ["Brak stanu ewidencji VAT z propozycji."] });
        var hash = Hash(new { documentId, request.DocumentRowVersion, request.Entries, request.VatState });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await LockWithVat(ct);
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == OperationKind && x.OperationId == request.OperationId, ct);
        if (previous is not null)
            return previous.RequestHash == hash ? (JsonSerializer.Deserialize<KpirDocumentEntries>(previous.ResponseJson, Json)!, true)
                : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
        await EnsureNotStatement(documentId, ct);
        // Koszt zależy od odliczonego VAT, a ewidencja VAT nie zmienia wersji dokumentu — sprawdzamy ją osobno, pod jej blokadą.
        if (request.VatState is { } state && await Source(documentId, ct) is { } now && VatState(now.Source.DeductedVat) != state)
            throw Error(409, "kpir_vat_changed", "Ewidencja VAT tego dokumentu zmieniła się po przygotowaniu propozycji, więc kwota kosztu może być inna — przygotuj propozycję ponownie.");
        var result = await Insert(documentId, request.DocumentRowVersion, request.Entries, actor, ct);
        db.IdempotentOperations.Add(new IdempotentOperation(request.OperationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(result, Json), OperationKind));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return (result, false);
    }

    // Blokady w ustalonej kolejności (ADR-092): ewidencja VAT, potem księga.
    private async Task LockWithVat(CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, VatEntryService.LockResource, ct);
        await CompanyWriteLock.Acquire(db, LockResource, ct);
    }

    // Wspólny zapis wpisu (pod blokadą i w transakcji wywołującego): wersja dokumentu, okres, forma, bez drugiego zwykłego wpisu.
    internal async Task<KpirDocumentEntries> Insert(int documentId, string? documentRowVersion, KpirEntryDraft[] entries, VatEntryActor actor, CancellationToken ct)
    {
        var version = await db.Documents.AsNoTracking().Where(x => x.Id == documentId).Select(x => x.RowVersion).SingleOrDefaultAsync(ct)
            ?? throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        if (Convert.ToBase64String(version) != documentRowVersion)
            throw Error(409, "document_changed", "Dokument zmienił się po przygotowaniu propozycji — przygotuj ją ponownie.");
        if (entries.Any(x => x.EntryKind == KpirEntryKinds.Regular) && await db.KpirEntries.AnyAsync(x => x.DocumentId == documentId, ct))
            throw Error(409, "kpir_document_registered", "Dokument jest już w księdze — zmień istniejący wpis albo wycofaj go z księgi.");
        if (await db.RevenueEntries.AnyAsync(x => x.DocumentId == documentId, ct)) throw Error(409, "kpir_document_in_revenue_records", InRevenueRecords);
        await EnsureWritable(entries.Select(x => x.Period), ct);
        var created = entries.Select(draft => { var entry = new KpirEntry { DocumentId = documentId }; Apply(entry, draft); return entry; }).ToList();
        db.KpirEntries.AddRange(created);
        await db.SaveChangesAsync(ct);
        foreach (var entry in created)
            db.DocumentChanges.Add(new DocumentChange(OperationKind, entry.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, null, Snapshot(entry)));
        await db.SaveChangesAsync(ct);
        return await Read(documentId, ct);
    }

    private async Task<KpirEntry> Locked(int entryId, string? rowVersion, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, LockResource, ct);
        var entry = await db.KpirEntries.SingleOrDefaultAsync(x => x.Id == entryId, ct) ?? throw Error(404, "kpir_entry_not_found", "Nie znaleziono wpisu księgi.");
        if (Convert.ToBase64String(entry.RowVersion) != rowVersion)
            throw Error(409, "kpir_entry_conflict", "Ktoś zmienił wpis księgi. Odśwież księgę i ponów zmianę.");
        return entry;
    }

    // Zmiana miesiąca, daty, opisu, kolumn opisowych i kwot. Rodzaj wpisu i dokument się nie zmieniają.
    public async Task<KpirEntryItem> Update(int entryId, KpirUpdateRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Entry is null) throw new VatEntryException(400, "validation_failed", "Brak wpisu.", new() { ["Entry"] = ["Brak wpisu."] });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entry = await Locked(entryId, request.RowVersion, ct);
        var draft = request.Entry with { EntryKind = entry.EntryKind };
        var errors = draft.Validate("Entry.");
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", "Popraw wpis księgi.", errors);
        await EnsureNotStatement(entry.DocumentId, ct);
        await EnsureWritable([entry.Period, draft.Period], ct);
        var before = Snapshot(entry);
        // Lp. ze starego programu należy do miesiąca — w innym nie ma znaczenia.
        if (entry.Period != draft.Period) entry.LegacyNumber = null;
        Apply(entry, draft);
        var after = Snapshot(entry);
        if (before == after)
        {
            await transaction.RollbackAsync(ct);
            return Item(entry, (await Positions([entry.Period / 100], ct)).GetValueOrDefault(entry.Id).Number);
        }
        db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
        db.DocumentChanges.Add(new DocumentChange(OperationKind, entryId, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, after));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Item(entry, (await Positions([entry.Period / 100], ct)).GetValueOrDefault(entry.Id).Number);
    }

    // ADR-087 §5: zestawienie odpisów amortyzacyjnych zmienia się tylko z ekranu „Środki trwałe” — razem z odpisami.
    private async Task EnsureNotStatement(int documentId, CancellationToken ct)
    {
        if (await db.AssetStatements.AnyAsync(x => x.DocumentId == documentId, ct))
            throw Error(409, "document_in_assets", "To zestawienie odpisów amortyzacyjnych. Zmienia się je na ekranie „Środki trwałe”: wycofaj zestawienie i zatwierdź je ponownie.");
    }

    // Wpisy dokumentu wycofywanego razem z zestawieniem odpisów (pod blokadą i w transakcji wywołującego, okres już sprawdzony).
    internal async Task WithdrawDocument(int documentId, VatEntryActor actor, CancellationToken ct)
    {
        foreach (var entry in await db.KpirEntries.AsTracking().Where(x => x.DocumentId == documentId).ToListAsync(ct))
        {
            db.DocumentChanges.Add(new DocumentChange(OperationKind, entry.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, Snapshot(entry), null));
            db.KpirEntries.Remove(entry);
        }
        await db.SaveChangesAsync(ct);
    }

    // ADR-092: przeliczenie jedynego wpisu dokumentu po jego zmianie (pod blokadą i w transakcji wywołującego); uwagi zostają.
    internal async Task Overwrite(int documentId, KpirEntryDraft draft, VatEntryActor actor, CancellationToken ct)
    {
        await EnsureNotStatement(documentId, ct);
        var entry = await db.KpirEntries.AsTracking().SingleAsync(x => x.DocumentId == documentId, ct);
        await EnsureWritable([entry.Period, draft.Period], ct);
        var before = Snapshot(entry);
        Apply(entry, draft with { Notes = entry.Notes });
        db.Entry(entry).Property(x => x.UpdatedAtUtc).IsModified = true;
        db.DocumentChanges.Add(new DocumentChange(OperationKind, entry.Id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, Snapshot(entry)));
        await db.SaveChangesAsync(ct);
    }

    // „Wycofaj z księgi” — usuwa wpis, dokument zostaje; historia w audycie.
    public async Task<KpirDocumentEntries> Withdraw(int entryId, string? rowVersion, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var entry = await Locked(entryId, rowVersion, ct);
        await EnsureNotStatement(entry.DocumentId, ct);
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [entry.Period], ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        db.DocumentChanges.Add(new DocumentChange(OperationKind, entryId, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, Snapshot(entry), null));
        db.KpirEntries.Remove(entry);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return await Read(entry.DocumentId, ct);
    }

    // Księga miesiąca albo zakresu miesięcy (§5): wpisy z Lp. roku, sumy zakresu i od początku roku ostatniego miesiąca.
    public async Task<KpirMonthResponse> Month(int from, int? to, CancellationToken ct)
    {
        var last = Range(from, to);
        var january = last / 100 * 100 + 1;
        // ADR-109: zakres i rok do ostatniego miesiąca zachodzą na siebie — wpisy czytamy raz.
        var first = Math.Min(from, january);
        var entries = await db.KpirEntries.AsNoTracking().Where(x => x.Period >= first && x.Period <= last).ToListAsync(ct);
        var range = entries.Where(x => x.Period >= from).ToList();
        var yearToDate = entries.Where(x => x.Period >= january);
        var positions = await Positions(Enumerable.Range(from / 100, last / 100 - from / 100 + 1), ct);
        var kinds = await (from d in db.Documents.AsNoTracking()
                           join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
                           where db.KpirEntries.Any(e => e.DocumentId == d.Id && e.Period >= @from && e.Period <= last)
                           select new { d.Id, k.Symbol }).ToDictionaryAsync(x => x.Id, x => x.Symbol, ct);
        var context = await Context(ct);
        var months = Enumerable.Range(0, TablePeriods.Months(from, last)).Select(x => TablePeriods.Shift(from, x)).ToList();
        var missing = months.Where(x => context.IncomeTaxFormFor(x) is null).ToList();
        var other = months.Where(x => context.IncomeTaxFormFor(x) is { } f && !IncomeTaxForms.KeepsKpir(f)).ToList();
        var notices = new List<string>();
        if (missing.Count > 0) notices.Add($"Nie ustalono formy opodatkowania na: {Months(missing)} (Ustawienia firmy → Podatki).");
        if (other.Count > 0) notices.Add($"Firma nie prowadzi księgi (inna forma opodatkowania) w: {Months(other)}.");
        return new(from, [.. range.OrderBy(x => x.Period / 100).ThenBy(x => positions.GetValueOrDefault(x.Id).Order)
                .Select(x => Item(x, positions.GetValueOrDefault(x.Id).Number, kinds.GetValueOrDefault(x.DocumentId)))],
            KpirTotals.Of(range.Select(Draft)), KpirTotals.Of(yearToDate.Select(Draft)), context.IncomeTaxFormFor(last),
            notices.Count == 0 ? null : string.Join(" ", notices), last);
    }

    internal static string Months(List<int> months) =>
        string.Join(", ", months.Take(6).Select(ClosedPeriodAreas.Month)) + (months.Count > 6 ? $" i {months.Count - 6} innych" : "");

    // Zakres miesięcy RRRRMM (do — puste: jeden miesiąc), najwyżej TablePeriods.MaxMonths.
    internal static int Range(int from, int? to)
    {
        var last = to ?? from;
        if (!ClosedPeriodAreas.IsPeriod(from) || !ClosedPeriodAreas.IsPeriod(last) || last < from || TablePeriods.Months(from, last) > TablePeriods.MaxMonths)
            throw new VatEntryException(400, "validation_failed", "Miesiąc księgi RRRRMM (zakres najwyżej 120 miesięcy).",
                new() { ["Period"] = ["Miesiąc księgi RRRRMM."] });
        return last;
    }

    // „Dokumenty do ujęcia” (§5): dokumenty miesiąca (zakresu miesięcy) bez wpisu w księdze — z pozycjami z kolumną księgi albo bez kategorii
    // (te trzeba przypisać); dokumenty, których wszystkie pozycje mają kategorię bez kolumny księgi (np. NKUP), pomijamy.
    public async Task<KpirPendingDocument[]> Pending(int from, int? to, CancellationToken ct)
    {
        var rows = await (from x in await Waiting(@from, to, ct)
                          let d = x.Document
                          let k = x.Kind
                          orderby x.Date, d.Id
                          select new
                          {
                              d.Id,
                              k.Symbol,
                              d.Number,
                              d.IssueDate,
                              x.Date,
                              k.Direction,
                              d.AuthorContractorId,
                              d.RowVersion,
                              Net = db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.NetAmount),
                              Vat = db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.VatAmount),
                              Counterparty = (from p in db.DocumentParties
                                              join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                              where p.DocumentId == d.Id && r.Code == (k.Direction == DocumentDirection.Purchase ? "Seller" : "Buyer")
                                              orderby p.Id
                                              select (int?)p.ContractorId).FirstOrDefault()
                          }).Take(2000).ToListAsync(ct);
        var parties = rows.Where(x => x.Counterparty is not null && x.Direction != DocumentDirection.Internal).ToList();
        var views = await DocumentStore.PartyViews(db, parties.Select(x => (x.Counterparty!.Value, x.IssueDate)), ct);
        var names = parties.ToDictionary(x => x.Id, x => views.GetValueOrDefault((x.Counterparty!.Value, x.IssueDate))?.Name);
        return [.. rows.Select(x => new KpirPendingDocument(x.Id, x.Symbol, x.Number, x.IssueDate, x.Date, x.Direction, names.GetValueOrDefault(x.Id),
            x.Net, x.Net is null && x.Vat is null ? null : (x.Net ?? 0) + (x.Vat ?? 0), Convert.ToBase64String(x.RowVersion)))];
    }

    private async Task<IQueryable<PendingDocument>> Waiting(int from, int? to, CancellationToken ct)
    {
        var start = TablePeriods.First(from);
        var end = TablePeriods.Next(Range(from, to));
        var bookCategories = await db.AccountingCategories.AsNoTracking().Where(x => x.KpirField != null).Select(x => x.Id).ToListAsync(ct);
        return from d in db.Documents.AsNoTracking()
               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
               let date = k.Direction == DocumentDirection.Purchase ? (d.ReceivedDate ?? d.IssueDate)
                   : k.Direction == DocumentDirection.Sale ? (d.SaleDate != null && (d.IssueDate == null || d.SaleDate < d.IssueDate) ? d.SaleDate : d.IssueDate)
                   : d.IssueDate
               where date >= start && date < end
                   && !db.KpirEntries.Any(e => e.DocumentId == d.Id) && !db.RevenueEntries.Any(e => e.DocumentId == d.Id)
                   && (!db.DocumentLines.Any(l => l.DocumentId == d.Id)
                       || db.DocumentLines.Any(l => l.DocumentId == d.Id && (l.AccountingCategoryId == null || bookCategories.Contains(l.AccountingCategoryId.Value))))
               select new PendingDocument { Document = d, Kind = k, Date = date };
    }

    // ADR-092 §3.4: liczba dokumentów do ujęcia w każdym miesiącu zakresu (zakładki miesięcy) — całość, bez ograniczenia listy.
    public async Task<DocumentMonthCount[]> PendingMonths(int from, int? to, CancellationToken ct) => PendingMonth.Counts(
        await (await Waiting(from, to, ct)).GroupBy(x => x.Date!.Value.Year * 100 + x.Date!.Value.Month).Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct));

    // Wpis zbiorczy (§5): każdy dokument osobno — propozycja i zapis bez uwag wstrzymujących; reszta pominięta z powodem.
    // Dokument już w księdze jest pomijany, więc ponowienie nie tworzy drugiego wpisu.
    public async Task<KpirBatchResponse> Batch(KpirBatchRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.DocumentIds is not { Length: > 0 } ids || ids.Length > BatchLimit)
            throw new VatEntryException(400, "validation_failed", $"Wybierz od 1 do {BatchLimit} dokumentów.", new() { ["DocumentIds"] = [$"Od 1 do {BatchLimit} dokumentów."] });
        var saved = 0;
        var skipped = new List<KpirBatchSkipped>();
        foreach (var id in ids.Distinct())
        {
            var number = await db.Documents.AsNoTracking().Where(x => x.Id == id).Select(x => x.Number).FirstOrDefaultAsync(ct);
            if (PendingDocumentSeen.Of(request.Seen, id) is not { } before)
            {
                skipped.Add(new(id, number, PendingDocumentSeen.MissingText));
                continue;
            }
            try
            {
                // Propozycja powstaje pod blokadami: między wyliczeniem a zapisem nie zmieni się ani dokument, ani odliczenie VAT.
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                await LockWithVat(ct);
                var proposal = await Propose(id, ct);
                if (before.RowVersion != proposal.DocumentRowVersion)
                {
                    skipped.Add(new(id, number, PendingDocumentSeen.ChangedText));
                    continue;
                }
                if (proposal.Blocking.Length > 0 || proposal.Entries.Length == 0)
                {
                    skipped.Add(new(id, number, proposal.Blocking.FirstOrDefault() ?? "Brak kwot do księgi."));
                    continue;
                }
                await Insert(id, proposal.DocumentRowVersion, proposal.Entries, actor, ct);
                await transaction.CommitAsync(ct);
                saved++;
            }
            catch (VatEntryException error)
            {
                db.ChangeTracker.Clear();
                skipped.Add(new(id, number, error.Message));
            }
        }
        return new(saved, [.. skipped]);
    }
}

// Dokument bez wpisu w księdze albo ewidencji przychodów, z datą, według której trafia do miesiąca listy „do ujęcia”.
internal sealed class PendingDocument
{
    public Document Document { get; init; } = null!;
    public DocumentKind Kind { get; init; } = null!;
    public bool Correction { get; init; }
    public DateOnly? Date { get; init; }
}

internal static class PendingMonth
{
    public static DocumentMonthCount[] Counts(IEnumerable<KeyValuePair<int, int>> months) => [.. months.OrderBy(x => x.Key).Select(x => new DocumentMonthCount(x.Key == 0 ? null : x.Key, x.Value, x.Value))];
}
