using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class VatEntryTableRow
{
    public VatRegisterEntry Entry { get; init; } = null!;
    public string? RegisterName { get; init; }
    public string? KindSymbol { get; init; }
    public string? DocumentNumber { get; init; }
    public int? CounterpartyId { get; init; }
    public string? CounterpartyName { get; init; }
    public string? CounterpartyTaxId { get; init; }
    public string? CounterpartyCode { get; init; }
    public string? CounterpartyCountry { get; init; }
    public string? KsefNumber { get; init; }
    public DateTimeOffset? KsefAssignedAt { get; init; }
    public string? InternalNumber { get; init; }
    public string? InvoiceNumber { get; init; }
    public string? DocumentDescription { get; init; }
    public string? CurrencyCode { get; init; }
    public decimal? DocumentTotal { get; init; }
}

// ADR-069 §8: DOKUMENTY → Rejestry VAT. Tabela wierszy ewidencji jednej strony (sprzedaż albo zakup), miesiące
// ewidencji, sortowanie i autofiltr na serwerze (kwoty pól K — podzapytania po kodzie pola), sumy całego wyniku
// filtrowania i Lp. JPK robocza (VatJpkOrder). Numer dokumentu i kontrahent — z bieżącego dokumentu (§8), daty —
// zapisane w wierszu.
public sealed class VatEntryTableQuery(CompanyDbContext db, OwnField[]? own = null)
{
    private const string JpkDate = "JpkDate";
    private readonly DateOnly always = ContractorName.Always;

    // Nazwa na dzień wystawienia, a bez daty — na dziś; ta sama reguła co ContractorHistory.NameOn i core.ContractorNameOn.
    public IQueryable<VatEntryTableRow> Rows() => Rows(PolishTime.Today(TimeProvider.System));

    private IQueryable<VatEntryTableRow> Rows(DateOnly today) =>
        from e in db.VatRegisterEntries.AsNoTracking()
        join d in db.Documents.AsNoTracking() on e.DocumentId equals d.Id
        join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
        join r in db.VatRegisters.AsNoTracking() on e.VatRegisterId equals r.Id
        // ADR-109: OUTER APPLY zamiast podzapytania w każdej kolumnie (jak DocumentTableQuery.Rows).
        from party in (from p in db.DocumentParties
                       join role in db.DocumentPartyRoles on p.PartyRoleId equals role.Id
                       where p.DocumentId == d.Id && role.Code == (k.Direction == "Purchase" ? "Seller" : "Buyer")
                       orderby p.Id
                       select (int?)p.ContractorId).Take(1).DefaultIfEmpty()
        let day = d.IssueDate ?? today
        from partyName in db.ContractorNames.Where(n => n.ContractorId == party)
            .OrderBy(n => n.ValidFrom <= day ? 0 : 1).ThenByDescending(n => n.ValidFrom <= day ? n.ValidFrom : always).ThenBy(n => n.ValidFrom)
            .Select(n => n.Name).Take(1).DefaultIfEmpty()
        select new VatEntryTableRow
        {
            Entry = e,
            // Kod rejestru ma kolację BIN2, nazwa — domyślną bazy; bez COLLATE SQL Server odrzuca ich połączenie.
            RegisterName = r.Name ?? EF.Functions.Collate(r.Code, "DATABASE_DEFAULT"),
            KindSymbol = k.Symbol,
            DocumentNumber = d.Number ?? d.InternalNumber,
            CounterpartyId = party,
            CounterpartyName = partyName,
            CounterpartyTaxId = party == null ? null : db.DocumentPartyNumbers.Any(n => n.DocumentId == d.Id && n.ContractorId == party)
                ? db.DocumentPartyNumbers.Where(n => n.DocumentId == d.Id && n.ContractorId == party).Select(n => n.TaxId).FirstOrDefault() : db.Contractors.Where(c => c.Id == party).Select(c => c.TaxId).FirstOrDefault(),
            CounterpartyCode = party == null ? null : db.Contractors.Where(c => c.Id == party).Select(c => c.Code).FirstOrDefault(),
            CounterpartyCountry = party == null ? null : db.Contractors.Where(c => c.Id == party).Select(c => c.CountryCode).FirstOrDefault(),
            KsefNumber = d.KsefNumber,
            KsefAssignedAt = d.KsefAssignedAt,
            InternalNumber = d.InternalNumber,
            InvoiceNumber = d.Number,
            DocumentDescription = d.Description,
            CurrencyCode = d.CurrencyCode,
            DocumentTotal = d.TotalAmount
        };

