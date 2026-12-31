using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-084 §6: zaliczki na podatek dochodowy — odczyt roku podatnika, zapis rozliczenia okresu (kolejna, niezmienna wersja)
// i dane wpisywane ręcznie (korekty, wpłaty, podstawa uproszczona, straty). Liczy wyłącznie IncomeTaxCalculator. Każdy zapis:
// blokada „Kpir” (jak księga), wersja wiersza, audyt audit.DocumentChanges, trwały wynik dodania. Zamknięty okres PIT wstrzymuje
// rozliczenie, korekty i podstawę uproszczoną; wpłat nie wstrzymuje — płaci się zwykle po zamknięciu miesiąca.
public sealed class IncomeTaxService(CompanyDbContext db, TimeProvider clock, TaxRuleBook book)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string CalculationKind = "IncomeTaxCalculation";
    private const string AdjustmentKind = "TaxAdjustment";
    private const string PaymentKind = "IncomeTaxPayment";
    private const string SimplifiedKind = "TaxSimplifiedBase";
    private const string LossKind = "TaxLoss";
    private readonly TaxItemStore _store = new(db, clock);

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    // --- Odczyt ---

    private sealed record Loaded(IncomeTaxOwner[] Owners, int? ContactId, string? Problem, IncomeTaxInput? Input, IncomeTaxPeriod[] Periods,
        List<TaxAdjustment> Adjustments, List<IncomeTaxPayment> Payments, List<TaxSimplifiedBase> Bases, List<TaxLoss> Losses, List<IncomeTaxCalculation> Saved,
        TaxOwnValueItem[] Own, IncomeTaxMonthSummary[] Months);

    // Dane firmy wspólne dla wszystkich podatników roku — czytane raz, więc każdy wspólnik jest liczony z tej samej księgi (§11.8).
    private sealed record FirmYear(int Year, IncomeTaxOwner[] Owners, IncomeTaxMonth[] Ledger, IncomeTaxFirmTerms[] Terms, IncomeTaxOwnedContribution[] Contributions,
        KpirInventorySummary[] Inventories);

    private async Task<FirmYear> Firm(int year, int? contactId, CancellationToken ct)
    {
        var owners = await _store.Owners(ct);
        if (TaxItemStore.Taxpayer(year, contactId, owners) is null) return new(year, owners, [], [], [], []);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var ledger = await db.KpirEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december).GroupBy(x => x.Period)
            .Select(g => new
            {
                g.Key,
                Revenue = g.Sum(x => (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0)),
                Costs = g.Sum(x => (x.PurchaseGoods ?? 0) + (x.IncidentalCosts ?? 0) + (x.Salaries ?? 0) + (x.OtherExpenses ?? 0))
            }).ToListAsync(ct);
        return new(year, owners, [.. ledger.Select(x => new IncomeTaxMonth(x.Key, x.Revenue, x.Costs))], await _store.Firm(ct), await _store.Contributions(year, ct),
            await new KpirInventoryService(db, clock).List(year, year, ct));
    }

    private async Task<Loaded> Load(int year, int? contactId, bool? yearEndInventory, CancellationToken ct) =>
        await Load(await Firm(year, contactId, ct), contactId, yearEndInventory, ct);

    private async Task<Loaded> Load(FirmYear firm, int? contactId, bool? yearEndInventory, CancellationToken ct)
    {
        var (year, owners) = (firm.Year, firm.Owners);
        if (TaxItemStore.Taxpayer(year, contactId, owners) is not { } id)
            return new(owners, null, "Nie ma podatnika. Na karcie własnej firmy (Kontakty) dodaj kontakt ze stanowiskiem „Właściciel”.", null, [], [], [], [], [], [], [], []);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var adjustments = await db.TaxAdjustments.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenBy(x => x.Id).ToListAsync(ct);
        var payments = await db.IncomeTaxPayments.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenBy(x => x.PaidOn).ThenBy(x => x.Id).ToListAsync(ct);
        var bases = await db.TaxSimplifiedBases.AsNoTracking().Where(x => x.ContactId == id && x.FromPeriod >= january && x.FromPeriod <= december)
            .OrderBy(x => x.FromPeriod).ToListAsync(ct);
        var losses = await db.TaxLosses.AsNoTracking().Where(x => x.ContactId == id).OrderBy(x => x.Year).ToListAsync(ct);
        var saved = await db.IncomeTaxCalculations.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenByDescending(x => x.Version).ToListAsync(ct);
        var last = _store.LastPeriod(year, firm.Ledger.Select(x => x.Period).Concat(adjustments.Select(x => x.Period)).Concat(bases.Select(x => x.FromPeriod)));
        var withInventory = yearEndInventory ?? saved.FirstOrDefault(x => x.Period == december)?.YearEndInventory ?? false;
        var own = await _store.OwnValues(id, year, ct);
        var source = new IncomeTaxSource(year, last, id, owners, firm.Terms, firm.Ledger, firm.Contributions, [.. adjustments.Select(x => new IncomeTaxAdjustmentAmount(x.Period, x.Kind, x.Amount))],
            [.. payments.Select(x => new IncomeTaxPaymentAmount(x.Period, x.Amount))],
            losses.SelectMany(x => x.Deductions).Where(x => x.Year == year).Sum(x => x.Amount), firm.Inventories,
            [.. bases.Select(x => new IncomeTaxSimplifiedBase(x.FromPeriod, x.ReturnYear, x.Income))], withInventory, TaxItemStore.Amounts(own));
        var (problem, input) = IncomeTaxSetup.Build(book, source);
        var periods = input is null ? [] : IncomeTaxCalculator.Calculate(book, input);
        return new(owners, id, problem, input, periods, adjustments, payments, bases, losses, saved, own, IncomeTaxMonths.Build(source, periods));
    }

    // Skrót kwot decydujących o wyniku, bez wpłat: późniejsza wpłata nie oznacza, że rozliczenie się zmieniło. Kwoty jako
    // tekst z dwoma miejscami — 10 z obliczenia i 10,00 z bazy to ta sama kwota.
    private static string Key(string form, string mode, IncomeTaxPeriod x)
    {
        decimal?[] amounts = [x.Revenue, x.Costs, x.OtherRevenue, x.OtherCosts, x.InventoryDifference, x.LossDeduction, x.SocialDeduction, x.HealthDeduction,
            x.OtherDeduction, x.UnpaidIncrease, x.UnpaidDecrease, x.TaxBase, x.TaxDeduction, x.Tax, x.DueEarlier, x.Due, x.SimplifiedIncome];
        return TaxItemStore.Hash(new { form, mode, x.Period, x.YearEndInventory, x.SimplifiedReturnYear, Amounts = amounts.Select(TaxItemStore.Amount).ToArray() });
    }

    private static string Token(IncomeTaxInput input, IncomeTaxPeriod x) =>
        TaxItemStore.Hash(new { Key = Key(input.Form, input.Mode, x), Paid = TaxItemStore.Amount(x.PaidEarlier), ToPay = TaxItemStore.Amount(x.ToPay), x.Blocking });

    // Termin i kwota bez wpłaty według reguł zapisanych z rozliczeniem, a w rozliczeniach sprzed ADR-086 — według reguł programu.
    private static IncomeTaxSaved Saved(IncomeTaxCalculation x)
    {
        var steps = x.StepsJson is { } json ? JsonSerializer.Deserialize<TaxStepResult[]>(json, Json) : null;
        var rules = TaxRuleStore.Read(x.RulesJson) ?? TaxRuleBook.BuiltIn.For(x.Form, x.Period)!;
        return new(x.Id, x.Version, x.Form, x.Mode, x.RulesVersion,
        new(x.Period, x.Revenue, x.Costs, x.OtherRevenue, x.OtherCosts, x.InventoryDifference, x.YearEndInventory, x.Income, x.LossDeduction, x.SocialDeduction,
            x.HealthDeduction, x.OtherDeduction, x.UnpaidIncrease, x.UnpaidDecrease, x.TaxBase, x.Tax, x.DueEarlier, x.Due, x.PaidEarlier, x.ToPay,
            x.Mode != AdvancePaymentModes.Simplified && x.ToPay > 0 && x.ToPay <= rules.Constant(TaxRuleNames.SkipPayment), 0, rules.DueDate(x.Period), [], [], null,
            x.SimplifiedIncome, x.SimplifiedReturnYear, TaxStepResult.TaxDeduction(steps), steps), x.ActorName, x.SavedAtUtc);
    }

    public async Task<IncomeTaxYearResponse> Year(int year, int? contactId, bool? yearEndInventory, CancellationToken ct) =>
        await Response(year, await Load(year, contactId, yearEndInventory, ct), await _store.ClosedPeriods(year, ct), ct);

    // §11.8: rozliczenia wszystkich podatników — każde dokładnie takie samo jak odczytane osobno (Year), w kolejności właścicieli. Wybór spisu
    // na 31 grudnia jest osobny dla każdego; bez wyboru — jak w zapisanym rozliczeniu grudnia. Bez podatnika — jedna odpowiedź z przyczyną.
    public async Task<IncomeTaxYearResponse[]> Everyone(int year, IReadOnlyDictionary<int, bool>? yearEndInventory, CancellationToken ct)
    {
        var firm = await Firm(year, null, ct);
        var closed = await _store.ClosedPeriods(year, ct);
        var result = new List<IncomeTaxYearResponse>();
        foreach (var contactId in firm.Owners.Length == 0 ? [null] : firm.Owners.Select(x => (int?)x.ContactId))
        {
            bool? inventory = contactId is { } id && yearEndInventory?.TryGetValue(id, out var chosen) == true ? chosen : null;
            result.Add(await Response(year, await Load(firm, contactId, inventory, ct), closed, ct));
        }
        return [.. result];
    }

    private async Task<IncomeTaxYearResponse> Response(int year, Loaded data, HashSet<int> closed, CancellationToken ct)
    {
        var rows = data.Periods.Select(x =>
        {
            var saved = data.Saved.FirstOrDefault(s => s.Period == x.Period) is { } row ? Saved(row) : null;
            var changed = saved is not null && Key(saved.Form, saved.Mode, saved.Values) != Key(data.Input!.Form, data.Input.Mode, x);
            return new IncomeTaxRow(x, Token(data.Input!, x), saved, changed, closed.Contains(x.Period));
        }).ToArray();
        var numbers = await _store.DocumentNumbers(data.Adjustments.Select(x => x.DocumentId), ct);
        var rules = TaxItemStore.Rules(book, data.Input?.Form, year);
        return new(year, data.Owners, data.ContactId, data.Input?.Form, data.Input?.Mode, TaxItemStore.Versions(rules), TaxItemStore.Sources(rules), rows, data.Problem,
            [.. data.Adjustments.Select(x => new TaxAdjustmentItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion), x.DocumentId is { } d ? numbers.GetValueOrDefault(d) : null))],
            [.. data.Payments.Select(x => new IncomeTaxPaymentItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion)))],
            [.. data.Bases.Select(x => new TaxSimplifiedBaseItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion)))],
            [.. data.Losses.Select(x => new TaxLossItem(x.Id, Draft(x), TaxItemStore.Version(x.RowVersion)))])
        { Rules = rules, Years = [.. OwnerTaxRules.Forms.SelectMany(book.Years).Distinct().Order()], Own = data.Own, Months = data.Months };
    }

    // Wszystkie zapisane wersje okresu, od najnowszej.
    public async Task<IncomeTaxSaved[]> History(int contactId, int period, CancellationToken ct) =>
        [.. (await db.IncomeTaxCalculations.AsNoTracking().Where(x => x.ContactId == contactId && x.Period == period).OrderByDescending(x => x.Version).ToListAsync(ct)).Select(Saved)];

    // Podpowiedzi korekt za niezapłacone faktury (§9 krok 5): dokumenty ujęte w księdze, z terminem płatności, którego 90. dzień
    // przypada w roku albo które dopiero w tym roku weszły do księgi, bez wcześniejszej korekty tego podatnika.
    public async Task<IncomeTaxUnpaidCandidate[]> Unpaid(int year, int contactId, CancellationToken ct)
    {
        var owners = await _store.Owners(ct);
        TaxItemStore.Taxpayer(year, contactId, owners);
        var owner = owners.Single(x => x.ContactId == contactId);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var (dueFrom, dueTo) = (new DateOnly(year, 1, 1).AddDays(-90), new DateOnly(year + 1, 1, 1).AddDays(-90));
        var ids = await db.DocumentPayments.AsNoTracking()
            .Where(x => x.PaymentKind == DocumentPaymentKind.Due && x.Date != null && x.Date < dueTo
                && db.KpirEntries.Any(k => k.DocumentId == x.DocumentId && (x.Date >= dueFrom || k.Period >= january && k.Period <= december)))
            .Select(x => x.DocumentId).Distinct().ToListAsync(ct);
        var payments = (await db.DocumentPayments.AsNoTracking()
            .Where(x => ids.Contains(x.DocumentId) && (x.PaymentKind == DocumentPaymentKind.Due || x.PaymentKind == DocumentPaymentKind.Paid))
            .Select(x => new { x.DocumentId, x.PaymentKind, x.Date, x.Amount }).ToListAsync(ct)).ToLookup(x => x.DocumentId);
        var ledger = (await db.KpirEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId))
            .Select(x => new
            {
                x.DocumentId,
                x.Period,
                Revenue = (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0),
                Costs = (x.PurchaseGoods ?? 0) + (x.IncidentalCosts ?? 0) + (x.Salaries ?? 0) + (x.OtherExpenses ?? 0)
            }).ToListAsync(ct)).ToLookup(x => x.DocumentId);
        var adjusted = (await db.TaxAdjustments.AsNoTracking().Where(x => x.ContactId == contactId && x.DocumentId != null && ids.Contains(x.DocumentId.Value))
            .Select(x => new { DocumentId = x.DocumentId!.Value, x.Kind, x.Period }).ToListAsync(ct)).ToLookup(x => (x.DocumentId, x.Kind), x => x.Period);
        var documents = await DocumentTableQuery.Rows(db)
            .Where(x => ids.Contains(x.Document.Id) && (x.Direction == DocumentDirection.Sale || x.Direction == DocumentDirection.Purchase))
            .Select(x => new
            {
                x.Document.Id,
                x.Symbol,
                x.Direction,
                x.Document.Number,
                x.Document.IssueDate,
                x.CounterpartyName,
                x.CounterpartyTaxId,
                x.CounterpartyCountry,
                IsRelated = db.Contractors.Any(c => c.Id == x.CounterpartyId && c.IsRelatedParty),
                x.Document.TotalAmount,
                x.Document.CurrencyCode
            }).ToListAsync(ct);
        return [.. documents.SelectMany(x =>
        {
            var sale = x.Direction == DocumentDirection.Sale;
            return IncomeTaxUnpaidRules.Candidates(year, owner, owners.Length, new(x.Id, sale, x.Symbol, x.Number, x.IssueDate, x.CounterpartyName, x.CounterpartyTaxId,
                x.CounterpartyCountry, x.IsRelated, x.TotalAmount, x.CurrencyCode,
                [.. payments[x.Id].Where(p => p.PaymentKind == DocumentPaymentKind.Due).Select(p => p.Date).OfType<DateOnly>()],
                [.. ledger[x.Id].Select(e => new IncomeTaxLedgerAmount(e.Period, sale ? e.Revenue : e.Costs)).Where(e => e.Amount != 0)],
                [.. adjusted[(x.Id, sale ? TaxAdjustmentKinds.UnpaidReceivable : TaxAdjustmentKinds.UnpaidLiability)]],
                payments[x.Id].Where(p => p.PaymentKind == DocumentPaymentKind.Paid).Sum(p => p.Amount ?? 0)));
        }).OrderBy(x => x.Day90).ThenBy(x => x.DocumentId)];
    }

    // --- Zapis rozliczenia ---

    public async Task<IncomeTaxSaved> Save(IncomeTaxSaveRequest? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request is null || request.OperationId == Guid.Empty || !ClosedPeriodAreas.IsPeriod(request.Period))
            throw new VatEntryException(400, "validation_failed", "Brak klucza operacji albo okresu.", new() { ["OperationId"] = ["Brak klucza operacji albo okresu."] });
        var hash = TaxItemStore.Hash(request);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await _store.Replay<IncomeTaxSaved>(CalculationKind, request.OperationId, hash, actor, ct) is { } previous) return previous;
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, [request.Period], ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        // Wybór spisu na 31 grudnia dotyczy tylko ostatniego okresu roku.
        var data = await Load(request.Period / 100, request.ContactId, request.Period % 100 == 12 ? request.YearEndInventory : null, ct);
        if (data.Problem is { } problem) throw Error(409, "income_tax_blocked", problem);
        var row = data.Periods.SingleOrDefault(x => x.Period == request.Period)
            ?? throw Error(404, "income_tax_period_not_found", "Tego okresu nie ma w rozliczeniu roku. Odśwież ekran.");
        if (row.Blocking.Length > 0) throw Error(409, "income_tax_blocked", string.Join(" ", row.Blocking));
        if (Token(data.Input!, row) != request.Token)
            throw Error(409, "income_tax_stale", "Dane rozliczenia zmieniły się po obliczeniu (księga, składki, wpłaty albo ustawienia). Obejrzyj nowy wynik i zapisz ponownie.");
        // Ten sam wynik już zapisany (np. dwie osoby zapisały naraz) — bez drugiej, identycznej wersji.
        var latest = data.Saved.FirstOrDefault(x => x.Period == request.Period);
        if (latest is not null && latest.PaidEarlier == row.PaidEarlier && latest.ToPay == row.ToPay && Saved(latest) is var same
            && Key(same.Form, same.Mode, same.Values) == Key(data.Input!.Form, data.Input.Mode, row)) return same;
        var version = (latest?.Version ?? 0) + 1;
        var rules = book.For(data.Input!.Form, row.Period)!;
        var entity = new IncomeTaxCalculation
        {
            ContactId = request.ContactId,
            Period = row.Period,
            Version = version,
            Form = data.Input!.Form,
            Mode = data.Input.Mode,
            RulesVersion = rules.Version,
            Revenue = row.Revenue,
            Costs = row.Costs,
            OtherRevenue = row.OtherRevenue,
            OtherCosts = row.OtherCosts,
            InventoryDifference = row.InventoryDifference,
            YearEndInventory = row.YearEndInventory,
            Income = row.Income,
            LossDeduction = row.LossDeduction,
            SocialDeduction = row.SocialDeduction,
            HealthDeduction = row.HealthDeduction,
            OtherDeduction = row.OtherDeduction,
            UnpaidIncrease = row.UnpaidIncrease,
            UnpaidDecrease = row.UnpaidDecrease,
            TaxBase = row.TaxBase,
            Tax = row.Tax,
            DueEarlier = row.DueEarlier,
            Due = row.Due!.Value,
            PaidEarlier = row.PaidEarlier,
            ToPay = row.ToPay!.Value,
            SimplifiedIncome = row.SimplifiedIncome,
            SimplifiedReturnYear = (short?)row.SimplifiedReturnYear,
            InputJson = JsonSerializer.Serialize(data.Input, Json),
            RulesJson = TaxRuleStore.Write(rules),
            StepsJson = JsonSerializer.Serialize(row.Steps ?? [], Json),
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            SavedAtUtc = clock.GetUtcNow()
        };
        db.IncomeTaxCalculations.Add(entity);
        await db.SaveChangesAsync(ct);
        var result = Saved(entity);
        _store.Audit(CalculationKind, entity.Id, actor, null, JsonSerializer.Serialize(new
        {
            entity.ContactId,
            entity.Period,
            entity.Version,
            entity.RulesVersion,
            entity.TaxBase,
            entity.Tax,
            entity.Due,
            entity.ToPay
        }, Json));
        _store.Remember(CalculationKind, request.OperationId, hash, actor, result);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    // --- Dane wpisywane ręcznie: wspólny zapis wiersza ---

    private static TaxAdjustmentDraft Draft(TaxAdjustment x) => new(x.ContactId, x.Period, x.Kind, x.Amount, x.Description, x.DocumentId, x.Notes);

    private static IncomeTaxPaymentDraft Draft(IncomeTaxPayment x) => new(x.ContactId, x.Period, x.PaidOn, x.Amount, x.Notes);

    private static TaxSimplifiedBaseDraft Draft(TaxSimplifiedBase x) => new(x.ContactId, x.FromPeriod, x.ReturnYear, x.Income, x.Notes);

    private static TaxLossDraft Draft(TaxLoss x) => new(x.ContactId, x.Year, x.Amount, x.DeductedBefore, x.OneTimeUsed,
        [.. x.Deductions.OrderBy(d => d.Year).Select(d => new TaxLossDeductionItem(d.Year, d.Amount, d.Kind))], x.Notes);

    private TaxItemShape<TaxAdjustment, TaxAdjustmentDraft> Adjustments => new(AdjustmentKind, db.TaxAdjustments, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Period = x.Period;
            row.Kind = x.Kind!;
            row.Amount = x.Amount!.Value;
            row.DocumentId = x.DocumentId;
            row.Description = TaxItemStore.Text(x.Description);
            row.Notes = TaxItemStore.Text(x.Notes);
        }, x => [x.Period]);

    private TaxItemShape<IncomeTaxPayment, IncomeTaxPaymentDraft> Payments => new(PaymentKind, db.IncomeTaxPayments, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Period = x.Period;
            row.PaidOn = x.PaidOn!.Value;
            row.Amount = x.Amount!.Value;
            row.Notes = TaxItemStore.Text(x.Notes);
        }, _ => []);

    private TaxItemShape<TaxSimplifiedBase, TaxSimplifiedBaseDraft> Bases => new(SimplifiedKind, db.TaxSimplifiedBases, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.FromPeriod = x.FromPeriod;
            row.ReturnYear = (short)x.ReturnYear;
            row.Income = x.Income!.Value;
            row.Notes = TaxItemStore.Text(x.Notes);
        }, x => [x.FromPeriod]);

    private TaxItemShape<TaxLoss, TaxLossDraft> Losses => new(LossKind, db.TaxLosses, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Year = (short)x.Year;
            row.Amount = x.Amount!.Value;
            row.DeductedBefore = x.DeductedBefore;
            row.OneTimeUsed = x.OneTimeUsed;
            row.Notes = TaxItemStore.Text(x.Notes);
            var wanted = x.Deductions ?? [];
            row.Deductions.RemoveAll(d => wanted.All(w => w.Year != d.Year));
            foreach (var item in wanted)
            {
                var deduction = row.Deductions.SingleOrDefault(d => d.Year == item.Year);
                if (deduction is null) row.Deductions.Add(deduction = new TaxLossDeduction { Year = (short)item.Year });
                deduction.Amount = item.Amount;
                deduction.Kind = item.Kind;
            }
        }, _ => []);

    public async Task<TaxAdjustmentItem> SaveAdjustment(int? id, IncomeTaxWriteRequest<TaxAdjustmentDraft>? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Value?.DocumentId is { } document && !await db.Documents.AnyAsync(x => x.Id == document, ct))
            throw Error(404, "document_not_found", "Nie znaleziono wskazanego dokumentu.");
        var saved = await _store.Write(Adjustments, id, request, actor, ct);
        return new(saved.Id, saved.Value, saved.RowVersion, (await _store.DocumentNumbers([saved.Value.DocumentId], ct)).Values.SingleOrDefault());
    }

    public async Task<IncomeTaxPaymentItem> SavePayment(int? id, IncomeTaxWriteRequest<IncomeTaxPaymentDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await _store.Write(Payments, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public async Task<TaxSimplifiedBaseItem> SaveSimplifiedBase(int? id, IncomeTaxWriteRequest<TaxSimplifiedBaseDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await _store.Write(Bases, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public async Task<TaxLossItem> SaveLoss(int? id, IncomeTaxWriteRequest<TaxLossDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await _store.Write(Losses, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public Task DeleteAdjustment(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Adjustments, id, rowVersion, actor, ct);

    public Task DeletePayment(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Payments, id, rowVersion, actor, ct);

    public Task DeleteSimplifiedBase(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Bases, id, rowVersion, actor, ct);

    public Task DeleteLoss(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.Remove(Losses, id, rowVersion, actor, ct);

    // --- Własne dane reguł (ADR-086) ---

    public Task<TaxOwnValueItem> SaveOwn(int? id, IncomeTaxWriteRequest<TaxOwnValueDraft>? request, VatEntryActor actor, CancellationToken ct) => _store.SaveOwn(id, request, actor, ct);

    public Task DeleteOwn(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => _store.DeleteOwn(id, rowVersion, actor, ct);
}
