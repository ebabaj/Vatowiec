using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// Braki dokumentu „do uzupełnienia” (ADR-092 §4.5).
public sealed class DocumentGapRow
{
    public int Id { get; init; }
    public bool VatCategory { get; init; }
    public bool VatRegister { get; init; }
    public bool AccountingCategory { get; init; }
    public bool Attention { get; init; }
    public bool Differs { get; init; }
}

// Miesiące, w których firma nie rozlicza VAT albo nie prowadzi księgi, i kategorie VAT poza JPK (OSS, ryczałt taksówkowy).
public sealed record DocumentGapSetup(int[] ExemptMonths, int[] LumpSumMonths, int[] NoLedgerMonths, int[] OutsideCategories);

public static partial class DocumentTableQuery
{
    public static async Task<DocumentGapSetup> GapSetup(CompanyDbContext db, CancellationToken ct)
    {
        var years = (await db.TaxYearSettings.AsNoTracking().Select(x => new { x.Year, x.FromMonth, x.IncomeTaxForm, x.VatStatus }).ToListAsync(ct))
            .Select(x => new { Period = x.Year * 100 + x.FromMonth, x.IncomeTaxForm, x.VatStatus }).ToList();
        int[] months = [];
        if (years.Count > 0)
        {
            var (first, last) = (years.Min(x => x.Period), (PolishTime.Today(TimeProvider.System).Year + 1) * 100 + 12);
            if (last >= first) months = [.. Enumerable.Range(0, TablePeriods.Months(first, last)).Select(x => TablePeriods.Shift(first, x))];
        }
        string? Form(int month) => TaxYearSettingRules.EffectiveFor(years, x => x.Period, month)?.IncomeTaxForm;
        var map = await db.VatFaMappings.AsNoTracking().Where(x => x.SchemaVersion == JpkV7Fields.SchemaVersion).Select(x => new { x.VatCategoryId, x.OutsideJpk }).ToListAsync(ct);
        return new([.. months.Where(m => TaxYearSettingRules.EffectiveFor(years.Where(x => x.VatStatus is not null), x => x.Period, m)?.VatStatus == VatStatuses.Exempt)],
            [.. months.Where(m => Form(m) == IncomeTaxForms.LumpSum)],
            [.. months.Where(m => Form(m) is IncomeTaxForms.TaxCard or IncomeTaxForms.Accounts or IncomeTaxForms.None)],
            [.. map.GroupBy(x => x.VatCategoryId).Where(x => x.All(r => r.OutsideJpk)).Select(x => x.Key)]);
    }