    public static bool Valid(VatEntrySearchRequest? value, OwnField[]? own = null)
    {
        if (value is null || value.Register is not (VatRegisterKind.Sale or VatRegisterKind.Purchase) || !TablePeriods.ValidVat(value.Period) ||
            value.Offset is < 0 or > 1_000_000 || value.Limit is < 1 or > 201) return false;
        var columns = Table(value.Register, own).Columns;
        return TableSorts.Valid(value.Sort, columns.Select(c => c.Id)) && TableFilters.Valid(value.Filters, columns);
    }

    public static TableDefinition Table(string register, OwnField[]? own = null) => OwnColumns.With(register == VatRegisterKind.Purchase ? TableCatalog.VatPurchaseEntries : TableCatalog.VatSaleEntries, own);

    // Klucze kolumn razem z polami własnymi wpisu (ADR-089 §12).
    public Func<string, LambdaExpression> Keys(string side) => OwnFieldRecords.Keys<VatEntryTableRow>(db, OwnFieldPlaces.VatEntry, x => x.Entry.Id, Table(side, own).Columns, id => SortKey(id, side));

    // Kryteria (bez sortowania). skipFilter — kolumna, dla której liczymy listę wartości.
    public IQueryable<VatEntryTableRow> Search(VatEntrySearchRequest value, string? skipFilter)
    {
        var (side, from, to) = (value.Register, value.Period.From, value.Period.To);
        var query = Rows().Where(x => x.Entry.Register == side && x.Entry.Period >= from && x.Entry.Period <= to);
        if (value.VatRegisterId is { } register) query = query.Where(x => x.Entry.VatRegisterId == register);
        if (value.OnlyJpk) query = query.Where(x => x.Entry.ExportToJpk);
        return TableFiltering.Apply(query, value.Filters?.Where(f => f.Column != skipFilter).ToArray(), Keys(side));
    }

