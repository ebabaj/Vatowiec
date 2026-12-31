using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-085 §4: ryczałt od przychodów ewidencjonowanych — odczyt roku właściciela, zapis rozliczenia okresu (kolejna, niezmienna wersja)
// i dane wpisywane ręcznie (wybór na rok, najem prywatny, kwoty, wpłaty). Liczy wyłącznie LumpSumCalculator na danych z LumpSumSetup.
// Zapis danych — wspólny TaxItemStore; zamknięty okres PIT wstrzymuje rozliczenie, kwoty i najem, wpłat nie wstrzymuje.
public sealed class LumpSumService(CompanyDbContext db, TimeProvider clock, TaxRuleBook book)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string CalculationKind = "LumpSumCalculation";
    private readonly TaxItemStore _store = new(db, clock);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    private sealed record Loaded(IncomeTaxOwner[] Owners, int? ContactId, string? Problem, LumpSumInput? Input, LumpSumPeriod[] Periods, LumpSumYear? Choice,
        List<LumpSumAdjustment> Adjustments, List<LumpSumPayment> Payments, List<PrivateRentRevenue> Rents, List<LumpSumCalculation> Saved,
        TaxOwnValueItem[] Own);

    // Dane firmy wspólne dla wszystkich właścicieli roku — czytane raz, więc każdy jest liczony z tej samej ewidencji (§5.1).
    private sealed record FirmYear(int Year, IncomeTaxOwner[] Owners, LumpSumMonth[] Records, IncomeTaxFirmTerms[] Terms, IncomeTaxOwnedContribution[] Contributions);

    private async Task<FirmYear> Firm(int year, int? contactId, CancellationToken ct)
    {
        var owners = await _store.Owners(ct);
        if (TaxItemStore.Taxpayer(year, contactId, owners) is null) return new(year, owners, [], [], []);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var records = (await db.RevenueEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december)
                .SelectMany(x => x.Amounts, (x, a) => new { x.Period, a.Rate, a.Amount })
                .GroupBy(x => new { x.Period, x.Rate }).Select(g => new { g.Key.Period, g.Key.Rate, Amount = g.Sum(x => x.Amount) }).ToListAsync(ct))
            .GroupBy(x => x.Period).Select(g => new LumpSumMonth(g.Key, [.. g.Select(x => new LumpSumAmount(x.Rate, x.Amount))])).ToArray();
        return new(year, owners, records, await _store.Firm(ct), await _store.Contributions(year, ct));
    }

    private async Task<Loaded> Load(int year, int? contactId, CancellationToken ct) => await Load(await Firm(year, contactId, ct), contactId, ct);

    private async Task<Loaded> Load(FirmYear firm, int? contactId, CancellationToken ct)
    {
        var (year, owners, records) = (firm.Year, firm.Owners, firm.Records);
        if (TaxItemStore.Taxpayer(year, contactId, owners) is not { } id)
            return new(owners, null, "Nie ma podatnika. Na karcie własnej firmy (Kontakty) dodaj kontakt ze stanowiskiem „Właściciel”.", null, [], null, [], [], [], [], []);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var rents = await db.PrivateRentRevenues.AsNoTracking().Where(x => x.ContactId == id && x.ReceivedOn >= from && x.ReceivedOn <= to)
            .OrderBy(x => x.ReceivedOn).ThenBy(x => x.Id).ToListAsync(ct);
        var adjustments = await db.LumpSumAdjustments.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenBy(x => x.Id).ToListAsync(ct);
        var payments = await db.LumpSumPayments.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenBy(x => x.PaidOn).ThenBy(x => x.Id).ToListAsync(ct);
        var choice = await db.LumpSumYears.AsNoTracking().SingleOrDefaultAsync(x => x.ContactId == id && x.Year == year, ct);
        var losses = await db.TaxLosses.AsNoTracking().Where(x => x.ContactId == id).ToListAsync(ct);
        var saved = await db.LumpSumCalculations.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenByDescending(x => x.Version).ToListAsync(ct);
        var last = _store.LastPeriod(year, records.Select(x => x.Period).Concat(adjustments.Select(x => x.Period)).Concat(rents.Select(x => x.ReceivedOn.Year * 100 + x.ReceivedOn.Month)));
        var own = await _store.OwnValues(id, year, ct);
        var (problem, input) = LumpSumSetup.Build(book, new(year, last, id, owners, firm.Terms, records,
            [.. rents.Select(x => new LumpSumRent(x.ReceivedOn, x.Amount, x.RelatedParty))], firm.Contributions,
            [.. adjustments.Select(x => new LumpSumAdjustmentAmount(x.Period, x.Kind, x.Amount, x.Rate))], [.. payments.Select(x => new IncomeTaxPaymentAmount(x.Period, x.Amount))],
            losses.SelectMany(x => x.Deductions).Where(x => x.Year == year).Sum(x => x.Amount), choice?.Mode, choice?.JointRent ?? false, choice?.Method, TaxItemStore.Amounts(own)));
        return new(owners, id, problem, input, input is null ? [] : LumpSumCalculator.Calculate(book, input), choice, adjustments, payments, rents, saved, own);
    }

    // Skrót kwot decydujących o wyniku, bez wpłat: późniejsza wpłata nie oznacza, że rozliczenie się zmieniło.
    private static string Key(string mode, string? method, LumpSumPeriod x)
    {
        decimal?[] amounts = [x.BusinessRevenue, x.RentRevenue, x.LossDeduction, x.SocialDeduction, x.OtherDeduction, x.HealthDeduction, x.UnpaidIncrease, x.UnpaidDecrease,
            x.TaxBase, x.TaxDeduction, x.Tax, x.DueEarlier, x.Due, .. x.Rows.SelectMany(r => new decimal?[] { r.Rate, r.Revenue, r.TaxBase, r.Tax })];
        return TaxItemStore.Hash(new { mode, Method = method ?? LumpSumMethods.YearToDate, x.Period, Sources = x.Rows.Select(r => r.Source).ToArray(), Amounts = amounts.Select(TaxItemStore.Amount).ToArray() });
    }

    private static string Token(LumpSumInput input, LumpSumPeriod x) =>
        TaxItemStore.Hash(new { Key = Key(input.Mode, input.Method, x), Paid = TaxItemStore.Amount(x.PaidEarlier), ToPay = TaxItemStore.Amount(x.ToPay), x.Blocking });

    // Termin według reguł zapisanych z rozliczeniem, a w rozliczeniach sprzed ADR-086 — według reguł programu.
    private static LumpSumSaved Saved(LumpSumCalculation x)
    {
        var steps = x.StepsJson is { } json ? JsonSerializer.Deserialize<TaxStepResult[]>(json, Json) : null;
        var rows = JsonSerializer.Deserialize<LumpSumRow[]>(x.RowsJson, Json) ?? [];
        return new(x.Id, x.Version, x.Mode, x.RulesVersion, new(x.Period, x.BusinessRevenue, x.RentRevenue, x.LossDeduction, x.SocialDeduction, x.OtherDeduction, x.HealthDeduction, x.UnpaidIncrease, x.UnpaidDecrease,
            x.TaxBase, x.Tax, x.DueEarlier, x.Due, x.PaidEarlier, x.ToPay, 0, (TaxRuleStore.Read(x.RulesJson) ?? TaxRuleBook.BuiltIn.For(IncomeTaxForms.LumpSum, x.Period)!).DueDate(x.Period),
            rows, [], [], rows.Sum(r => r.Tax), TaxStepResult.TaxDeduction(steps), steps), x.ActorName, x.SavedAtUtc, x.Method);
    }

    public async Task<LumpSumYearResponse> Year(int year, int? contactId, CancellationToken ct) =>
        await Response(year, await Load(year, contactId, ct), await _store.ClosedPeriods(year, ct), ct);

    // §5.1: rozliczenia wszystkich właścicieli — każde dokładnie takie samo jak odczytane osobno (Year), w kolejności właścicieli.
    // Bez podatnika — jedna odpowiedź z przyczyną.
    public async Task<LumpSumYearResponse[]> Everyone(int year, CancellationToken ct)
    {
        var firm = await Firm(year, null, ct);
        var closed = await _store.ClosedPeriods(year, ct);
        var result = new List<LumpSumYearResponse>();
        foreach (var contactId in firm.Owners.Length == 0 ? [null] : firm.Owners.Select(x => (int?)x.ContactId))
            result.Add(await Response(year, await Load(firm, contactId, ct), closed, ct));
        return [.. result];
    }

    private async Task<LumpSumYearResponse> Response(int year, Loaded data, HashSet<int> closed, CancellationToken ct)
    {
        var numbers = await _store.DocumentNumbers(data.Adjustments.Select(x => x.DocumentId), ct);
        var rows = data.Periods.Select(x =>
        {
            var saved = data.Saved.FirstOrDefault(s => s.Period == x.Period) is { } row ? Saved(row) : null;
            return new LumpSumPeriodRow(x, Token(data.Input!, x), saved, saved is not null && Key(saved.Mode, saved.Method, saved.Values) != Key(data.Input!.Mode, data.Input.Method, x), closed.Contains(x.Period))
            { PeriodRevenue = LumpSumCalculator.RevenueOf(data.Input!, x.Period) };
        }).ToArray();
        var rules = TaxItemStore.Rules(book, IncomeTaxForms.LumpSum, year);
        // Zeznanie liczy się zawsze od początku roku, także gdy okresy rozlicza się każdy osobno.
        var annual = data.Input is { Method: not (null or LumpSumMethods.YearToDate) } input ? LumpSumCalculator.Calculate(book, input with { Method = null })[^1] : null;
        return new(year, data.Owners, data.ContactId, data.Input?.Mode, TaxItemStore.Versions(rules), TaxItemStore.Sources(rules), rows, data.Problem,
            data.Choice is { } choice ? new(choice.Id, Draft(choice), TaxItemStore.Version(choice.RowVersion)) : null,
            [.. data.Adjustments.Select(x => new LumpSumAdjustmentItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion), x.DocumentId is { } d ? numbers.GetValueOrDefault(d) : null))],
            [.. data.Payments.Select(x => new IncomeTaxPaymentItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion)))],
            [.. data.Rents.Select(x => new PrivateRentItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion)))])
        { Rules = rules, Years = book.Years(IncomeTaxForms.LumpSum), Own = data.Own, Method = data.Input?.Method, Annual = annual };
    }

    // Wszystkie zapisane wersje okresu, od najnowszej.
    public async Task<LumpSumSaved[]> History(int contactId, int period, CancellationToken ct) =>
        [.. (await db.LumpSumCalculations.AsNoTracking().Where(x => x.ContactId == contactId && x.Period == period).OrderByDescending(x => x.Version).ToListAsync(ct)).Select(Saved)];

    public async Task<LumpSumSaved> Save(LumpSumSaveRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty || !ClosedPeriodAreas.IsPeriod(request.Period))
            throw new VatEntryException(400, "validation_failed", "Brak klucza operacji albo okresu.", new() { ["OperationId"] = ["Brak klucza operacji albo okresu."] });
        var hash = TaxItemStore.Hash(request);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await _store.Replay<LumpSumSaved>(CalculationKind, request.OperationId, hash, actor, ct) is { } previous) return previous;
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [request.Period], ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        var data = await Load(request.Period / 100, request.ContactId, ct);
        if (data.Problem is { } problem) throw Error(409, "lump_sum_blocked", problem);
        var row = data.Periods.SingleOrDefault(x => x.Period == request.Period)
            ?? throw Error(404, "lump_sum_period_not_found", "Tego okresu nie ma w rozliczeniu roku. Odśwież ekran.");
        if (row.Blocking.Length > 0) throw Error(409, "lump_sum_blocked", string.Join(" ", row.Blocking));
        if (Token(data.Input!, row) != request.Token)
            throw Error(409, "lump_sum_stale", "Dane rozliczenia zmieniły się po obliczeniu (ewidencja, składki, wpłaty albo ustawienia). Obejrzyj nowy wynik i zapisz ponownie.");
        // Ten sam wynik już zapisany (np. dwie osoby zapisały naraz) — bez drugiej, identycznej wersji.
        var latest = data.Saved.FirstOrDefault(x => x.Period == request.Period);
        if (latest is not null && latest.PaidEarlier == row.PaidEarlier && latest.ToPay == row.ToPay && Saved(latest) is var same
            && Key(same.Mode, same.Method, same.Values) == Key(data.Input!.Mode, data.Input.Method, row)) return same;
        var rules = book.For(IncomeTaxForms.LumpSum, row.Period)!;
        var entity = new LumpSumCalculation
        {
            ContactId = request.ContactId,
            Period = row.Period,
            Version = (latest?.Version ?? 0) + 1,
            Mode = data.Input!.Mode,
            Method = data.Input.Method,
            RulesVersion = rules.Version,
            BusinessRevenue = row.BusinessRevenue,
            RentRevenue = row.RentRevenue,
            LossDeduction = row.LossDeduction,
            SocialDeduction = row.SocialDeduction,
            OtherDeduction = row.OtherDeduction,
            HealthDeduction = row.HealthDeduction,
            UnpaidIncrease = row.UnpaidIncrease,
            UnpaidDecrease = row.UnpaidDecrease,
            TaxBase = row.TaxBase,
            Tax = row.Tax,
            DueEarlier = row.DueEarlier,
            Due = row.Due!.Value,
            PaidEarlier = row.PaidEarlier,
            ToPay = row.ToPay!.Value,
            RowsJson = JsonSerializer.Serialize(row.Rows, Json),
            InputJson = JsonSerializer.Serialize(data.Input, Json),
            RulesJson = TaxRuleStore.Write(rules),
            StepsJson = JsonSerializer.Serialize(row.Steps ?? [], Json),
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            SavedAtUtc = clock.GetUtcNow()
        };
        db.LumpSumCalculations.Add(entity);
        await db.SaveChangesAsync(ct);
        var result = Saved(entity);
        _store.Audit(CalculationKind, entity.Id, actor, null, JsonSerializer.Serialize(
            new { entity.ContactId, entity.Period, entity.Version, entity.RulesVersion, entity.TaxBase, entity.Tax, entity.Due, entity.ToPay }, Json));
        _store.Remember(CalculationKind, request.OperationId, hash, actor, result);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    // --- Dane wpisywane ręcznie ---

    private static LumpSumYearDraft Draft(LumpSumYear x) => new(x.ContactId, x.Year, x.Mode, x.JointRent, x.Notes, x.Method);

    private static PrivateRentDraft Draft(PrivateRentRevenue x) => new(x.ContactId, x.ReceivedOn, x.Amount, x.Description, x.RelatedParty, x.Notes);

    private static LumpSumAdjustmentDraft Draft(LumpSumAdjustment x) => new(x.ContactId, x.Period, x.Kind, x.Amount, x.Rate, x.Description, x.DocumentId, x.Notes);

    private static IncomeTaxPaymentDraft Draft(LumpSumPayment x) => new(x.ContactId, x.Period, x.PaidOn, x.Amount, x.Notes);

    private TaxItemShape<LumpSumYear, LumpSumYearDraft> Years => new("LumpSumYear", db.LumpSumYears, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId, x => x.Validate(),
        (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Year = (short)x.Year;
            row.Mode = x.Mode;
            row.JointRent = x.JointRent;
            row.Method = x.Method == LumpSumMethods.YearToDate ? null : x.Method;
            row.Notes = TaxItemStore.Text(x.Notes);
        }, _ => []);

    private TaxItemShape<PrivateRentRevenue, PrivateRentDraft> Rents => new("PrivateRentRevenue", db.PrivateRentRevenues, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId, x => x.Validate(),
        (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.ReceivedOn = x.ReceivedOn!.Value;
            row.Amount = x.Amount!.Value;
            row.Description = TaxItemStore.Text(x.Description);
            row.RelatedParty = x.RelatedParty;
            row.Notes = TaxItemStore.Text(x.Notes);
        }, x => [x.ReceivedOn!.Value.Year * 100 + x.ReceivedOn.Value.Month]);

    private TaxItemShape<LumpSumAdjustment, LumpSumAdjustmentDraft> Adjustments => new("LumpSumAdjustment", db.LumpSumAdjustments, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId, x => x.Validate(),
        (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Period = x.Period;
            row.Kind = x.Kind!;
            row.Amount = x.Amount!.Value;
            row.Rate = x.Rate;
            row.DocumentId = x.DocumentId;
            row.Description = TaxItemStore.Text(x.Description);
            row.Notes = TaxItemStore.Text(x.Notes);
        }, x => [x.Period]);

    private TaxItemShape<LumpSumPayment, IncomeTaxPaymentDraft> Payments => new("LumpSumPayment", db.LumpSumPayments, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId, x => x.Validate(),
        (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Period = x.Period;
            row.PaidOn = x.PaidOn!.Value;
            row.Amount = x.Amount!.Value;
            row.Notes = TaxItemStore.Text(x.Notes);
        }, _ => []);

    public async Task<LumpSumYearItem> SaveYear(int? id, IncomeTaxWriteRequest<LumpSumYearDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await _store.Write(Years, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public async Task<PrivateRentItem> SaveRent(int? id, IncomeTaxWriteRequest<PrivateRentDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await _store.Write(Rents, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public async Task<LumpSumAdjustmentItem> SaveAdjustment(int? id, IncomeTaxWriteRequest<LumpSumAdjustmentDraft>? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Value is { Rate: { } rate } value && ClosedPeriodAreas.IsPeriod(value.Period) && book.For(IncomeTaxForms.LumpSum, value.Period)?.Rates.All(x => x.Rate != rate) != false)
            throw new VatEntryException(400, "validation_failed", $"Stawki {RevenueRecordRules.RateText(rate)} nie ma w regułach na {ClosedPeriodAreas.Month(value.Period)}.", new() { ["Rate"] = ["Wybierz stawkę z listy."] });
        if (request?.Value?.DocumentId is { } document && !await db.Documents.AnyAsync(x => x.Id == document, ct))
            throw Error(404, "document_not_found", "Nie znaleziono wskazanego dokumentu.");
        var saved = await _store.Write(Adjustments, id, request, actor, ct);
        return new(saved.Id, saved.Value, saved.RowVersion, (await _store.DocumentNumbers([saved.Value.DocumentId], ct)).Values.SingleOrDefault());
    }

    public async Task<IncomeTaxPaymentItem> SavePayment(int? id, IncomeTaxWriteRequest<IncomeTaxPaymentDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await _store.Write(Payments, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public Task DeleteYear(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Years, id, rowVersion, actor, ct);

    public Task DeleteRent(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Rents, id, rowVersion, actor, ct);

    public Task DeleteAdjustment(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Adjustments, id, rowVersion, actor, ct);

    public Task DeletePayment(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Payments, id, rowVersion, actor, ct);

    public Task<TaxOwnValueItem> SaveOwn(int? id, IncomeTaxWriteRequest<TaxOwnValueDraft>? request, VatEntryActor actor, CancellationToken ct) => _store.SaveOwn(id, request, actor, ct);

    public Task DeleteOwn(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.DeleteOwn(id, rowVersion, actor, ct);
}
