using System.Globalization;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

using static Vatowiec.Core.Infrastructure.Persistence.TaxItemStore;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-087 §3, §6: karty środków i zdarzenia. Każdy zapis pod blokadą „Kpir” (odpisy trafiają do księgi), z wersją karty i audytem;
// tworzenie i zdarzenia są idempotentne. Odpisy miesiąca — AssetService.Statements.cs. Planu się nie zapisuje.
public sealed partial class AssetService(CompanyDbContext db, TimeProvider clock, TaxRuleBook book)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string CardKind = "Asset", EventKind = "AssetEvent", StatementKind = "AssetStatement";
    private readonly KpirEntryService _kpir = new(db, clock);
    private int Today => TablePeriods.Of(PolishTime.Today(clock));

    private sealed record Loaded(Asset Card, AssetData Data, AssetEventItem[] Events, AssetWriteOffItem[] WriteOffs)
    {
        public AssetEventDraft[] Active { get; } = AssetCard.Active(Events);
        public DepreciationBooked[] Booked { get; } = [.. WriteOffs.Select(x => new DepreciationBooked(x.Period, x.Kind, x.Amount, x.Cost))];
        public bool Locked => WriteOffs.Any(x => x.StatementId is not null);
        public int LastBooked => WriteOffs.Where(x => x.StatementId is not null).Select(x => x.Period).DefaultIfEmpty(0).Max();
    }

    // --- Odczyt ---

    private async Task<List<Loaded>> LoadAll(CancellationToken ct, int? id = null, bool tracked = false)
    {
        var query = tracked ? db.Assets.AsTracking() : db.Assets.AsNoTracking();
        var cards = await query.Where(x => id == null || x.Id == id).OrderBy(x => x.Id).AsSplitQuery().ToListAsync(ct);
        var events = await db.AssetEvents.AsNoTracking().Where(x => id == null || x.AssetId == id).OrderBy(x => x.Id).ToListAsync(ct);
        var reversed = events.Where(x => x.ReversesEventId is not null).ToDictionary(x => x.ReversesEventId!.Value, x => x.Id);
        var writeOffs = await (from w in db.AssetWriteOffs.AsNoTracking()
                               join s in db.AssetStatements.AsNoTracking() on w.StatementId equals (int?)s.Id into statements
                               from s in statements.DefaultIfEmpty()
                               where id == null || w.AssetId == id
                               orderby w.Period, w.Id
                               select new { w.AssetId, Item = new AssetWriteOffItem(w.Id, w.Period, w.Kind, w.Amount, w.Cost, w.StatementId, s == null ? null : s.Number, s == null ? null : s.DocumentId) }).ToListAsync(ct);
        var eventsOf = events.ToLookup(x => x.AssetId, x => new AssetEventItem(x.Id,
            new(x.Kind, x.Date, x.FromPeriod, x.ToPeriod, x.Amount, x.ResidualExcluded, x.DocumentId, x.DocumentNumber, x.Notes), x.ReversesEventId,
            reversed.TryGetValue(x.Id, out var by) ? by : null, x.ActorName, x.CreatedAtUtc));
        var writeOffsOf = writeOffs.ToLookup(x => x.AssetId, x => x.Item);
        return [.. cards.Select(x => new Loaded(x, Data(x, [.. writeOffsOf[x.Id]]), [.. eventsOf[x.Id]], [.. writeOffsOf[x.Id]]))];
    }

    private static AssetData Data(Asset x, AssetWriteOffItem[] writeOffs) => new(x.InventoryNumber, x.Name, x.Status, x.ClassSymbol, x.IntangibleKind, x.AcquiredOn, x.AcceptedOn,
        x.EnteredOn, x.AcquisitionKind, x.DocumentId, x.DocumentNumber, x.KsefNumber, x.AcceptanceNumber, x.Place, x.Person, x.OwnershipShare, x.CarKind, x.CarLimit, x.Subsidy,
        x.DeductedVat, x.IsNew, x.IsUsed, x.Reclassified, x.CostInLedgerAccepted, x.Notes,
        [.. x.ValueItems.OrderBy(i => i.Ordinal).Select(i => new AssetValueItem(i.Name, i.Amount, i.DocumentId, i.DocumentNumber))],
        [.. x.Methods.OrderBy(m => m.FromPeriod).Select(m => new AssetTerms(m.FromPeriod, m.Method, m.Rate, m.Factor, m.Months, m.Frequency, m.OneOffLimit, m.OneOffAmount,
            m.OneOffPeriod, m.RestMethod, m.BusinessShare, m.SeasonFrom, m.SeasonTo, m.SeasonFullRate, m.Notes))],
        [.. writeOffs.Where(w => w.Kind == AssetWriteOffKinds.Opening).Select(w => new AssetOpening(w.Period, w.Amount, w.Cost))]);

    // Odpisy jednorazowe pozostałych kart: limit jest wspólny dla firmy i roku (art. 22k ust. 13 i 19).
    private static AssetContext Context(TaxRuleBook book, Func<int, string?> form, IEnumerable<Loaded> all, int? except) => new(book, form, (kind, year) => all
        .Where(x => x.Card.Id != except && x.Data.IsDepreciated && x.Data.Terms is [{ Method: DepreciationMethods.OneOff } t, ..] && t.OneOffLimit == kind
            && (t.OneOffPeriod ?? x.Data.EntryPeriod) / 100 == year)
        .Sum(x => x.Data.Terms![0].OneOffAmount ?? x.Data.InitialValue));

    private async Task<Func<int, string?>> Forms(CancellationToken ct) => (await _kpir.Context(ct)).IncomeTaxFormFor;

    private static VatEntryException Missing() => Error(404, "asset_not_found", "Nie ma już takiej karty. Odśwież listę środków.");

    public async Task<AssetListItem[]> List(CancellationToken ct)
    {
        var all = await LoadAll(ct);
        var form = await Forms(ct);
        return [.. all.Select(x => Item(x, Context(book, form, all, x.Card.Id)))];
    }

    private AssetListItem Item(Loaded x, AssetContext context)
    {
        var (card, data) = (x.Card, x.Data);
        var plan = AssetCard.Plan(data, x.Active, x.Booked, context);
        var end = AssetCard.End(x.Active);
        var next = plan.Rows.FirstOrDefault(r => !r.Booked);
        var current = AssetCard.TermsAt(data, Today);
        var problem = plan.Blocking.FirstOrDefault() ?? (next?.Period < Today ? $"Niezatwierdzone odpisy od {ClosedPeriodAreas.Month(next.Period)}."
            : plan.Difference != 0 || plan.CostDifference != 0 ? $"Zatwierdzone odpisy różnią się od planu o {AssetCard.Zl(plan.Difference != 0 ? plan.Difference : plan.CostDifference)}." : null);
        return new(card.Id, card.InventoryNumber, card.Name, card.Status, card.ClassSymbol, card.AcquiredOn, card.AcceptedOn, card.EnteredOn, current?.Method, current?.YearlyRate,
            data.InitialValue, AssetCard.Value(data, x.Active, Today), x.WriteOffs.Sum(w => w.Amount), x.WriteOffs.Sum(w => w.Cost), plan.Monthly, next?.Period, plan.LastPeriod,
            AssetCard.State(x.Active, plan), card.Place, card.Person, card.DocumentNumber, card.DocumentId, end?.Kind, end?.Date, problem, card.Notes, Version(card.RowVersion));
    }

    // Wszystkie karty z planem — dla wydruków ewidencji (bez uwag do karty).
    public async Task<AssetDetails[]> ReadAll(CancellationToken ct)
    {
        var all = await LoadAll(ct);
        var form = await Forms(ct);
        return [.. all.Select(x => AssetCard.Plan(x.Data, x.Active, x.Booked, Context(book, form, all, x.Card.Id)) is var plan
            ? new AssetDetails(x.Card.Id, x.Data, plan, [], [], x.Events, x.WriteOffs, x.Locked, AssetCard.State(x.Active, plan), Version(x.Card.RowVersion)) : null!)];
    }

    public async Task<AssetDetails> Read(int id, CancellationToken ct)
    {
        var all = await LoadAll(ct);
        var x = all.SingleOrDefault(a => a.Card.Id == id) ?? throw Missing();
        var context = Context(book, await Forms(ct), all, id);
        var plan = AssetCard.Plan(x.Data, x.Active, x.Booked, context);
        var (warnings, info) = AssetCard.Check(x.Data, x.Active, context);
        if (await CostInLedger(x.Data, ct) is { } cost) info = [cost, .. info];
        if (plan.Difference != 0 || plan.CostDifference != 0)
            info = [$"Zatwierdzone odpisy różnią się od planu: odpis o {AssetCard.Zl(plan.Difference)}, koszt o {AssetCard.Zl(plan.CostDifference)}. Zapisz korektę albo wycofaj zestawienia i zatwierdź je ponownie.", .. info];
        return new(id, x.Data, plan, warnings, [.. info, .. plan.Info], x.Events, x.WriteOffs, x.Locked, AssetCard.State(x.Active, plan), Version(x.Card.RowVersion));
    }

    // Zakup ujęty już w kosztach księgi (§5): odpisy czekają, dopóki użytkownik tego nie rozstrzygnie.
    private async Task<string?> CostInLedger(AssetData data, CancellationToken ct)
    {
        if (!data.IsDepreciated || data.CostInLedgerAccepted) return null;
        var documents = (data.Items ?? []).Select(x => x.DocumentId).Append(data.DocumentId).OfType<int>().Distinct().ToArray();
        if (documents.Length == 0) return null;
        var entries = await db.KpirEntries.AsNoTracking().Where(x => documents.Contains(x.DocumentId)).ToListAsync(ct);
        var costs = entries.Select(KpirEntryService.Draft).Where(x => IncomeTaxRules.CostFields.Any(f => x.Amount(f) is > 0)).ToArray();
        return costs.Length == 0 ? null : $"Zakup jest już w kosztach księgi ({string.Join(", ", costs.Select(x => x.ProofNumber).Distinct())}). Wycofaj ten wpis albo zaznacz na karcie, że dotyczy innych pozycji faktury — " +
            "inaczej ten sam wydatek byłby kosztem dwa razy.";
    }

    public async Task<AssetPreview> Preview(AssetPreviewRequest? request, CancellationToken ct)
    {
        if (request?.Data is not { } data) throw new VatEntryException(400, "validation_failed", "Brak danych karty.", new() { ["Data"] = ["Brak danych karty."] });
        var errors = data.Validate();
        var entry = data.EntryPeriod ?? Today;
        var rates = FixedAssetClasses.Rates(book.For(AssetRules.Form, entry), data.Symbol);
        // Zakresy i słowniki muszą się zgadzać, zanim zacznie się liczenie; brak numeru albo nazwy w niczym nie przeszkadza.
        if (errors.Keys.Any(x => x is not ("InventoryNumber" or "Name"))) return new(new([], [], []), [], [], rates, 0, errors);
        var all = await LoadAll(ct);
        var current = request.Id is { } id ? all.SingleOrDefault(x => x.Card.Id == id) : null;
        var context = Context(book, await Forms(ct), all, request.Id);
        var booked = current is null ? Opening(data) : [.. current.Booked.Where(x => x.Kind != AssetWriteOffKinds.Opening), .. Opening(data)];
        var (warnings, info) = AssetCard.Check(data, current?.Active ?? [], context);
        var plan = AssetCard.Plan(data, current?.Active ?? [], booked, context);
        if (await CostInLedger(data, ct) is { } cost) info = [cost, .. info];
        return new(plan, warnings, [.. info, .. plan.Info], rates, data.InitialValue, errors);
    }

    private static DepreciationBooked[] Opening(AssetData data) => [.. (data.Openings ?? []).Select(x => new DepreciationBooked(x.Period, AssetWriteOffKinds.Opening, x.Amount, x.Cost))];

    // Nowa karta: kolejny numer, a z pozycji dokumentu zakupu — nazwa, data nabycia, numery i wartość (cena i VAT nieodliczony).
    public async Task<AssetDraft> New(int? documentId, int? lineId, CancellationToken ct)
    {
        var numbers = (await db.Assets.AsNoTracking().Select(x => x.InventoryNumber).ToListAsync(ct)).Where(x => x.Length <= 9 && x.All(char.IsAsciiDigit)).ToList();
        var last = numbers.MaxBy(x => int.Parse(x, CultureInfo.InvariantCulture));
        var number = last is null ? "1" : (int.Parse(last, CultureInfo.InvariantCulture) + 1).ToString("D" + last.Length, CultureInfo.InvariantCulture);
        if (documentId is null) return new(new(number, null), []);

        if (await _kpir.Source(documentId.Value, ct) is not { Source: var source }) throw Error(404, "document_not_found", "Nie znaleziono dokumentu.");
        var line = lineId is null ? null : await db.DocumentLines.AsNoTracking().SingleOrDefaultAsync(x => x.Id == lineId && x.DocumentId == documentId, ct)
            ?? throw Error(409, "document_changed", "Pozycja dokumentu zmieniła się. Odśwież dokument i ponów.");
        var info = new List<string>();
        if (source.Direction != DocumentDirection.Purchase) info.Add("To nie jest dokument zakupu — sprawdź dane karty.");
        if (await db.Assets.AsNoTracking().Where(x => x.DocumentId == documentId).Select(x => x.InventoryNumber).ToListAsync(ct) is { Count: > 0 } same)
            info.Add($"Z tego dokumentu jest już karta: {string.Join(", ", same)}.");
        info.Add("Podaj datę przyjęcia do używania i wprowadzenia do ewidencji — faktura ich nie zawiera.");
        var acquired = source.SaleDate ?? source.IssueDate;
        var items = new List<AssetValueItem>();
        decimal? deducted = null;
        if (source.CurrencyCode is not (null or "PLN")) info.Add($"Faktura w walucie {source.CurrencyCode} — wartość początkową wpisz w złotych.");
        else if (line?.NetAmount is { } net)
        {
            items.Add(new(line.Name?.Trim() is { Length: > 0 } name ? name[..Math.Min(name.Length, 256)] : "Cena zakupu", net, source.DocumentId, source.Number));
            var vat = line.VatAmount ?? 0;
            var nonDeducted = 0m;
            var total = source.Lines.Where(x => !x.IsBeforeCorrection).Sum(x => x.Vat ?? 0);
            if ((await _kpir.Context(ct)).VatStatusFor(acquired is { } day ? TablePeriods.Of(day) : Today) == VatStatuses.Exempt) nonDeducted = vat;
            else if (source.DeductedVat is { } allowed && total > 0) nonDeducted = decimal.Round(vat * Math.Clamp(1 - allowed / total, 0, 1), 2, MidpointRounding.AwayFromZero);
            else if (vat != 0) info.Add("Faktury nie ma jeszcze w rejestrze VAT — jeśli VAT nie podlega odliczeniu w całości, dolicz tę część do wartości początkowej.");
            if (nonDeducted != 0) items.Add(new("VAT nieodliczony", nonDeducted, source.DocumentId, source.Number));
            deducted = vat - nonDeducted;
        }
        else info.Add("Pozycja nie ma kwoty netto — wpisz wartość początkową.");
        if (items.Sum(x => x.Amount) is > 0 and var value && book.For(AssetRules.Form, acquired is { } a ? TablePeriods.Of(a) : Today)?.Constant(AssetRules.LowValue) is { } low && value <= low)
            info.Add($"Wartość do {AssetCard.Zl(low)} — można ją zaliczyć od razu do kosztów (karta jako wyposażenie) albo wpisać do ewidencji środków trwałych (art. 22d ust. 1).");
        return new(new(number, line?.Name?.Trim() is { Length: > 0 } text ? text[..Math.Min(text.Length, 256)] : null, AcquiredOn: acquired, AcquisitionKind: AssetAcquisitions.Invoice,
            DocumentId: source.DocumentId, DocumentNumber: source.Number, KsefNumber: source.KsefNumber, DeductedVat: deducted, Items: [.. items]), [.. info]);
    }

    // --- Zapis karty ---

    private async Task<T?> Previous<T>(string kind, Guid operationId, string hash, VatEntryActor actor, CancellationToken ct) where T : class
    {
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == kind && x.OperationId == operationId, ct);
        if (previous is null) return null;
        return previous.RequestHash == hash ? JsonSerializer.Deserialize<T>(previous.ResponseJson, Json)!
            : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
    }

    private void Remember(string kind, Guid operationId, string hash, object result, VatEntryActor actor) =>
        db.IdempotentOperations.Add(new IdempotentOperation(operationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(result, Json), kind));

    private void Audit(string kind, int id, object? before, object? after, VatEntryActor actor) => db.DocumentChanges.Add(new DocumentChange(kind, id, actor.Id, actor.Issuer, actor.Name,
        clock.GetUtcNow(), actor.CorrelationId, before is null ? null : JsonSerializer.Serialize(before, Json), after is null ? null : JsonSerializer.Serialize(after, Json)));

    private static Guid Operation(Guid? id) => id is { } x && x != Guid.Empty ? x
        : throw new VatEntryException(400, "validation_failed", "Brak klucza operacji.", new() { ["OperationId"] = ["Brak klucza operacji."] });

    private sealed record Saved(int Id);

    public async Task<AssetDetails> Save(int? id, AssetWriteRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Data is not { } data) throw new VatEntryException(400, "validation_failed", "Brak danych karty.", new() { ["Data"] = ["Brak danych karty."] });
        var errors = data.Validate("Data.");
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", "Popraw dane karty.", errors);
        var operation = id is null ? Operation(request.OperationId) : Guid.Empty;
        var hash = Hash(new { id, data });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (id is null && await Previous<Saved>(CardKind, operation, hash, actor, ct) is { } done)
        {
            await transaction.RollbackAsync(ct);
            return await Read(done.Id, ct);
        }
        var all = await LoadAll(ct);
        var current = id is null ? null : all.SingleOrDefault(x => x.Card.Id == id) ?? throw Missing();
        if (current is not null && Version(current.Card.RowVersion) != request.RowVersion)
            throw Error(409, "asset_conflict", "Ktoś zmienił tę kartę. Odśwież ją i ponów zmianę.");
        if (all.Any(x => x.Card.Id != id && string.Equals(x.Card.InventoryNumber, data.InventoryNumber!.Trim(), StringComparison.CurrentCultureIgnoreCase))) throw NumberTaken(data.InventoryNumber!);
        if (current is not null) CheckLocked(current, data);
        var active = current?.Active ?? [];
        if (active.FirstOrDefault(x => x.Date < data.EnteredOn || x.Effective < data.EntryPeriod) is { } early)
            throw Error(409, "asset_event_before_entry", $"Wprowadzenie do ewidencji jest późniejsze niż zdarzenie „{AssetEventKinds.Label(early.Kind)}” z {early.Date:dd.MM.yyyy}.");
        if (!data.IsDepreciated && active.Any(x => !AssetEventKinds.IsEnd(x.Kind))) throw Error(409, "asset_status_events", "Karta ma zdarzenia amortyzacji (ulepszenie, wstrzymanie). Najpierw je cofnij, potem zmień status na wyposażenie.");
        await EnsureDocuments((data.Items ?? []).Select(x => x.DocumentId).Append(data.DocumentId), ct);
        var accepted = await Confirm(current?.Data, current?.Active, data, active, all, id, request.AcceptWarnings, ct);

        var card = current is null ? new Asset() : await db.Assets.AsTracking().SingleAsync(x => x.Id == id, ct);
        if (current is null) db.Assets.Add(card);
        else db.Entry(card).Property(x => x.UpdatedAtUtc).IsModified = true;
        Apply(card, data);
        await db.SaveChangesAsync(ct);
        await SaveOpenings(card.Id, current?.Data.Openings ?? [], data.Openings ?? [], ct);
        Audit(CardKind, card.Id, current?.Data, new { data, AcceptedWarnings = accepted }, actor);
        if (id is null) Remember(CardKind, operation, hash, new Saved(card.Id), actor);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await Read(card.Id, ct);
    }

    private static VatEntryException NumberTaken(string number) => new(409, "asset_number_exists", $"Numer inwentarzowy {number.Trim()} ma już inna karta.", new() { ["Data.InventoryNumber"] = ["Numer jest zajęty."] });

    private async Task EnsureDocuments(IEnumerable<int?> ids, CancellationToken ct)
    {
        var wanted = ids.OfType<int>().Distinct().ToArray();
        if (wanted.Length > 0 && await db.Documents.AsNoTracking().CountAsync(x => wanted.Contains(x.Id), ct) != wanted.Length)
            throw Error(409, "document_not_found", "Dokument wskazany na karcie został usunięty. Wybierz inny albo zostaw sam numer.");
    }

    // Uwagi, których karta dotąd nie miała, wymagają świadomego potwierdzenia; zwraca przyjęte teraz uwagi do historii zmian.
    private async Task<string[]> Confirm(AssetData? before, AssetEventDraft[]? eventsBefore, AssetData after, AssetEventDraft[] eventsAfter, List<Loaded> all, int? id, bool accept, CancellationToken ct)
    {
        var context = Context(book, await Forms(ct), all, id);
        var known = before is null ? [] : AssetCard.Check(before, eventsBefore ?? [], context).Warnings;
        var added = AssetCard.Check(after, eventsAfter, context).Warnings.Except(known).ToArray();
        return added.Length == 0 || accept ? added : throw new VatEntryException(409, "asset_warnings", "Sprawdź uwagi i potwierdź zapis.", new() { ["Warnings"] = added });
    }

    // Po pierwszym zatwierdzonym odpisie: wartość, daty i dotychczasowe zasady zmienia zdarzenie albo nowe zasady od późniejszego miesiąca.
    private static void CheckLocked(Loaded current, AssetData data)
    {
        if (!current.Locked) return;
        var old = current.Data;
        static string Text(object? x) => JsonSerializer.Serialize(x, Json);
        static object Amounts(AssetData x) => new { Items = (x.Items ?? []).Select(i => Amount(i.Amount)), Share = x.OwnershipShare.ToString("0.0000", CultureInfo.InvariantCulture) };
        object Terms(AssetData x) => (x.Terms ?? []).Where(t => t.FromPeriod <= current.LastBooked).Select(t => new
        {
            t.FromPeriod,
            t.Method,
            Rate = Amount4(t.Rate),
            Factor = Amount4(t.Factor),
            t.Months,
            t.Frequency,
            t.OneOffLimit,
            One = Amount(t.OneOffAmount),
            t.OneOffPeriod,
            t.RestMethod,
            Business = Amount4(t.BusinessShare),
            t.SeasonFrom,
            t.SeasonTo,
            t.SeasonFullRate
        });
        static string? Amount4(decimal? x) => x?.ToString("0.0000", CultureInfo.InvariantCulture);
        var changed = old.Status != data.Status ? "status" : old.EnteredOn != data.EnteredOn ? "datę wprowadzenia do ewidencji" : Text(Amounts(old)) != Text(Amounts(data)) ? "wartość początkową"
            : Text((old.Openings ?? []).OrderBy(x => x.Period).Select(x => new { x.Period, A = Amount(x.Amount), C = Amount(x.Cost) })) != Text((data.Openings ?? []).OrderBy(x => x.Period).Select(x => new { x.Period, A = Amount(x.Amount), C = Amount(x.Cost) })) ? "dotychczasowe odpisy"
            : Text(Terms(old)) != Text(Terms(data)) ? $"zasady obowiązujące do {ClosedPeriodAreas.Month(current.LastBooked)}" : null;
        if (changed is not null)
            throw Error(409, "asset_locked", $"Karta ma zatwierdzone odpisy do {ClosedPeriodAreas.Month(current.LastBooked)}, więc nie można tu zmienić: {changed}. Wartość zmienia zdarzenie (ulepszenie, korekta wartości), " +
                "a stawkę — nowe zasady od późniejszego miesiąca. Pomyłkę w otwartych miesiącach poprawisz też po wycofaniu zestawień.");
    }

    private static void Apply(Asset x, AssetData d)
    {
        x.InventoryNumber = d.InventoryNumber!.Trim(); x.Name = d.Name!.Trim(); x.Status = d.Status; x.ClassSymbol = Text(d.Symbol);
        x.IntangibleKind = d.Status == AssetStatuses.Intangible ? d.IntangibleKind : null;
        x.AcquiredOn = d.AcquiredOn; x.AcceptedOn = d.AcceptedOn; x.EnteredOn = d.EnteredOn; x.AcquisitionKind = d.AcquisitionKind;
        x.DocumentId = d.DocumentId; x.DocumentNumber = Text(d.DocumentNumber); x.KsefNumber = Text(d.KsefNumber); x.AcceptanceNumber = Text(d.AcceptanceNumber);
        x.Place = Text(d.Place); x.Person = Text(d.Person); x.OwnershipShare = d.OwnershipShare; x.CarKind = d.CarKind; x.CarLimit = d.CarLimit; x.Subsidy = d.Subsidy;
        x.DeductedVat = d.DeductedVat; x.IsNew = d.IsNew; x.IsUsed = d.IsUsed; x.Reclassified = d.Reclassified; x.CostInLedgerAccepted = d.CostInLedgerAccepted; x.Notes = Text(d.Notes);
        // Składniki i zasady zastępujemy w miejscu: wiersz o tym samym kluczu jest zmieniany, pozostałe dodawane i usuwane.
        var items = (d.Items ?? []).Select((i, n) => (i, Ordinal: n + 1)).ToArray();
        x.ValueItems.RemoveAll(p => items.All(i => i.Ordinal != p.Ordinal));
        foreach (var (item, ordinal) in items)
        {
            if (x.ValueItems.SingleOrDefault(p => p.Ordinal == ordinal) is not { } part) x.ValueItems.Add(part = new() { Ordinal = ordinal });
            part.Name = item.Name.Trim(); part.Amount = item.Amount; part.DocumentId = item.DocumentId; part.DocumentNumber = Text(item.DocumentNumber);
        }
        var terms = d.Terms ?? [];
        x.Methods.RemoveAll(m => terms.All(t => t.FromPeriod != m.FromPeriod));
        foreach (var t in terms)
        {
            if (x.Methods.SingleOrDefault(m => m.FromPeriod == t.FromPeriod) is not { } method) x.Methods.Add(method = new() { FromPeriod = t.FromPeriod });
            method.Method = t.Method; method.Rate = t.Rate; method.Factor = t.Factor; method.Months = t.Months; method.Frequency = t.Frequency; method.OneOffLimit = t.OneOffLimit;
            method.OneOffAmount = t.OneOffAmount; method.OneOffPeriod = t.OneOffPeriod; method.RestMethod = t.RestMethod; method.BusinessShare = t.BusinessShare;
            method.SeasonFrom = (byte?)t.SeasonFrom; method.SeasonTo = (byte?)t.SeasonTo; method.SeasonFullRate = t.SeasonFullRate; method.Notes = Text(t.Notes);
        }
    }

    private async Task SaveOpenings(int id, AssetOpening[] before, AssetOpening[] after, CancellationToken ct)
    {
        if (before.OrderBy(x => x.Period).SequenceEqual(after.OrderBy(x => x.Period))) return;
        await db.AssetWriteOffs.Where(x => x.AssetId == id && x.Kind == AssetWriteOffKinds.Opening).ExecuteDeleteAsync(ct);
        db.AssetWriteOffs.AddRange(after.Select(x => new AssetWriteOff { AssetId = id, Period = x.Period, Kind = AssetWriteOffKinds.Opening, Amount = x.Amount, Cost = x.Cost, CreatedAtUtc = clock.GetUtcNow() }));
    }

    // Komórki listy (§8): pola opisowe, bez wpływu na odpisy. Konflikt tylko wtedy, gdy ktoś zmienił to samo pole.
    public async Task<AssetListItem> SaveField(int id, AssetFieldRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var all = await LoadAll(ct);
        var current = all.SingleOrDefault(x => x.Card.Id == id) ?? throw Missing();
        var (data, value) = (current.Data, Text(request?.Value));
        var (seen, changed) = request?.Field switch
        {
            "InventoryNumber" => (data.InventoryNumber, data with { InventoryNumber = value }),
            "Name" => (data.Name, data with { Name = value }),
            "Place" => (data.Place, data with { Place = value }),
            "Person" => (data.Person, data with { Person = value }),
            "DocumentNumber" => (data.DocumentNumber, data with { DocumentNumber = value }),
            "Notes" => (data.Notes, data with { Notes = value }),
            _ => throw Error(400, "asset_field_invalid", "Tego pola nie zmienia się w tabeli. Otwórz kartę.")
        };
        if (Text(request.Previous) != seen) throw Error(409, "asset_conflict", "Ktoś zmienił tę komórkę w międzyczasie. Odśwież listę.");
        if (changed.Validate() is { Count: > 0 } errors) throw new VatEntryException(400, "validation_failed", errors.First().Value[0], errors);
        if (request.Field == "InventoryNumber" && all.Any(x => x.Card.Id != id && string.Equals(x.Card.InventoryNumber, value, StringComparison.CurrentCultureIgnoreCase))) throw NumberTaken(value!);
        if (seen != value)
        {
            var card = await db.Assets.AsTracking().SingleAsync(x => x.Id == id, ct);
            Apply(card, changed);
            Audit(CardKind, id, data, changed, actor);
            await db.SaveChangesAsync(ct);
        }
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return (await List(ct)).Single(x => x.Id == id);
    }

    public async Task<AssetDeleted> Delete(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var current = await Locked(id, rowVersion, ct);
        if (current.Locked) throw Error(409, "asset_locked", "Karta ma zatwierdzone odpisy, więc nie można jej usunąć. Zakończenie używania zapisuje się zdarzeniem (sprzedaż, likwidacja).");
        await db.AssetWriteOffs.Where(x => x.AssetId == id).ExecuteDeleteAsync(ct);
        await db.AssetEvents.Where(x => x.AssetId == id && x.ReversesEventId != null).ExecuteDeleteAsync(ct);
        await db.AssetEvents.Where(x => x.AssetId == id).ExecuteDeleteAsync(ct);
        db.Assets.Remove(await db.Assets.AsTracking().SingleAsync(x => x.Id == id, ct));
        Audit(CardKind, id, new { current.Data, current.Events }, null, actor);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return new(id);
    }

    private async Task<Loaded> Locked(int id, string? rowVersion, CancellationToken ct)
    {
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var current = (await LoadAll(ct, id)).SingleOrDefault() ?? throw Missing();
        return Version(current.Card.RowVersion) == rowVersion ? current : throw Error(409, "asset_conflict", "Ktoś zmienił tę kartę. Odśwież ją i ponów zmianę.");
    }

    // --- Zdarzenia (§6) ---

    public async Task<AssetDetails> AddEvent(int id, AssetEventRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Event is not { } draft) throw new VatEntryException(400, "validation_failed", "Brak zdarzenia.", new() { ["Event"] = ["Brak zdarzenia."] });
        if (draft.Validate() is { Count: > 0 } errors) throw new VatEntryException(400, "validation_failed", "Popraw zdarzenie.", errors.ToDictionary(x => "Event." + x.Key, x => x.Value));
        var operation = Operation(request.OperationId);
        var hash = Hash(new { id, draft });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await Previous<Saved>(EventKind, operation, hash, actor, ct) is not null)
        {
            await transaction.RollbackAsync(ct);
            return await Read(id, ct);
        }
        var current = await Locked(id, request.RowVersion, ct);
        var label = AssetEventKinds.Label(draft.Kind);
        var ends = AssetEventKinds.IsEnd(draft.Kind);
        if (AssetCard.End(current.Active) is { } end) throw Error(409, "asset_ended", $"Środek jest wykreślony ({AssetEventKinds.Label(end.Kind).ToLowerInvariant()}, {end.Date:dd.MM.yyyy}). Najpierw cofnij to zdarzenie.");
        if (!current.Data.IsDepreciated && !ends) throw Error(409, "asset_status_events", $"„{label}” dotyczy środków amortyzowanych. Dla wyposażenia zapisuje się tylko zakończenie używania.");
        if (current.Data.EnteredOn is not { } entered && current.Data.IsDepreciated) throw Error(409, "asset_not_entered", "Najpierw podaj na karcie datę wprowadzenia do ewidencji.");
        if (draft.Date < current.Data.EnteredOn || draft.Effective < current.Data.EntryPeriod) throw Error(400, "asset_event_before_entry", "Zdarzenie jest przed wprowadzeniem do ewidencji.");
        if (ends && current.LastBooked > draft.Effective)
            throw Error(409, "asset_booked_later", $"Są zatwierdzone odpisy do {ClosedPeriodAreas.Month(current.LastBooked)}, a ostatni odpis należy się za {ClosedPeriodAreas.Month(draft.Effective)}. Wycofaj późniejsze zestawienia i dodaj zdarzenie ponownie.");
        if (draft.Kind is AssetEventKinds.Detachment or AssetEventKinds.ValueCorrection)
        {
            var change = draft.Kind == AssetEventKinds.Detachment ? -draft.Amount!.Value : draft.Amount!.Value;
            if (AssetCard.Value(current.Data, current.Active, int.MaxValue) + change < 0) throw Error(400, "asset_value_negative", "Po tej zmianie wartość początkowa byłaby ujemna.");
        }
        await EnsureDocuments([draft.DocumentId], ct);
        var after = current.Active.Append(draft).OrderBy(x => x.Effective).ThenBy(x => x.Date).ToArray();
        var accepted = await Confirm(current.Data, current.Active, current.Data, after, await LoadAll(ct), id, request.AcceptWarnings, ct);
        await Append(id, new AssetEvent
        {
            AssetId = id,
            Kind = draft.Kind,
            Date = draft.Date!.Value,
            FromPeriod = draft.Effective,
            ToPeriod = draft.ToPeriod,
            Amount = draft.Amount,
            ResidualExcluded = ends && draft.ResidualExcluded,
            DocumentId = draft.DocumentId,
            DocumentNumber = Text(draft.DocumentNumber),
            Notes = Text(draft.Notes)
        }, new { draft, AcceptedWarnings = accepted }, operation, hash, actor, ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await Read(id, ct);
    }

    // Cofnięcie: kolejne zdarzenie; pierwotne zostaje w historii.
    public async Task<AssetDetails> Reverse(int id, int eventId, AssetReversalRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        var operation = Operation(request?.OperationId);
        if (request!.Notes?.Length > 2000) throw new VatEntryException(400, "validation_failed", "Uwagi: najwyżej 2000 znaków.", new() { ["Notes"] = ["Najwyżej 2000 znaków."] });
        var hash = Hash(new { id, eventId, request.Notes });
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await Previous<Saved>(EventKind, operation, hash, actor, ct) is not null)
        {
            await transaction.RollbackAsync(ct);
            return await Read(id, ct);
        }
        var current = await Locked(id, request.RowVersion, ct);
        var target = current.Events.SingleOrDefault(x => x.Id == eventId) ?? throw Error(404, "asset_event_not_found", "Nie ma takiego zdarzenia. Odśwież kartę.");
        if (target.Reverses is not null || target.ReversedBy is not null) throw Error(409, "asset_event_reversed", "To zdarzenie jest już cofnięte.");
        if (AssetEventKinds.IsEnd(target.Event.Kind) && current.WriteOffs.FirstOrDefault(x => x.Kind == AssetWriteOffKinds.Residual) is { } residual)
            throw Error(409, "asset_residual_booked", $"Niezamortyzowana część jest już w zestawieniu {residual.StatementNumber}. Najpierw je wycofaj.");
        if (!AssetEventKinds.IsEnd(target.Event.Kind) && AssetCard.End(current.Active) is not null) throw Error(409, "asset_ended", "Środek jest wykreślony. Najpierw cofnij wykreślenie.");
        await Append(id, new AssetEvent
        {
            AssetId = id,
            Kind = AssetEventKinds.Reversal,
            Date = PolishTime.Today(clock),
            FromPeriod = target.Event.Effective,
            Notes = Text(request.Notes),
            ReversesEventId = eventId
        }, new { Reverses = target.Event, request.Notes }, operation, hash, actor, ct);
        await transaction.CommitAsync(ct);
        db.ChangeTracker.Clear();
        return await Read(id, ct);
    }

    private async Task Append(int id, AssetEvent value, object audit, Guid operation, string hash, VatEntryActor actor, CancellationToken ct)
    {
        (value.ActorId, value.ActorIssuerId, value.ActorName, value.CreatedAtUtc) = (actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow());
        db.AssetEvents.Add(value);
        // Zdarzenie zmienia wersję karty — druga osoba z otwartą kartą zobaczy konflikt zamiast nadpisać wynik.
        db.Entry(await db.Assets.AsTracking().SingleAsync(x => x.Id == id, ct)).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.SaveChangesAsync(ct);
        Audit(EventKind, value.Id, null, audit, actor);
        Remember(EventKind, operation, hash, new Saved(value.Id), actor);
        await db.SaveChangesAsync(ct);
    }
}