    public LambdaExpression SortKey(string id, string side)
    {
        if (JpkV7Fields.SaleAmounts.Contains(id) || JpkV7Fields.PurchaseAmounts.Contains(id)) return Amount(id);
        return id switch
        {
            "Period" => Key(x => x.Entry.Period),
            "RegisterName" => Key(x => x.RegisterName),
            "KindSymbol" => Key(x => x.KindSymbol),
            "DocumentNumber" => Key(x => x.DocumentNumber),
            "SaleDate" => Key(x => x.Entry.SaleDate),
            "ReceivedDate" => Key(x => x.Entry.ReceivedDate),
            "IssueDate" => Key(x => x.Entry.IssueDate),
            "CounterpartyName" => Key(x => x.CounterpartyName),
            "CounterpartyTaxId" => Key(x => x.CounterpartyTaxId),
            // Etykieta jak w komórce (VatEntryEventKinds.Label) — autofiltr pokazuje i porównuje te same teksty.
            "EventKind" => Key(x => x.Entry.EventKind == VatEntryEventKind.Correction ? "korekta"
                : x.Entry.EventKind == VatEntryEventKind.BadDebt ? "ulga na złe długi"
                : x.Entry.EventKind == VatEntryEventKind.BadDebtPaid ? "zapłata po uldze"
                : x.Entry.EventKind == VatEntryEventKind.DebtorCorr ? "korekta niezapłaconego zakupu"
                : x.Entry.EventKind == VatEntryEventKind.DebtorPaid ? "zapłata po korekcie"
                : x.Entry.EventKind == VatEntryEventKind.Imported ? "z importu" : "zwykły"),
            "ExportToJpk" => Key(x => x.Entry.ExportToJpk),
            "ManualChanged" => Key(x => x.Entry.ManualChangedAtUtc != null),
            "ImportLineNumber" => Key(x => x.Entry.LineNumber),
            "Notes" => Key(x => x.Entry.Notes),
            "KsefNumber" => Key(x => x.KsefNumber),
            "KsefAssignedAt" => Key(x => x.KsefAssignedAt),
            "KsefMarker" => Key(x => x.Entry.KsefMarker),
            "InternalNumber" => Key(x => x.InternalNumber),
            "InvoiceNumber" => Key(x => x.InvoiceNumber),
            "DocumentDescription" => Key(x => x.DocumentDescription),
            "CurrencyCode" => Key(x => x.CurrencyCode),
            "DocumentTotal" => Key(x => x.DocumentTotal),
            "ExchangeRate" => Key(x => x.Entry.ExchangeRate),
            "CounterpartyCode" => Key(x => x.CounterpartyCode),
            "CounterpartyCountry" => Key(x => x.CounterpartyCountry),
            // Teksty jak w komórce (VatEntryText.Exclusion).
            "ExclusionReason" => Key(x => x.Entry.ExclusionReason == VatEntryExclusion.NoDeduction ? "brak prawa do odliczenia"
                : x.Entry.ExclusionReason == VatEntryExclusion.OutsideJpk ? "procedura poza JPK"
                : x.Entry.ExclusionReason == VatEntryExclusion.Manual ? "wyłączony ręcznie"
                : x.Entry.ExclusionReason == VatEntryExclusion.Archive ? "okres sprzed JPK_V7 — tylko do wglądu" : null),
            "DeductionPercent" => Key(x => x.Entry.DeductionPercent),
            "ProportionYear" => Key(x => x.Entry.ProportionYear),
            "ProportionPercent" => Key(x => x.Entry.ProportionPercent),
            "ReduceNetAmount" => Key(x => x.Entry.ReduceNetAmount),
            "MarginPurchaseValue" => Key(x => x.Entry.MarginPurchaseValue),
            "MarginNote" => Key(x => x.Entry.MarginNote),
            "PaymentDueDate" => Key(x => x.Entry.PaymentDueDate),
            "PaidDate" => Key(x => x.Entry.PaidDate),
            "RelatedEntryId" => Key(x => x.Entry.RelatedEntryId),
            "Id" => Key(x => x.Entry.Id),
            "DocumentId" => Key(x => x.Entry.DocumentId),
            "ManualChangedAt" => Key(x => x.Entry.ManualChangedAtUtc),
            "CreatedAt" => Key(x => x.Entry.CreatedAtUtc),
            "UpdatedAt" => Key(x => x.Entry.UpdatedAtUtc),
            VatEntryTable.Markers => Key(x => db.VatRegisterMarkers.Where(m => m.EntryId == x.Entry.Id).GroupBy(m => m.EntryId) // wszystkie oznaczenia, jak w komórce
                .Select(g => string.Join(" ", g.OrderBy(m => m.Code).Select(m => m.Code))).FirstOrDefault()),
            VatEntryTable.TaxTotal => Tax(side),
            VatEntryTable.RateNet => Key(x => (decimal?)Math.Round(db.VatRegisterEntryBases.Where(b => b.EntryId == x.Entry.Id).GroupBy(b => b.EntryId).Select(g => (decimal?)g.Sum(b => b.NetAmount)).FirstOrDefault()!.Value * (x.Entry.ExchangeRate ?? 1), 2)),
            VatEntryTable.RateVat => Key(x => (decimal?)Math.Round(db.VatRegisterEntryBases.Where(b => b.EntryId == x.Entry.Id).GroupBy(b => b.EntryId).Select(g => (decimal?)g.Sum(b => b.VatAmount)).FirstOrDefault()!.Value * (x.Entry.ExchangeRate ?? 1), 2)),
            JpkDate => side == VatRegisterKind.Purchase ? Key(x => x.Entry.ReceivedDate ?? x.Entry.IssueDate) : Key(x => x.Entry.SaleDate ?? x.Entry.IssueDate),
            _ => throw new ArgumentException("Nieznana kolumna tabeli ewidencji VAT.")
        };
    }

