using System.Security.Cryptography;
using System.Text;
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
public sealed class IncomeTaxService(CompanyDbContext db, TimeProvider clock)
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private const string CalculationKind = "IncomeTaxCalculation";
    private const string AdjustmentKind = "TaxAdjustment";
    private const string PaymentKind = "IncomeTaxPayment";
    private const string SimplifiedKind = "TaxSimplifiedBase";
    private const string LossKind = "TaxLoss";

    private static VatEntryException Error(int status, string code, string message) => new(status, code, message);

    private static string Hash(object value) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(value, Json))));

    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    private static string Version(byte[] value) => Convert.ToBase64String(value);

    // --- Odczyt ---

    private async Task<IncomeTaxOwner[]> Owners(CancellationToken ct) =>
        [.. (await db.ContractorContacts.AsNoTracking().Where(x => x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId).OrderBy(x => x.Id).ToListAsync(ct))
            .Select(x => new IncomeTaxOwner(x.Id, string.Join(" ", new[] { x.FirstName, x.Name }.Where(p => !string.IsNullOrWhiteSpace(p))),
                [.. x.OwnerTerms.OrderBy(t => t.FromPeriod).Select(t => new OwnerTaxTerms(t.FromPeriod, t.ShareNumerator, t.ShareDenominator, t.IncomeTaxForm, t.AdvancePayments))],
                x.TaxOfficeCode))];

    private sealed record Loaded(IncomeTaxOwner[] Owners, int? ContactId, string? Problem, IncomeTaxInput? Input, IncomeTaxPeriod[] Periods,
        List<TaxAdjustment> Adjustments, List<IncomeTaxPayment> Payments, List<TaxSimplifiedBase> Bases, List<TaxLoss> Losses, List<IncomeTaxCalculation> Saved);

    private async Task<Loaded> Load(int year, int? contactId, bool? yearEndInventory, CancellationToken ct)
    {
        if (year is < 2001 or > 9998) throw new VatEntryException(400, "validation_failed", "Podaj rok RRRR.", new() { ["Year"] = ["Rok RRRR."] });
        var owners = await Owners(ct);
        if (contactId is { } wanted && owners.All(x => x.ContactId != wanted))
            throw Error(404, "taxpayer_not_found", "Nie ma takiego podatnika. Odśwież ekran — kontakt „Właściciel” mógł się zmienić.");
        if ((contactId ?? owners.FirstOrDefault()?.ContactId) is not { } id)
            return new(owners, null, "Nie ma podatnika. Na karcie własnej firmy (Kontakty) dodaj kontakt ze stanowiskiem „Właściciel”.", null, [], [], [], [], [], []);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var ledger = await db.KpirEntries.AsNoTracking().Where(x => x.Period >= january && x.Period <= december).GroupBy(x => x.Period)
            .Select(g => new
            {
                g.Key,
                Revenue = g.Sum(x => (x.SalesRevenue ?? 0) + (x.OtherRevenue ?? 0)),
                Costs = g.Sum(x => (x.PurchaseGoods ?? 0) + (x.IncidentalCosts ?? 0) + (x.Salaries ?? 0) + (x.OtherExpenses ?? 0))
            }).ToListAsync(ct);
        var firm = (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.IncomeTaxForm, x.AdvancePayments }).ToListAsync(ct))
            .Select(x => new IncomeTaxFirmTerms(x.Year * 100 + x.FromMonth, x.IncomeTaxForm, x.AdvancePayments)).ToArray();
        var (from, to) = (new DateOnly(year, 1, 1), new DateOnly(year, 12, 31));
        var contributions = (await db.SocialContributions.AsNoTracking().Where(x => x.PaidOn >= from && x.PaidOn <= to)
                .Select(x => new { x.ContactId, x.PaidOn, x.Kind, x.Amount, x.Treatment }).ToListAsync(ct))
            .Select(x => new IncomeTaxOwnedContribution(x.ContactId, new(x.PaidOn, x.Kind, x.Amount, x.Treatment))).ToArray();
        var adjustments = await db.TaxAdjustments.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenBy(x => x.Id).ToListAsync(ct);
        var payments = await db.IncomeTaxPayments.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenBy(x => x.PaidOn).ThenBy(x => x.Id).ToListAsync(ct);
        var bases = await db.TaxSimplifiedBases.AsNoTracking().Where(x => x.ContactId == id && x.FromPeriod >= january && x.FromPeriod <= december)
            .OrderBy(x => x.FromPeriod).ToListAsync(ct);
        var losses = await db.TaxLosses.AsNoTracking().Where(x => x.ContactId == id).OrderBy(x => x.Year).ToListAsync(ct);
        var saved = await db.IncomeTaxCalculations.AsNoTracking().Where(x => x.ContactId == id && x.Period >= january && x.Period <= december)
            .OrderBy(x => x.Period).ThenByDescending(x => x.Version).ToListAsync(ct);
        var inventories = await new KpirInventoryService(db, clock).List(year, year, ct);
        // Ostatni okres: bieżący miesiąc albo dalszy, jeżeli są już w nim dane (np. rok przygotowywany z góry).
        var today = PolishTime.Today(clock);
        var last = new[] { today.Year > year ? december : today.Year == year ? today.Year * 100 + today.Month : 0 }
            .Concat(ledger.Select(x => x.Key)).Concat(adjustments.Select(x => x.Period)).Concat(bases.Select(x => x.FromPeriod)).Max();
        var withInventory = yearEndInventory ?? saved.FirstOrDefault(x => x.Period == december)?.YearEndInventory ?? false;
        var (problem, input) = IncomeTaxSetup.Build(new(year, last, id, owners, firm, [.. ledger.Select(x => new IncomeTaxMonth(x.Key, x.Revenue, x.Costs))],
            contributions, [.. adjustments.Select(x => new IncomeTaxAdjustmentAmount(x.Period, x.Kind, x.Amount))],
            [.. payments.Select(x => new IncomeTaxPaymentAmount(x.Period, x.Amount))],
            losses.SelectMany(x => x.Deductions).Where(x => x.Year == year).Sum(x => x.Amount), inventories,
            [.. bases.Select(x => new IncomeTaxSimplifiedBase(x.FromPeriod, x.ReturnYear, x.Income))], withInventory));
        return new(owners, id, problem, input, input is null ? [] : IncomeTaxCalculator.Calculate(input), adjustments, payments, bases, losses, saved);
    }

    // Skrót kwot decydujących o wyniku, bez wpłat: późniejsza wpłata nie oznacza, że rozliczenie się zmieniło. Kwoty jako
    // tekst z dwoma miejscami — 10 z obliczenia i 10,00 z bazy to ta sama kwota.
    private static string Key(string form, string mode, IncomeTaxPeriod x)
    {
        decimal?[] amounts = [x.Revenue, x.Costs, x.OtherRevenue, x.OtherCosts, x.InventoryDifference, x.LossDeduction, x.SocialDeduction, x.HealthDeduction,
            x.OtherDeduction, x.UnpaidIncrease, x.UnpaidDecrease, x.TaxBase, x.Tax, x.DueEarlier, x.Due, x.SimplifiedIncome];
        return Hash(new { form, mode, x.Period, x.YearEndInventory, x.SimplifiedReturnYear, Amounts = amounts.Select(Amount).ToArray() });
    }

    private static string? Amount(decimal? value) => value?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture);

    private static string Token(IncomeTaxInput input, IncomeTaxPeriod x) =>
        Hash(new { Key = Key(input.Form, input.Mode, x), Paid = Amount(x.PaidEarlier), ToPay = Amount(x.ToPay), x.Blocking });

    private static IncomeTaxSaved Saved(IncomeTaxCalculation x) => new(x.Id, x.Version, x.Form, x.Mode, x.RulesVersion,
        new(x.Period, x.Revenue, x.Costs, x.OtherRevenue, x.OtherCosts, x.InventoryDifference, x.YearEndInventory, x.Income, x.LossDeduction, x.SocialDeduction,
            x.HealthDeduction, x.OtherDeduction, x.UnpaidIncrease, x.UnpaidDecrease, x.TaxBase, x.Tax, x.DueEarlier, x.Due, x.PaidEarlier, x.ToPay,
            x.Mode != AdvancePaymentModes.Simplified && x.ToPay is > 0 and <= IncomeTaxCalculator.SkipLimit, 0, IncomeTaxRules.AdvanceDueDate(x.Period), [], [], null,
            x.SimplifiedIncome, x.SimplifiedReturnYear), x.ActorName, x.SavedAtUtc);

    public async Task<IncomeTaxYearResponse> Year(int year, int? contactId, bool? yearEndInventory, CancellationToken ct)
    {
        var data = await Load(year, contactId, yearEndInventory, ct);
        var (january, december) = (year * 100 + 1, year * 100 + 12);
        var closed = await db.ClosedPeriods.AsNoTracking().Where(x => x.Area == ClosedPeriodAreas.Pit && x.Period >= january && x.Period <= december)
            .Select(x => x.Period).ToListAsync(ct);
        var rows = data.Periods.Select(x =>
        {
            var saved = data.Saved.FirstOrDefault(s => s.Period == x.Period) is { } row ? Saved(row) : null;
            var changed = saved is not null && Key(saved.Form, saved.Mode, saved.Values) != Key(data.Input!.Form, data.Input.Mode, x);
            return new IncomeTaxRow(x, Token(data.Input!, x), saved, changed, closed.Contains(x.Period));
        }).ToArray();
        var documents = data.Adjustments.Select(x => x.DocumentId).OfType<int>().Distinct().ToList();
        var numbers = documents.Count == 0 ? [] : await db.Documents.AsNoTracking().Where(x => documents.Contains(x.Id)).ToDictionaryAsync(x => x.Id, x => x.Number, ct);
        var rules = IncomeTaxRules.TaxYearFor(year);
        return new(year, data.Owners, data.ContactId, data.Input?.Form, data.Input?.Mode, rules?.Version, rules?.Source, rows, data.Problem,
            [.. data.Adjustments.Select(x => new TaxAdjustmentItem(x.Id, Draft(x), Version(x.RowVersion), x.DocumentId is { } d ? numbers.GetValueOrDefault(d) : null))],
            [.. data.Payments.Select(x => new IncomeTaxPaymentItem(x.Id, Draft(x), Version(x.RowVersion)))],
            [.. data.Bases.Select(x => new TaxSimplifiedBaseItem(x.Id, Draft(x), Version(x.RowVersion)))],
            [.. data.Losses.Select(x => new TaxLossItem(x.Id, Draft(x), Version(x.RowVersion)))]);
    }

    // Wszystkie zapisane wersje okresu, od najnowszej.
    public async Task<IncomeTaxSaved[]> History(int contactId, int period, CancellationToken ct) =>
        [.. (await db.IncomeTaxCalculations.AsNoTracking().Where(x => x.ContactId == contactId && x.Period == period).OrderByDescending(x => x.Version).ToListAsync(ct)).Select(Saved)];

    // Podpowiedzi korekt za niezapłacone faktury (§9 krok 5): dokumenty ujęte w księdze, z terminem płatności, którego 90. dzień
    // przypada w roku albo które dopiero w tym roku weszły do księgi, bez wcześniejszej korekty tego podatnika.
    public async Task<IncomeTaxUnpaidCandidate[]> Unpaid(int year, int contactId, CancellationToken ct)
    {
        if (year is < 2001 or > 9998) throw new VatEntryException(400, "validation_failed", "Podaj rok RRRR.", new() { ["Year"] = ["Rok RRRR."] });
        var owners = await Owners(ct);
        var owner = owners.SingleOrDefault(x => x.ContactId == contactId)
            ?? throw Error(404, "taxpayer_not_found", "Nie ma takiego podatnika. Odśwież ekran — kontakt „Właściciel” mógł się zmienić.");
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
        var hash = Hash(request);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (await Replay<IncomeTaxSaved>(CalculationKind, request.OperationId, hash, actor, ct) is { } previous) return previous;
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
        var entity = new IncomeTaxCalculation
        {
            ContactId = request.ContactId,
            Period = row.Period,
            Version = version,
            Form = data.Input!.Form,
            Mode = data.Input.Mode,
            RulesVersion = IncomeTaxRules.TaxYearFor(data.Input.Year)!.Version,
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
            ActorId = actor.Id,
            ActorIssuerId = actor.Issuer,
            ActorName = actor.Name,
            SavedAtUtc = clock.GetUtcNow()
        };
        db.IncomeTaxCalculations.Add(entity);
        await db.SaveChangesAsync(ct);
        var result = Saved(entity);
        Audit(CalculationKind, entity.Id, actor, null, JsonSerializer.Serialize(new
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
        Remember(CalculationKind, request.OperationId, hash, actor, result);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return result;
    }

    private async Task<T?> Replay<T>(string kind, Guid operationId, string hash, VatEntryActor actor, CancellationToken ct) where T : class
    {
        var previous = await db.IdempotentOperations.AsNoTracking().SingleOrDefaultAsync(x =>
            x.ActorId == actor.Id && x.ActorIssuerId == actor.Issuer && x.OperationKind == kind && x.OperationId == operationId, ct);
        if (previous is null) return null;
        return previous.RequestHash == hash ? JsonSerializer.Deserialize<T>(previous.ResponseJson, Json)
            : throw Error(409, "operation_payload_mismatch", "Ta operacja została już zapisana z innymi danymi.");
    }

    private void Remember(string kind, Guid operationId, string hash, VatEntryActor actor, object result) =>
        db.IdempotentOperations.Add(new IdempotentOperation(operationId, actor.Id, actor.Issuer, hash, null, JsonSerializer.Serialize(result, Json), kind));

    private void Audit(string kind, int id, VatEntryActor actor, string? before, string? after) =>
        db.DocumentChanges.Add(new DocumentChange(kind, id, actor.Id, actor.Issuer, actor.Name, clock.GetUtcNow(), actor.CorrelationId, before, after));

    // --- Dane wpisywane ręcznie: wspólny zapis wiersza ---

    private static TaxAdjustmentDraft Draft(TaxAdjustment x) => new(x.ContactId, x.Period, x.Kind, x.Amount, x.Description, x.DocumentId, x.Notes);

    private static IncomeTaxPaymentDraft Draft(IncomeTaxPayment x) => new(x.ContactId, x.Period, x.PaidOn, x.Amount, x.Notes);

    private static TaxSimplifiedBaseDraft Draft(TaxSimplifiedBase x) => new(x.ContactId, x.FromPeriod, x.ReturnYear, x.Income, x.Notes);

    private static TaxLossDraft Draft(TaxLoss x) => new(x.ContactId, x.Year, x.Amount, x.DeductedBefore, x.OneTimeUsed,
        [.. x.Deductions.OrderBy(d => d.Year).Select(d => new TaxLossDeductionItem(d.Year, d.Amount, d.Kind))], x.Notes);

    // Opis jednego rodzaju danych: jak odczytać, sprawdzić i zapisać wiersz; Periods — miesiące sprawdzane w zamkniętych okresach.
    private sealed record Shape<TEntity, TDraft>(string Kind, DbSet<TEntity> Set, Func<TEntity, int> Id, Func<TEntity, byte[]> RowVersion, Func<TEntity, TDraft> Draft,
        Func<TDraft, int> Contact, Func<TDraft, Dictionary<string, string[]>> Validate, Action<TEntity, TDraft> Apply, Func<TDraft, int[]> Periods)
        where TEntity : class, ITrackedEntity, new() where TDraft : class;

    private Shape<TaxAdjustment, TaxAdjustmentDraft> Adjustments => new(AdjustmentKind, db.TaxAdjustments, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Period = x.Period;
            row.Kind = x.Kind!;
            row.Amount = x.Amount!.Value;
            row.DocumentId = x.DocumentId;
            row.Description = Text(x.Description);
            row.Notes = Text(x.Notes);
        }, x => [x.Period]);

    private Shape<IncomeTaxPayment, IncomeTaxPaymentDraft> Payments => new(PaymentKind, db.IncomeTaxPayments, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Period = x.Period;
            row.PaidOn = x.PaidOn!.Value;
            row.Amount = x.Amount!.Value;
            row.Notes = Text(x.Notes);
        }, _ => []);

    private Shape<TaxSimplifiedBase, TaxSimplifiedBaseDraft> Bases => new(SimplifiedKind, db.TaxSimplifiedBases, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.FromPeriod = x.FromPeriod;
            row.ReturnYear = (short)x.ReturnYear;
            row.Income = x.Income!.Value;
            row.Notes = Text(x.Notes);
        }, x => [x.FromPeriod]);

    private Shape<TaxLoss, TaxLossDraft> Losses => new(LossKind, db.TaxLosses, x => x.Id, x => x.RowVersion, Draft, x => x.ContactId,
        x => x.Validate(), (row, x) =>
        {
            row.ContactId = x.ContactId;
            row.Year = (short)x.Year;
            row.Amount = x.Amount!.Value;
            row.DeductedBefore = x.DeductedBefore;
            row.OneTimeUsed = x.OneTimeUsed;
            row.Notes = Text(x.Notes);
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

    private sealed record Created(int Id);

    private sealed record Written<TDraft>(int Id, TDraft Value, string RowVersion);

    private async Task<Written<TDraft>> Write<TEntity, TDraft>(Shape<TEntity, TDraft> shape, int? id, IncomeTaxWriteRequest<TDraft>? request,
        VatEntryActor actor, CancellationToken ct) where TEntity : class, ITrackedEntity, new() where TDraft : class
    {
        Written<TDraft> Result(TEntity entity) => new(shape.Id(entity), shape.Draft(entity), Version(shape.RowVersion(entity)));
        if (request?.Value is not { } draft) throw new VatEntryException(400, "validation_failed", "Brak danych.", new() { ["Value"] = ["Brak danych."] });
        if (id is null ? request.OperationId is null || request.OperationId == Guid.Empty : request.RowVersion is null)
            throw new VatEntryException(400, "validation_failed", "Dodanie wymaga klucza operacji, a zmiana — wersji wpisu.", new() { ["RowVersion"] = ["Odśwież ekran."] });
        var errors = shape.Validate(draft);
        if (errors.Count > 0) throw new VatEntryException(400, "validation_failed", errors.Values.First()[0], errors);
        var hash = Hash(draft);
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        if (id is null && await Replay<Created>(shape.Kind, request.OperationId!.Value, hash, actor, ct) is { } previous)
            return Result(await Find(shape, previous.Id, ct));
        var contact = shape.Contact(draft);
        if (!await db.ContractorContacts.AnyAsync(x => x.Id == contact && x.ContractorId == 0 && x.PositionId == ContactPosition.OwnerId, ct))
            throw Error(404, "taxpayer_not_found", "Nie ma takiego podatnika. Odśwież ekran — kontakt „Właściciel” mógł się zmienić.");
        TEntity row;
        string? before = null;
        var periods = shape.Periods(draft);
        if (id is { } existing)
        {
            row = await Locked(shape, existing, request.RowVersion, ct);
            var current = shape.Draft(row);
            before = JsonSerializer.Serialize(current, Json);
            periods = [.. periods, .. shape.Periods(current)];
        }
        else shape.Set.Add(row = new TEntity());
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, periods, ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        shape.Apply(row, draft);
        var after = JsonSerializer.Serialize(shape.Draft(row), Json);
        if (before == after) return Result(row);
        // Zmiana samych odliczeń straty (osobna tabela) też podnosi wersję straty.
        if (before is not null) db.Entry(row).Property(x => x.UpdatedAtUtc).IsModified = true;
        await db.SaveChangesAsync(ct);
        Audit(shape.Kind, shape.Id(row), actor, before, after);
        if (id is null) Remember(shape.Kind, request.OperationId!.Value, hash, actor, new Created(shape.Id(row)));
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return Result(row);
    }

    private static async Task<TEntity> Find<TEntity, TDraft>(Shape<TEntity, TDraft> shape, int id, CancellationToken ct)
        where TEntity : class, ITrackedEntity, new() where TDraft : class =>
        await shape.Set.SingleOrDefaultAsync(x => EF.Property<int>(x, "Id") == id, ct)
            ?? throw Error(404, "income_tax_item_not_found", "Nie znaleziono tego wpisu. Odśwież ekran.");

    private static async Task<TEntity> Locked<TEntity, TDraft>(Shape<TEntity, TDraft> shape, int id, string? rowVersion, CancellationToken ct)
        where TEntity : class, ITrackedEntity, new() where TDraft : class
    {
        var row = await Find(shape, id, ct);
        if (Version(shape.RowVersion(row)) != rowVersion) throw Error(409, "income_tax_item_conflict", "Ktoś zmienił ten wpis. Odśwież ekran i ponów zmianę.");
        return row;
    }

    private async Task Remove<TEntity, TDraft>(Shape<TEntity, TDraft> shape, int id, string? rowVersion, VatEntryActor actor, CancellationToken ct)
        where TEntity : class, ITrackedEntity, new() where TDraft : class
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        await CompanyWriteLock.Acquire(db, KpirEntryService.LockResource, ct);
        var row = await Locked(shape, id, rowVersion, ct);
        var before = shape.Draft(row);
        if (await ClosedPeriodGuard.Problem(db, ClosedPeriodAreas.Pit, shape.Periods(before), ct) is { } closed) throw Error(409, ClosedPeriodGuard.Code, closed);
        Audit(shape.Kind, id, actor, JsonSerializer.Serialize(before, Json), null);
        shape.Set.Remove(row);
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
    }

    public async Task<TaxAdjustmentItem> SaveAdjustment(int? id, IncomeTaxWriteRequest<TaxAdjustmentDraft>? request, VatEntryActor actor, CancellationToken ct)
    {
        if (request?.Value?.DocumentId is { } document && !await db.Documents.AnyAsync(x => x.Id == document, ct))
            throw Error(404, "document_not_found", "Nie znaleziono wskazanego dokumentu.");
        var saved = await Write(Adjustments, id, request, actor, ct);
        var number = saved.Value.DocumentId is { } d ? await db.Documents.AsNoTracking().Where(x => x.Id == d).Select(x => x.Number).SingleOrDefaultAsync(ct) : null;
        return new(saved.Id, saved.Value, saved.RowVersion, number);
    }

    public async Task<IncomeTaxPaymentItem> SavePayment(int? id, IncomeTaxWriteRequest<IncomeTaxPaymentDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await Write(Payments, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public async Task<TaxSimplifiedBaseItem> SaveSimplifiedBase(int? id, IncomeTaxWriteRequest<TaxSimplifiedBaseDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await Write(Bases, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public async Task<TaxLossItem> SaveLoss(int? id, IncomeTaxWriteRequest<TaxLossDraft>? request, VatEntryActor actor, CancellationToken ct) =>
        await Write(Losses, id, request, actor, ct) is var x ? new(x.Id, x.Value, x.RowVersion) : null!;

    public Task DeleteAdjustment(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Remove(Adjustments, id, rowVersion, actor, ct);

    public Task DeletePayment(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Remove(Payments, id, rowVersion, actor, ct);

    public Task DeleteSimplifiedBase(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Remove(Bases, id, rowVersion, actor, ct);

    public Task DeleteLoss(int id, string? rowVersion, VatEntryActor actor, CancellationToken ct) => Remove(Losses, id, rowVersion, actor, ct);
}