    // Jedyna reguła „do uzupełnienia” — filtr listy, żółte komórki i liczby przy miesiącach. Nie liczą się: dokument wewnętrzny bez
    // domyślnego rejestru sprzedaży, miesiąc zwolniony z VAT, kwoty poza JPK, decyzja „rozpatrzono w całości” i dokument już w księdze.
    // Differs — ta sama reguła co VatEntryService.Differs.
    public static IQueryable<DocumentGapRow> Gaps(CompanyDbContext db, DocumentGapSetup setup)
    {
        var (exempt, lumpSum, noLedger, outside) = (setup.ExemptMonths, setup.LumpSumMonths, setup.NoLedgerMonths, setup.OutsideCategories);
        var own = db.VatRegisterEntries.AsNoTracking().Where(e => e.ImportId == null && (e.EventKind == VatEntryEventKind.Regular || e.EventKind == VatEntryEventKind.Correction) &&
            (e.ExclusionReason == null || e.ExclusionReason != VatEntryExclusion.Archive));
        var changed = ChangedAmounts(db, own);
        return from d in db.Documents.AsNoTracking()
               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
               let date = d.IssueDate ?? d.SaleDate ?? d.ReceivedDate
               let month = date == null ? 0 : date.Value.Year * 100 + date.Value.Month
               let side = k.Direction == DocumentDirection.Purchase ? VatRegisterKind.Purchase : VatRegisterKind.Sale
               let vat = (k.Direction != DocumentDirection.Internal || k.DefaultSaleVatRegisterId != null) && !exempt.Contains(month)
               select new DocumentGapRow
               {
                   Id = d.Id,
                   VatCategory = vat && (db.DocumentLines.Any(l => l.DocumentId == d.Id && l.VatCategoryId != null) ? db.DocumentLines.Any(l => l.DocumentId == d.Id && l.VatCategoryId == null) : !db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id)),
                   VatRegister = vat && !db.VatRegisterEntries.Any(e => e.DocumentId == d.Id && e.Register == side) &&
                       !db.VatRegisterCoverage.Any(c => c.DocumentId == d.Id && c.Register == side) &&
                       (d.Attention != null || side == VatRegisterKind.Purchase || !(db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id) || db.DocumentLines.Any(l => l.DocumentId == d.Id && l.VatCategoryId != null)) ||
                        db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id && !outside.Contains(s.VatCategoryId)) ||
                        !db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id) && db.DocumentLines.Any(l => l.DocumentId == d.Id && l.VatCategoryId != null && !outside.Contains(l.VatCategoryId.Value))),
                   AccountingCategory = !noLedger.Contains(month) && !(lumpSum.Contains(month) && k.Direction == DocumentDirection.Purchase) &&
                       !db.KpirEntries.Any(e => e.DocumentId == d.Id) && !db.RevenueEntries.Any(e => e.DocumentId == d.Id) &&
                       (!db.DocumentLines.Any(l => l.DocumentId == d.Id) || db.DocumentLines.Any(l => l.DocumentId == d.Id && l.AccountingCategoryId == null)),
                   Attention = d.Attention != null,
                   Differs = own.Any(e => e.DocumentId == d.Id && (e.IssueDate != d.IssueDate || e.ReceivedDate != d.ReceivedDate)) || changed.Contains(d.Id)
               };
    }

    // Dokumenty, których stopka VAT ma inne kwoty niż ich ewidencja (część reguły Differs). ADR-109: sumy ewidencji i stopki dla dokumentu, strony, kategorii
    // i stawki liczone raz dla całej listy — osobne sumy przy każdym wierszu ewidencji trwały przy 50 000 dokumentów ponad 5 s. Stawka pusta to 0 (identyfikatory są od 1).
    private static IQueryable<int> ChangedAmounts(CompanyDbContext db, IQueryable<VatRegisterEntry> own)
    {
        var entries = own.Join(db.VatRegisterEntryBases.AsNoTracking(), e => e.Id, b => b.EntryId,
                (e, b) => new { e.DocumentId, e.Register, b.VatCategoryId, Rate = b.VatRateId ?? 0, b.NetAmount, b.VatAmount })
            .GroupBy(x => new { x.DocumentId, x.Register, x.VatCategoryId, x.Rate })
            .Select(g => new { g.Key.DocumentId, g.Key.VatCategoryId, g.Key.Rate, Net = g.Sum(x => x.NetAmount), Vat = g.Sum(x => x.VatAmount) });
        var summaries = db.DocumentVatSummaries.AsNoTracking().Select(s => new { s.DocumentId, s.VatCategoryId, Rate = s.VatRateId ?? 0, s.NetAmount, s.VatAmount })
            .GroupBy(x => new { x.DocumentId, x.VatCategoryId, x.Rate })
            .Select(g => new
            {
                Found = (int?)g.Key.DocumentId,
                g.Key.DocumentId,
                g.Key.VatCategoryId,
                g.Key.Rate,
                Net = g.Sum(x => x.NetAmount),
                Vat = g.Sum(x => x.VatAmount),
                NoNet = g.Count(x => x.NetAmount == null),
                NoVat = g.Count(x => x.VatAmount == null)
            });
        return from e in entries
               join s in summaries on new { e.DocumentId, e.VatCategoryId, e.Rate } equals new { s.DocumentId, s.VatCategoryId, s.Rate } into found
               from s in found.DefaultIfEmpty()
               where s.Found == null
                   ? !db.DocumentLines.Any(l => l.DocumentId == e.DocumentId && l.VatCategoryId == e.VatCategoryId && (l.VatRateId ?? 0) == e.Rate)
                   : s.NoNet == 0 && s.Net != e.Net || s.NoVat == 0 && s.Vat != e.Vat
               select e.DocumentId;
    }

    public static IQueryable<int> Incomplete(CompanyDbContext db, DocumentGapSetup setup) =>
        Gaps(db, setup).Where(x => x.VatCategory || x.VatRegister || x.AccountingCategory || x.Attention || x.Differs).Select(x => x.Id);

    // Kryteria listy z ograniczeniem „do uzupełnienia”; null — złe kryteria.
    public static async Task<(IQueryable<DocumentTableRow> Rows, LambdaExpression[] Leading)?> Search(CompanyDbContext db, DocumentSearchRequest value,
        string? skipFilter, OwnField[]? own, CancellationToken ct)
    {
        if (Search(db, value, skipFilter, own) is not { } table) return null;
        if (!value.OnlyIncomplete) return table;
        var incomplete = Incomplete(db, await GapSetup(db, ct));
        return (table.Rows.Where(x => incomplete.Contains(x.Document.Id)), table.Leading);
    }

    private sealed class DatedDocument { public int Id { get; init; } public DateOnly? Date { get; init; } }

    // Liczby przy zakładkach miesięcy (§3.4) według daty podziału listy; dokumenty bez tej daty — Period null.
    public static async Task<DocumentMonthCount[]?> Months(CompanyDbContext db, DocumentMonthsRequest? request, CancellationToken ct)
    {
        if (request is null || !TablePeriods.Valid(new TablePeriod(request.DateKind, request.From, request.To))) return null;
        var (first, next) = (TablePeriods.First(request.From), TablePeriods.Next(request.To));
        var date = PeriodDate(request.DateKind);
        var row = date.Parameters[0];
        var dated = Rows(db).Select(Expression.Lambda<Func<DocumentTableRow, DatedDocument>>(Expression.MemberInit(Expression.New(typeof(DatedDocument)),
            Expression.Bind(typeof(DatedDocument).GetProperty(nameof(DatedDocument.Id))!, Expression.Property(Expression.Property(row, nameof(DocumentTableRow.Document)), nameof(Document.Id))),
            Expression.Bind(typeof(DatedDocument).GetProperty(nameof(DatedDocument.Date))!, date.Body)), row));
        var range = dated.Where(x => x.Date == null || x.Date >= first && x.Date < next);
        var incomplete = Incomplete(db, await GapSetup(db, ct));
        var all = await range.GroupBy(x => x.Date == null ? 0 : x.Date.Value.Year * 100 + x.Date.Value.Month).Select(x => new { x.Key, Count = x.Count() }).ToListAsync(ct);
        var open = await range.Where(x => incomplete.Contains(x.Id)).GroupBy(x => x.Date == null ? 0 : x.Date.Value.Year * 100 + x.Date.Value.Month)
            .Select(x => new { x.Key, Count = x.Count() }).ToDictionaryAsync(x => x.Key, x => x.Count, ct);
        return [.. all.OrderBy(x => x.Key).Select(x => new DocumentMonthCount(x.Key == 0 ? null : x.Key, x.Count, open.GetValueOrDefault(x.Key)))];
    }

    // Wiersze listy: dane z zapytania, a dla pokazywanej porcji także identyfikatory wartości, powód blokady ewidencji i braki.
    // Jeden wiersz listy (po zmianie dokumentu, jego ewidencji albo księgi); null — nie ma takiego dokumentu.
    public static async Task<DocumentListItem?> Item(CompanyDbContext db, int documentId, CancellationToken ct) =>
        (await Items(db, await Rows(db).Where(x => x.Document.Id == documentId).ToListAsync(ct), ct)).SingleOrDefault();

    // ADR-109: najpierw same numery dokumentów porcji (kryteria, porządek, Skip/Take), dopiero potem ich dane. Zapytanie z danymi liczyło
    // kilkadziesiąt podzapytań dla każdego dokumentu roku, a nie dla pokazywanych stu.
    public static async Task<DocumentListItem[]> Items(CompanyDbContext db, IQueryable<DocumentTableRow> query, CancellationToken ct)
    {
        for (var attempt = 1; ; attempt++)
        {
            var ids = await query.Select(x => x.Document.Id).ToListAsync(ct);
            if (ids.Count == 0) return [];
            var found = await Rows(db).Where(x => ids.Contains(x.Document.Id)).ToDictionaryAsync(x => x.Document.Id, ct);
            // Dokument usunięty między odczytami: porcja od nowa, bo krótsza oznaczałaby dla programu koniec listy.
            if (found.Count < ids.Count && attempt < 3) continue;
            return await Items(db, [.. ids.Where(found.ContainsKey).Select(id => found[id])], ct);
        }
    }

    private static async Task<DocumentListItem[]> Items(CompanyDbContext db, List<DocumentTableRow> rows, CancellationToken ct)
    {
        if (rows.Count == 0) return [];
        var ids = rows.Select(x => x.Document.Id).ToList();
        var lines = (await db.DocumentLines.AsNoTracking().Where(x => ids.Contains(x.DocumentId))
            .Select(x => new { x.DocumentId, x.VatCategoryId, x.AccountingCategoryId, x.VatRateId }).Distinct().ToListAsync(ct)).ToLookup(x => x.DocumentId);
        var summaries = (await db.DocumentVatSummaries.AsNoTracking().Where(x => ids.Contains(x.DocumentId))
            .Select(x => new { x.DocumentId, x.VatCategoryId, x.VatRateId }).Distinct().ToListAsync(ct)).ToLookup(x => x.DocumentId);
        var entries = (await db.VatRegisterEntries.AsNoTracking().Where(x => ids.Contains(x.DocumentId)).ToListAsync(ct)).ToLookup(x => x.DocumentId);
        var gaps = await Gaps(db, await GapSetup(db, ct)).Where(x => ids.Contains(x.Id)).ToDictionaryAsync(x => x.Id, ct);
        var values = (await OwnFieldService.Read(db, OwnFieldPlaces.Document, [.. ids], ct)).ToLookup(x => x.RecordId, x => x.Value);
        return [.. rows.Select(x =>
        {
            var d = x.Document;
            var own = lines[d.Id].ToList();
            var categories = DocumentFieldEdits.Join(own.Any(l => l.VatCategoryId is not null) ? own.Select(l => l.VatCategoryId) : summaries[d.Id].Select(s => (int?)s.VatCategoryId));
            var rates = DocumentFieldEdits.Join(own.Any(l => l.VatRateId is not null) ? own.Select(l => l.VatRateId) : summaries[d.Id].Select(s => s.VatRateId));
            var accounting = DocumentFieldEdits.Join(own.Select(l => l.AccountingCategoryId));
            var stored = entries[d.Id].ToList();
            var side = VatEntryService.MainSide(x.Direction, stored);
            var main = stored.Where(e => e.Register == side).ToList();
            var gap = gaps.GetValueOrDefault(d.Id);
            return new DocumentListItem(d.Id, d.DocumentKindId, x.Symbol, x.Direction, d.Number, d.InternalNumber, d.IssueDate, d.ReceivedDate, d.CurrencyCode,
                d.TotalAmount, d.KsefNumber, d.Description, x.CounterpartyId, x.CounterpartyName, Convert.ToBase64String(d.RowVersion), d.SaleDate)
            {
                KindName = x.KindName,
                DirectionName = x.DirectionName,
                IssuePlace = d.IssuePlace,
                PeriodFrom = d.PeriodFrom,
                PeriodTo = d.PeriodTo,
                KsefAssignedAt = d.KsefAssignedAt,
                Notes = d.Notes,
                NetTotal = x.NetTotal,
                VatTotal = x.VatTotal,
                VatTotalPln = x.VatTotalPln,
                RateVat = x.RateVat,
                RateIncome = x.RateIncome,
                GrossPln = x.GrossPln,
                KsefSubmission = x.KsefSubmission,
                InVatRegister = x.InVatRegister,
                InLedger = x.InLedger,
                CounterpartyCode = x.CounterpartyCode,
                CounterpartyTaxId = x.CounterpartyTaxId,
                CounterpartyCountry = x.CounterpartyCountry,
                CounterpartyStreet = x.CounterpartyStreet,
                CounterpartyBuildingNo = x.CounterpartyBuildingNo,
                CounterpartyApartmentNo = x.CounterpartyApartmentNo,
                CounterpartyPostalCode = x.CounterpartyPostalCode,
                CounterpartyCity = x.CounterpartyCity,
                LineCount = x.LineCount,
                FirstLineName = x.FirstLineName,
                FirstLineQuantity = x.FirstLineQuantity,
                FirstLineUnit = x.FirstLineUnit,
                FirstLineUnitPriceNet = x.FirstLineUnitPriceNet,
                FirstLineUnitPriceGross = x.FirstLineUnitPriceGross,
                FirstLineNetAmount = x.FirstLineNetAmount,
                FirstLineVatRate = x.FirstLineVatRate,
                CreatedAtUtc = d.CreatedAtUtc,
                UpdatedAtUtc = d.UpdatedAtUtc,
                Attention = d.Attention,
                VatRate = Text(x.VatRate, rates),
                VatRateIds = rates,
                VatCategory = Text(x.VatCategory, categories),
                VatCategoryIds = categories,
                VatRegister = Text(x.VatRegister, DocumentFieldEdits.Join(main.Select(e => (int?)e.VatRegisterId))),
                VatRegisterIds = DocumentFieldEdits.Join(main.Select(e => (int?)e.VatRegisterId)),
                VatPeriod = x.VatPeriod,
                VatPeriods = DocumentFieldEdits.Join(main.Select(e => (int?)e.Period)),
                AccountingCategory = Text(x.AccountingCategory, accounting),
                AccountingCategoryIds = accounting,
                PaymentMethodName = x.PaymentMethodName,
                PaymentMethodCode = x.PaymentMethodCode,
                PaymentDueDate = x.PaymentDueDate,
                PaidDate = x.PaidDate,
                OwnValues = [.. values[d.Id]],
                VatLock = VatEntryService.LockReason(stored, side),
                Gaps = gap is null ? [] : [.. new[]
                {
                    gap.VatCategory ? DocumentGaps.VatCategory : null, gap.VatRegister ? DocumentGaps.VatRegister : null,
                    gap.AccountingCategory ? DocumentGaps.AccountingCategory : null, gap.Attention ? DocumentGaps.Attention : null,
                    gap.Differs ? DocumentGaps.VatDiffers : null
                }.OfType<string>()]
            };
        })];
    }

    // „różne (2)” zamiast samego „różne”, po którym lista sortuje i filtruje.
    private static string? Text(string? name, string? ids) => ids?.Contains(',') == true ? $"{Various} ({ids.Split(',').Length})" : name;
    public const string Various = "różne";
}