    public static readonly LambdaExpression UniqueKey = Key(x => x.Entry.Id);

    // Brak kwoty pola ma zostać pusty, jak w komórce. Samo Sum() w EF daje wtedy 0, więc filtr „(puste)” niczego by nie znalazł.
    private LambdaExpression Amount(string field) =>
        Key(x => db.VatRegisterAmounts.Where(a => a.EntryId == x.Entry.Id && a.Field == field).GroupBy(a => a.EntryId).Select(g => (decimal?)g.Sum(a => a.Amount)).FirstOrDefault());

    private LambdaExpression Tax(string side)
    {
        var plus = (side == VatRegisterKind.Purchase ? JpkV7Fields.PurchaseTax : JpkV7Fields.SaleTaxPlus).ToList();
        var minus = side == VatRegisterKind.Purchase ? new List<string>() : JpkV7Fields.SaleTaxMinus.ToList();
        return Key(x => (db.VatRegisterAmounts.Where(a => a.EntryId == x.Entry.Id && plus.Contains(a.Field)).Sum(a => (decimal?)a.Amount) ?? 0) -
            (db.VatRegisterAmounts.Where(a => a.EntryId == x.Entry.Id && minus.Contains(a.Field)).Sum(a => (decimal?)a.Amount) ?? 0));
    }

    private static LambdaExpression Key<TKey>(Expression<Func<VatEntryTableRow, TKey>> key) => key;

    public static decimal TaxOf(string side, IEnumerable<VatRegisterAmountItem> amounts)
    {
        var list = amounts.ToList();
        decimal Sum(IEnumerable<string> fields) => list.Where(a => fields.Contains(a.Field)).Sum(a => a.Amount);
        return side == VatRegisterKind.Purchase ? Sum(JpkV7Fields.PurchaseTax) : Sum(JpkV7Fields.SaleTaxPlus) - Sum(JpkV7Fields.SaleTaxMinus);
    }

    // Wiersze do kolejności JPK całych miesięcy strony (wszystkie rejestry, niezależnie od filtrów widoku).
    private async Task<List<VatJpkOrderRow>> OrderRows(IQueryable<VatRegisterEntry> entries, string side, CancellationToken ct)
    {
        var proof = VatJpkOrder.ProofMarkers(side).ToList();
        var purchase = side == VatRegisterKind.Purchase;
        var rows = await entries.Select(e => new
        {
            e.Id,
            e.DocumentId,
            e.Period,
            Date = purchase ? e.ReceivedDate ?? e.IssueDate : e.SaleDate ?? e.IssueDate,
            e.EventKind,
            e.ExportToJpk,
            e.KsefMarker,
            Proof = db.VatRegisterMarkers.Where(m => m.EntryId == e.Id && proof.Contains(m.Code)).Min(m => m.Code)
        }).ToListAsync(ct);
        return [.. rows.Select(x => new VatJpkOrderRow(x.Id, x.DocumentId, x.Period, x.Date, x.EventKind, x.ExportToJpk, x.Proof, x.KsefMarker))];
    }

    private async Task<(List<VatJpkOrderRow> All, Dictionary<int, VatJpkPosition> Positions)> Order(VatEntrySearchRequest value, CancellationToken ct)
    {
        var (side, from, to) = (value.Register, value.Period.From, value.Period.To);
        var merge = await db.CompanyProfiles.AsNoTracking().Select(x => (bool?)x.JpkMergeEntryParts).SingleOrDefaultAsync(ct) ?? true;
        var all = await OrderRows(db.VatRegisterEntries.AsNoTracking().Where(e => e.Register == side && e.Period >= from && e.Period <= to), side, ct);
        return (all, VatJpkOrder.Positions(all, merge));
    }

    // Porcja wierszy w kolejności użytkownika; bez sortowania (albo sortowanie po Lp. JPK) — kolejność pliku JPK.
    public Task<VatEntryTableItem[]> Page(VatEntrySearchRequest value, CancellationToken ct) => Page(value, 1, ct);

    private async Task<VatEntryTableItem[]> Page(VatEntrySearchRequest value, int attempt, CancellationToken ct)
    {
        var side = value.Register;
        var (all, positions) = await Order(value, ct);
        var filtered = Search(value, null);
        var sort = value.Sort ?? [];
        List<int> page;
        if (sort.Length == 0 || sort[0].Column == VatEntryTable.JpkLp)
        {
            var ids = (await filtered.Select(x => x.Entry.Id).ToListAsync(ct)).ToHashSet();
            page = VatJpkOrder.Ordered(all.Where(x => ids.Contains(x.Id)), positions, sort.Length > 0 && sort[0].Descending)
                .Skip(value.Offset).Take(value.Limit).ToList();
        }
        else
        {
            // Lp. JPK na dalszym poziomie sortowania — kolejność miesiąca i daty klucza.
            var expanded = sort.SelectMany(s => s.Column == VatEntryTable.JpkLp
                ? new[] { new TableSort("Period", s.Descending), new TableSort(JpkDate, s.Descending) } : new[] { s }).ToArray();
            page = await TableSorting.Apply(filtered, expanded, Keys(side), UniqueKey).Skip(value.Offset).Take(value.Limit).Select(x => x.Entry.Id).ToListAsync(ct);
        }
        // ADR-109: dane tylko dla pokazywanej porcji. Wiersz wycofany między odczytami — porcja od nowa (krótsza oznaczałaby koniec listy).
        var loaded = await Rows().Where(x => page.Contains(x.Entry.Id)).ToDictionaryAsync(x => x.Entry.Id, ct);
        if (loaded.Count < page.Count && attempt < 3) return await Page(value, attempt + 1, ct);
        List<VatEntryTableRow> rows = [.. page.Where(loaded.ContainsKey).Select(id => loaded[id])];
        var pageIds = rows.Select(x => x.Entry.Id).ToList();
        var amounts = (await db.VatRegisterAmounts.AsNoTracking().Where(a => pageIds.Contains(a.EntryId)).ToListAsync(ct)).ToLookup(a => a.EntryId);
        var markers = (await db.VatRegisterMarkers.AsNoTracking().Where(m => pageIds.Contains(m.EntryId)).ToListAsync(ct)).ToLookup(m => m.EntryId);
        var bases = (await db.VatRegisterEntryBases.AsNoTracking().Where(b => pageIds.Contains(b.EntryId)).ToListAsync(ct)).ToLookup(b => b.EntryId);
        var values = (await OwnFieldService.Read(db, OwnFieldPlaces.VatEntry, [.. pageIds], ct)).ToLookup(x => x.RecordId, x => x.Value);
        return [.. rows.Select(x =>
        {
            var e = x.Entry;
            decimal? Rated(Func<VatRegisterEntryBase, decimal> value) => bases[e.Id].Any() ? VatEntryCalculator.Round(bases[e.Id].Sum(value) * (e.ExchangeRate ?? 1)) : null;
            VatRegisterAmountItem[] own = [.. amounts[e.Id].OrderBy(a => JpkV7Fields.Order(a.Field)).Select(a => new VatRegisterAmountItem(a.Field, a.Amount))];
            return new VatEntryTableItem(e.Id, e.DocumentId, e.Register, e.VatRegisterId, x.RegisterName, e.Period,
                positions.TryGetValue(e.Id, out var p) ? p.Lp : null, e.LineNumber, x.KindSymbol, x.DocumentNumber, e.IssueDate, e.SaleDate, e.ReceivedDate,
                x.CounterpartyName, x.CounterpartyTaxId, e.EventKind, e.ExportToJpk, e.ExclusionReason, e.ManualChangedAtUtc is not null, e.Notes,
                Convert.ToBase64String(e.RowVersion), own,
                [.. markers[e.Id].Select(m => m.Code).Order(StringComparer.Ordinal)], TaxOf(side, own))
            {
                OwnValues = [.. values[e.Id]],
                KsefNumber = x.KsefNumber,
                KsefAssignedAt = x.KsefAssignedAt,
                KsefMarker = e.KsefMarker,
                InternalNumber = x.InternalNumber,
                InvoiceNumber = x.InvoiceNumber,
                DocumentDescription = x.DocumentDescription,
                CurrencyCode = x.CurrencyCode,
                DocumentTotal = x.DocumentTotal,
                CounterpartyCode = x.CounterpartyCode,
                CounterpartyCountry = x.CounterpartyCountry,
                PaymentDueDate = e.PaymentDueDate,
                PaidDate = e.PaidDate,
                RelatedEntryId = e.RelatedEntryId,
                DeductionPercent = e.DeductionPercent,
                ProportionYear = e.ProportionYear,
                ProportionPercent = e.ProportionPercent,
                ReduceNetAmount = e.ReduceNetAmount,
                ExchangeRate = e.ExchangeRate,
                MarginPurchaseValue = e.MarginPurchaseValue,
                MarginNote = e.MarginNote,
                ManualChangedAt = e.ManualChangedAtUtc,
                CreatedAt = e.CreatedAtUtc,
                UpdatedAt = e.UpdatedAtUtc,
                RateNet = Rated(b => b.NetAmount),
                RateVat = Rated(b => b.VatAmount)
            };
        })];
    }

    // Sumy całego wyniku filtrowania (§8). Kwoty bez wierszy FP (§7.10: FP w liczbie wierszy, poza sumami).
    public async Task<VatEntryTotals> Totals(VatEntrySearchRequest value, CancellationToken ct)
    {
        var (_, positions) = await Order(value, ct);
        var ids = await Search(value, null).Select(x => x.Entry.Id).ToListAsync(ct);
        var withFp = await db.VatRegisterMarkers.AsNoTracking().Where(m => m.Code == JpkV7Fields.InvoiceToReceipt && ids.Contains(m.EntryId)).Select(m => m.EntryId).ToListAsync(ct);
        var counted = ids.Except(withFp).ToList();
        var sums = await db.VatRegisterAmounts.AsNoTracking().Where(a => counted.Contains(a.EntryId))
            .GroupBy(a => a.Field).Select(g => new { Field = g.Key, Amount = g.Sum(a => a.Amount) }).ToListAsync(ct);
        VatRegisterAmountItem[] amounts = [.. sums.OrderBy(x => JpkV7Fields.Order(x.Field)).Select(x => new VatRegisterAmountItem(x.Field, x.Amount))];
        var jpkRows = ids.Where(positions.ContainsKey).Select(id => (positions[id].Period, positions[id].Lp)).Distinct().Count();
        var bases = await (from b in db.VatRegisterEntryBases.AsNoTracking()
                           join e in db.VatRegisterEntries.AsNoTracking() on b.EntryId equals e.Id
                           where counted.Contains(e.Id)
                           group b by new { e.Id, e.ExchangeRate } into g
                           select new { g.Key.ExchangeRate, Net = g.Sum(b => b.NetAmount), Vat = g.Sum(b => b.VatAmount) }).ToListAsync(ct);
        return new(ids.Count, jpkRows, amounts, TaxOf(value.Register, amounts))
        {
            RateNet = bases.Sum(b => VatEntryCalculator.Round(b.Net * (b.ExchangeRate ?? 1))),
            RateVat = bases.Sum(b => VatEntryCalculator.Round(b.Vat * (b.ExchangeRate ?? 1)))
        };
    }
}
