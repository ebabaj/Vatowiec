using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class DocumentTableRow
{
    public Document Document { get; init; } = null!;
    public string Symbol { get; init; } = "";
    public string Direction { get; init; } = "";
    public int? CounterpartyId { get; init; }
    public string? CounterpartyName { get; init; }
    // ADR-079 §9: dodatkowe kolumny listy (EF liczy tylko te, których zapytanie używa).
    public string? KindName { get; init; }
    public string DirectionName { get; init; } = "";
    public decimal? NetTotal { get; init; }
    public decimal? VatTotal { get; init; }
    public decimal? VatTotalPln { get; init; }
    // ADR-095 §3.8: kurs do VAT i do podatku dochodowego (jak DocumentRates.Shown) i wartość brutto w złotych.
    public decimal? RateVat { get; init; }
    public decimal? RateIncome { get; init; }
    public decimal? GrossPln { get; init; }
    public string? KsefSubmission { get; init; }
    public bool InVatRegister { get; init; }
    // ADR-092 §11.14: wpis w księdze przychodów i rozchodów albo w ewidencji przychodów (ryczałt).
    public bool InLedger { get; init; }
    public string? CounterpartyCode { get; init; }
    public string? CounterpartyTaxId { get; init; }
    public string? CounterpartyCountry { get; init; }
    public string? CounterpartyStreet { get; init; }
    public string? CounterpartyBuildingNo { get; init; }
    public string? CounterpartyApartmentNo { get; init; }
    public string? CounterpartyPostalCode { get; init; }
    public string? CounterpartyCity { get; init; }
    public int LineCount { get; init; }
    public string? FirstLineName { get; init; }
    public decimal? FirstLineQuantity { get; init; }
    public string? FirstLineUnit { get; init; }
    public decimal? FirstLineUnitPriceNet { get; init; }
    public decimal? FirstLineUnitPriceGross { get; init; }
    public decimal? FirstLineNetAmount { get; init; }
    public string? FirstLineVatRate { get; init; }
    // ADR-092 §4.1: kategorie, rejestr i miesiąc ewidencji (kilka wartości — „różne”, miesiąc najwcześniejszy), forma i termin płatności.
    public string? VatCategory { get; init; }
    public string? VatRate { get; init; }
    public string? VatRegister { get; init; }
    public int? VatPeriod { get; init; }
    public string? AccountingCategory { get; init; }
    public string? PaymentMethodCode { get; init; }
    public string? PaymentMethodName { get; init; }
    public DateOnly? PaymentDueDate { get; init; }
    public DateOnly? PaidDate { get; init; }
}

// ADR-057 krok 5: tabela dokumentów — klucze kolumn TableCatalog.Documents i podział na miesiące.
public static partial class DocumentTableQuery
{
    // Kontrahent na liście: nabywca dla sprzedaży, sprzedawca dla zakupu; nazwa i adres rejestrowy na dzień wystawienia
    // (ADR-050; dokument bez daty — na dziś), wybór adresu jak ContractorHistory.AddressOn.
    public static IQueryable<DocumentTableRow> Rows(CompanyDbContext db)
    {
        var today = PolishTime.Today(TimeProvider.System);
        var always = ContractorName.Always;
        IQueryable<DocumentExchangeRate> Rates(string code) => db.DocumentExchangeRates.AsNoTracking()
            .Where(x => x.DocumentPaymentId == null && x.Rate != null && db.ExchangeRateKinds.Any(t => t.Id == x.ExchangeRateKindId && t.Code == code));
        var (vatRates, incomeRates) = (Rates(DocumentRateKinds.Document), Rates(DocumentRateKinds.Income));
        var (advanceRates, lineRates) = (Rates(DocumentRateKinds.Advance), Rates(DocumentRateKinds.Line));
        return from d in db.Documents.AsNoTracking()
               join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
               let day = d.IssueDate ?? today
               // ADR-109: kontrahent i jego nazwa jako OUTER APPLY (Take(1).DefaultIfEmpty) — kolumna, po której SQL Server szuka w indeksie. Zagnieżdżone
               // podzapytanie liczyło się od nowa przy każdej kolumnie, a kartotekę kontrahentów przeglądało w całości dla każdego dokumentu.
               from party in (from p in db.DocumentParties
                              join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                              where p.DocumentId == d.Id && k.Direction != "Internal" && r.Code == (k.Direction == "Purchase" ? "Seller" : "Buyer")
                              orderby p.Id
                              select (int?)p.ContractorId).Take(1).DefaultIfEmpty()
               from partyName in db.ContractorNames.Where(n => n.ContractorId == party)
                   .OrderBy(n => n.ValidFrom <= day ? 0 : 1).ThenByDescending(n => n.ValidFrom <= day ? n.ValidFrom : always).ThenBy(n => n.ValidFrom)
                   .Select(n => n.Name).Take(1).DefaultIfEmpty()
               let contractor = db.Contractors.AsNoTracking().FirstOrDefault(c => c.Id == party)
               let address = db.ContractorAddresses.AsNoTracking()
                   .Where(a => a.ContractorId == party && a.AddressTypeId == 1)
                   .OrderBy(a => (a.ValidFrom ?? always) <= day ? 0 : 1)
                   .ThenByDescending(a => (a.ValidFrom ?? always) <= day ? a.ValidFrom ?? always : always)
                   .ThenBy(a => a.ValidFrom ?? always)
                   .ThenByDescending(a => a.IsActive).ThenByDescending(a => a.IsDefault).ThenBy(a => a.Id)
                   .FirstOrDefault()
               let line = db.DocumentLines.AsNoTracking().Where(l => l.DocumentId == d.Id && !l.IsBeforeCorrection)
                   .OrderBy(l => l.LineNumber == null ? 1 : 0).ThenBy(l => l.LineNumber).ThenBy(l => l.Id).FirstOrDefault()
               // §11.19: bez podsumowania VAT — kwoty jedynej pozycji (DocumentListAmounts.Current).
               let only = db.DocumentLines.Where(l => l.DocumentId == d.Id).Count() == 1
               // Strona ewidencji pokazywana na liście — jak VatEntryService.MainSide.
               let side = k.Direction == "Purchase" || k.Direction == "Internal" && !db.VatRegisterEntries.Any(o => o.DocumentId == d.Id && o.Register == "Sale") ? "Purchase" : "Sale"
               // Pierwsza i ostatnia kategoria, stawka i rejestr (różne — „różne”) jako jeden wiersz OUTER APPLY: sortowanie po takiej kolumnie używa ich kilka razy.
               from span in db.DocumentKinds.Where(x => x.Id == d.DocumentKindId).Select(x => new
               {
                   VatFirst = db.DocumentLines.Where(l => l.DocumentId == d.Id).Min(l => l.VatCategoryId) ?? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Min(s => (int?)s.VatCategoryId),
                   VatLast = db.DocumentLines.Where(l => l.DocumentId == d.Id).Max(l => l.VatCategoryId) ?? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Max(s => (int?)s.VatCategoryId),
                   BookFirst = db.DocumentLines.Where(l => l.DocumentId == d.Id).Min(l => l.AccountingCategoryId),
                   BookLast = db.DocumentLines.Where(l => l.DocumentId == d.Id).Max(l => l.AccountingCategoryId),
                   RateFirst = db.DocumentLines.Where(l => l.DocumentId == d.Id).Min(l => l.VatRateId) ?? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Min(s => s.VatRateId),
                   RateLast = db.DocumentLines.Where(l => l.DocumentId == d.Id).Max(l => l.VatRateId) ?? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Max(s => s.VatRateId),
                   RegisterFirst = db.VatRegisterEntries.Where(e => e.DocumentId == d.Id && e.Register == side).Min(e => (int?)e.VatRegisterId),
                   RegisterLast = db.VatRegisterEntries.Where(e => e.DocumentId == d.Id && e.Register == side).Max(e => (int?)e.VatRegisterId)
               }).Take(1).DefaultIfEmpty()
               let method = db.DocumentPayments.Where(p => p.DocumentId == d.Id && p.PaymentMethodCode != null)
                   .OrderBy(p => p.PaymentKind == DocumentPaymentKind.Due ? 0 : p.PaymentKind == DocumentPaymentKind.Method ? 1 : 2).ThenBy(p => p.Id).Select(p => p.PaymentMethodCode).FirstOrDefault()
               let foreign = d.CurrencyCode != null && d.CurrencyCode != "PLN"
               let rateVat = !foreign ? null
                   : vatRates.Where(x => x.DocumentId == d.Id && x.DocumentLineId == null).OrderBy(x => x.Id).Select(x => x.Rate).FirstOrDefault()
                   ?? advanceRates.Where(x => x.DocumentId == d.Id && x.DocumentLineId == null).OrderBy(x => x.Id).Select(x => x.Rate).FirstOrDefault()
                   ?? (lineRates.Where(x => x.DocumentId == d.Id && x.DocumentLineId != null).Min(x => x.Rate) == lineRates.Where(x => x.DocumentId == d.Id && x.DocumentLineId != null).Max(x => x.Rate)
                       ? lineRates.Where(x => x.DocumentId == d.Id && x.DocumentLineId != null).Min(x => x.Rate) : null)
               let rateIncome = !foreign ? null
                   : incomeRates.Where(x => x.DocumentId == d.Id && x.DocumentLineId == null).OrderBy(x => x.Id).Select(x => x.Rate).FirstOrDefault()
               let submission = db.KsefSubmissions.Where(s => s.DocumentId == d.Id).OrderByDescending(s => s.Id).FirstOrDefault()
               select new DocumentTableRow
               {
                   // Te same opisy co KsefText.Submission — tu w SQL, żeby działały sortowanie i filtr.
                   KsefSubmission = submission == null ? null : (submission.Status == "Ready" ? "czeka na wysłanie" : submission.Status == "Sending" ? "wysyłanie — czekamy na potwierdzenie"
                       : submission.Status == "Sent" ? "wysłana — KSeF sprawdza" : submission.Status == "Accepted" ? "przyjęta" : submission.Status == "Rejected" ? "odrzucona"
                       : submission.Status == "Failed" ? "nie wysłano" : "zakończona przez użytkownika") +
                       (submission.Environment == "Test" ? " — środowisko testowe (TEST)" : submission.Environment == "Demo" ? " — środowisko przedprodukcyjne (DEMO)" : ""),
                   Document = d,
                   Symbol = k.Symbol,
                   Direction = k.Direction,
                   CounterpartyId = party,
                   CounterpartyName = partyName,
                   KindName = k.Name,
                   DirectionName = k.Direction == "Sale" ? "Sprzedaż" : k.Direction == "Purchase" ? "Zakup" : "Wewnętrzny",
                   // Dokument bez podsumowania VAT i bez kwot jedynej pozycji — puste, nie 0.
                   NetTotal = db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.NetAmount) : only ? line!.NetAmount ?? line.GrossAmount - line.VatAmount : null,
                   VatTotal = db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.VatAmount) : only ? line!.VatAmount : null,
                   VatTotalPln = db.DocumentVatSummaries.Any(s => s.DocumentId == d.Id) ? db.DocumentVatSummaries.Where(s => s.DocumentId == d.Id).Sum(s => s.VatAmountPLN) : null,
                   RateVat = rateVat,
                   RateIncome = rateIncome,
                   GrossPln = d.CurrencyCode == null ? null : !foreign ? d.TotalAmount : (decimal?)Math.Round((d.TotalAmount * (rateVat ?? rateIncome))!.Value, 2),
                   InVatRegister = db.VatRegisterEntries.Any(e => e.DocumentId == d.Id),
                   InLedger = db.KpirEntries.Any(e => e.DocumentId == d.Id) || db.RevenueEntries.Any(e => e.DocumentId == d.Id),
                   CounterpartyCode = contractor!.Code,
                   CounterpartyTaxId = db.DocumentPartyNumbers.Any(n => n.DocumentId == d.Id && n.ContractorId == party)
                       ? db.DocumentPartyNumbers.Where(n => n.DocumentId == d.Id && n.ContractorId == party).Select(n => n.TaxId).FirstOrDefault() : contractor.TaxId,
                   CounterpartyCountry = contractor.CountryCode,
                   CounterpartyStreet = address!.Street,
                   CounterpartyBuildingNo = address.BuildingNo,
                   CounterpartyApartmentNo = address.ApartmentNo,
                   CounterpartyPostalCode = address.PostalCode,
                   CounterpartyCity = address.City,
                   LineCount = db.DocumentLines.Count(l => l.DocumentId == d.Id && !l.IsBeforeCorrection),
                   FirstLineName = line!.Name,
                   FirstLineQuantity = line.Quantity,
                   FirstLineUnit = line.Unit,
                   FirstLineUnitPriceNet = line.UnitPriceNet,
                   FirstLineUnitPriceGross = line.UnitPriceGross,
                   FirstLineNetAmount = line.NetAmount,
                   FirstLineVatRate = db.VatRates.Where(v => v.Id == line.VatRateId).Select(v => v.Code).FirstOrDefault(),
                   VatRate = span.RateFirst != span.RateLast ? Various : db.VatRates.Where(v => v.Id == span.RateFirst).Select(v => v.Code).FirstOrDefault(),
                   VatCategory = span.VatFirst != span.VatLast ? Various : db.VatCategories.Where(c => c.Id == span.VatFirst).Select(c => c.Name ?? EF.Functions.Collate(c.Code, "DATABASE_DEFAULT")).FirstOrDefault(),
                   VatRegister = span.RegisterFirst != span.RegisterLast ? Various : db.VatRegisters.Where(r => r.Id == span.RegisterFirst).Select(r => r.Name ?? EF.Functions.Collate(r.Code, "DATABASE_DEFAULT")).FirstOrDefault(),
                   VatPeriod = db.VatRegisterEntries.Where(e => e.DocumentId == d.Id && e.Register == side).Min(e => (int?)e.Period),
                   AccountingCategory = span.BookFirst != span.BookLast ? Various : db.AccountingCategories.Where(c => c.Id == span.BookFirst).Select(c => c.Name ?? EF.Functions.Collate(c.Code, "DATABASE_DEFAULT")).FirstOrDefault(),
                   PaymentMethodCode = method,
                   PaymentMethodName = db.PaymentMethods.Where(m => m.Code == method).Select(m => m.Name).FirstOrDefault(),
                   PaymentDueDate = db.DocumentPayments.Where(p => p.DocumentId == d.Id && p.PaymentKind == DocumentPaymentKind.Due)
                       .OrderBy(p => p.Id).Select(p => p.Date).FirstOrDefault(),
                   PaidDate = db.DocumentPayments.Where(p => p.DocumentId == d.Id && p.PaymentKind == DocumentPaymentKind.Paid).Max(p => p.Date)
               };
    }

    // Kryteria listy i autofiltru: wiersze oraz klucze porządku przed sortowaniem użytkownika.
    // skipFilter — kolumna, dla której liczymy listę wartości (bez jej własnego filtra). null — złe kryteria.
    public static (IQueryable<DocumentTableRow> Rows, LambdaExpression[] Leading)? Search(CompanyDbContext db,
        DocumentSearchRequest value, string? skipFilter, OwnField[]? own = null)
    {
        var columns = Columns(own);
        if (value.Offset is < 0 or > 1_000_000 || value.Limit is < 1 or > 201 || value.Text?.Length > 256 ||
            value.Direction is not null && !DocumentValidation.Directions.Contains(value.Direction) ||
            !TablePeriods.Valid(value.Period) || !TableSorts.Valid(value.Sort, columns.Select(c => c.Id)) || !TableFilters.Valid(value.Filters, columns))
            return null;
        var query = Rows(db);
        if (value.DocumentKindId is { } kind) query = query.Where(x => x.Document.DocumentKindId == kind);
        if (value.Direction is { } direction) query = query.Where(x => x.Direction == direction);
        if (value.ContractorId is { } contractor)
            query = query.Where(x => x.Document.AuthorContractorId == contractor || db.DocumentParties.Any(p => p.DocumentId == x.Document.Id && p.ContractorId == contractor));
        if (value.ProductId is { } product) query = query.Where(x => db.DocumentLines.Any(l => l.DocumentId == x.Document.Id && l.ProductId == product));
        if (value.IssueDateFrom is { } from) query = query.Where(x => x.Document.IssueDate >= from);
        if (value.IssueDateTo is { } to) query = query.Where(x => x.Document.IssueDate <= to);
        if (!string.IsNullOrWhiteSpace(value.Text))
        {
            var text = value.Text.Trim();
            // ADR-089 §12: także tekstowe pola własne dokumentu i jego pozycji.
            var lines = OwnFieldRecords.Matching(db, OwnFieldPlaces.DocumentLine, OwnFieldRecords.TextNames(own, OwnFieldPlaces.DocumentLine), text);
            var extra = OwnFieldRecords.Matching(db, OwnFieldPlaces.Document, OwnFieldRecords.TextNames(own, OwnFieldPlaces.Document), text)
                .Union(db.DocumentLines.Where(l => lines.Contains(l.Id)).Select(l => l.DocumentId));
            query = query.Where(x => x.Document.Number!.Contains(text) || x.Document.InternalNumber!.Contains(text) ||
                x.Document.KsefNumber!.Contains(text) || x.Document.Description!.Contains(text) || extra.Contains(x.Document.Id));
        }
        query = TableFiltering.Apply(query, value.Filters?.Where(f => f.Column != skipFilter).ToArray(), Keys(db, own));
        if (value.Period is not { } period) return (query, []);
        var (rows, undated, date) = InPeriod(query, period);
        // Bez sortowania użytkownika: po dacie podziału rosnąco (jak w rejestrze); bez daty — zawsze na górze.
        return (rows, (value.Sort ?? []).Length == 0 ? [undated, date] : [undated]);
    }

    public static TableColumn[] Columns(OwnField[]? own) => OwnColumns.With(TableCatalog.Documents, own).Columns;

    // Klucze kolumn listy razem z polami własnymi dokumentu.
    public static Func<string, LambdaExpression> Keys(CompanyDbContext db, OwnField[]? own) =>
        OwnFieldRecords.Keys<DocumentTableRow>(db, OwnFieldPlaces.Document, x => x.Document.Id, Columns(own), SortKey);

    public static LambdaExpression SortKey(string id) => id switch
    {
        "KindSymbol" => Key(x => x.Symbol),
        "Number" => Key(x => x.Document.Number),
        "InternalNumber" => Key(x => x.Document.InternalNumber),
        "IssueDate" => Key(x => x.Document.IssueDate),
        "SaleDate" => Key(x => x.Document.SaleDate),
        "ReceivedDate" => Key(x => x.Document.ReceivedDate),
        "CounterpartyName" => Key(x => x.CounterpartyName),
        "TotalAmount" => Key(x => x.Document.TotalAmount),
        "CurrencyCode" => Key(x => x.Document.CurrencyCode),
        "KsefNumber" => Key(x => x.Document.KsefNumber),
        "Description" => Key(x => x.Document.Description),
        "KindName" => Key(x => x.KindName),
        "DirectionName" => Key(x => x.DirectionName),
        "IssuePlace" => Key(x => x.Document.IssuePlace),
        "PeriodFrom" => Key(x => x.Document.PeriodFrom),
        "PeriodTo" => Key(x => x.Document.PeriodTo),
        "KsefAssignedAt" => Key(x => x.Document.KsefAssignedAt),
        "Notes" => Key(x => x.Document.Notes),
        "NetTotal" => Key(x => x.NetTotal),
        "VatTotal" => Key(x => x.VatTotal),
        "VatTotalPln" => Key(x => x.VatTotalPln),
        DocumentFields.RateVat => Key(x => x.RateVat),
        DocumentFields.RateIncome => Key(x => x.RateIncome),
        "GrossPln" => Key(x => x.GrossPln),
        "KsefSubmission" => Key(x => x.KsefSubmission),
        "InVatRegister" => Key(x => x.InVatRegister),
        "InLedger" => Key(x => x.InLedger),
        "CounterpartyCode" => Key(x => x.CounterpartyCode),
        "CounterpartyTaxId" => Key(x => x.CounterpartyTaxId),
        "CounterpartyCountry" => Key(x => x.CounterpartyCountry),
        "CounterpartyStreet" => Key(x => x.CounterpartyStreet),
        "CounterpartyBuildingNo" => Key(x => x.CounterpartyBuildingNo),
        "CounterpartyApartmentNo" => Key(x => x.CounterpartyApartmentNo),
        "CounterpartyPostalCode" => Key(x => x.CounterpartyPostalCode),
        "CounterpartyCity" => Key(x => x.CounterpartyCity),
        "LineCount" => Key(x => x.LineCount),
        "FirstLineName" or DocumentFields.ItemName => Key(x => x.FirstLineName),
        "FirstLineQuantity" => Key(x => x.FirstLineQuantity),
        "FirstLineUnit" => Key(x => x.FirstLineUnit),
        "FirstLineUnitPriceNet" => Key(x => x.FirstLineUnitPriceNet),
        "FirstLineUnitPriceGross" => Key(x => x.FirstLineUnitPriceGross),
        "FirstLineNetAmount" => Key(x => x.FirstLineNetAmount),
        "FirstLineVatRate" => Key(x => x.FirstLineVatRate),
        "CreatedAtUtc" => Key(x => x.Document.CreatedAtUtc),
        "UpdatedAtUtc" => Key(x => x.Document.UpdatedAtUtc),
        "Attention" => Key(x => x.Document.Attention),
        DocumentFields.VatRate => Key(x => x.VatRate),
        DocumentFields.VatCategory => Key(x => x.VatCategory),
        DocumentFields.VatRegister => Key(x => x.VatRegister),
        DocumentFields.VatPeriod => Key(x => x.VatPeriod),
        DocumentFields.AccountingCategory => Key(x => x.AccountingCategory),
        DocumentFields.PaymentMethod => Key(x => x.PaymentMethodName),
        DocumentFields.PaymentDue => Key(x => x.PaymentDueDate),
        DocumentFields.PaidDate => Key(x => x.PaidDate),
        _ => throw new ArgumentException("Nieznana kolumna tabeli dokumentów.")
    };
    public static readonly LambdaExpression UniqueKey = Key(x => x.Document.Id);

    // Data podziału: wystawienia, operacji (brak → wystawienia) albo wpływu. Wpływ (ADR-092 §11.25): sprzedaż — zawsze data wystawienia, zakup z KSeF — data nadania
    // numeru KSeF, zakup bez niej — data otrzymania, a bez niej data wystawienia. To tylko podział listy; dokumentu nie zmienia.
    public static Expression<Func<DocumentTableRow, DateOnly?>> PeriodDate(string kind) => kind switch
    {
        TablePeriods.Issue => x => x.Document.IssueDate,
        TablePeriods.Operation => x => x.Document.SaleDate ?? x.Document.IssueDate,
        TablePeriods.Received => x => x.Direction != DocumentDirection.Purchase ? x.Document.IssueDate
            : x.Document.KsefNumber != null && x.Document.KsefNumber != "" && x.Document.KsefAssignedAt != null
                ? DateOnly.FromDateTime(EF.Functions.AtTimeZone(x.Document.KsefAssignedAt.Value, PolishTime.WindowsId).Date)
            : x.Document.ReceivedDate ?? x.Document.IssueDate,
        _ => throw new ArgumentException("Nieznany rodzaj daty.")
    };

    // Wiersze z okresu i bez wybranej daty; zwraca też klucze porządku: najpierw bez daty, potem data.
    public static (IQueryable<DocumentTableRow> Rows, LambdaExpression Undated, LambdaExpression Date) InPeriod(IQueryable<DocumentTableRow> rows, TablePeriod period)
    {
        var date = PeriodDate(period.DateKind);
        var (first, next) = (TablePeriods.First(period.From), TablePeriods.Next(period.To));
        Expression<Func<DateOnly?, bool>> inside = d => d == null || d >= first && d < next;
        var parameter = date.Parameters[0];
        var body = new Substitute(inside.Parameters[0], date.Body).Visit(inside.Body)!;
        Expression<Func<DateOnly?, int>> undated = d => d == null ? 0 : 1;
        var undatedBody = new Substitute(undated.Parameters[0], date.Body).Visit(undated.Body)!;
        return (rows.Where(Expression.Lambda<Func<DocumentTableRow, bool>>(body, parameter)),
            Expression.Lambda<Func<DocumentTableRow, int>>(undatedBody, parameter), date);
    }

    private static LambdaExpression Key<TKey>(Expression<Func<DocumentTableRow, TKey>> key) => key;

    private sealed class Substitute(ParameterExpression from, Expression to) : ExpressionVisitor
    { protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node); }
}

// ADR-057 krok 5: skrzynka KSeF — klucze kolumn TableCatalog.KsefInvoices i podział na miesiące.
// Faktura w metadanych KSeF nie ma daty operacji: „data operacji” = data wystawienia; wpływ — czas polski.
public static class KsefTableQuery
{
    public static (IQueryable<KsefInvoice> Rows, LambdaExpression[] Leading)? Search(CompanyDbContext db,
        KsefInvoiceSearchRequest value, string? skipFilter)
    {
        var columns = TableCatalog.KsefInvoices.Columns;
        if (value.Role is not (KsefRoles.Seller or KsefRoles.Buyer) || value.Period is null || !TablePeriods.Valid(value.Period) ||
            value.Offset is < 0 or > 1_000_000 || value.Limit is < 1 or > 201 ||
            !TableSorts.Valid(value.Sort, columns.Select(c => c.Id)) || !TableFilters.Valid(value.Filters, columns))
            return null;
        var role = value.Role;
        var query = TableFiltering.Apply(db.KsefInvoices.AsNoTracking().Where(x => x.Role == role),
            value.Filters?.Where(f => f.Column != skipFilter).ToArray(), SortKey);
        var (rows, undated, date) = InPeriod(query, value.Period);
        return (rows, (value.Sort ?? []).Length == 0 ? [undated, date] : [undated]);
    }

    public static LambdaExpression SortKey(string id) => id switch
    {
        "InvoiceNumber" => Key(x => x.InvoiceNumber),
        "InvoiceType" => Key(x => x.InvoiceType),
        "IssueDate" => Key(x => x.IssueDate),
        "AcquisitionAtUtc" => Key(x => x.AcquisitionAtUtc),
        "SellerNip" => Key(x => x.SellerNip),
        "SellerName" => Key(x => x.SellerName),
        "BuyerId" => Key(x => x.BuyerId),
        "BuyerName" => Key(x => x.BuyerName),
        "NetAmount" => Key(x => x.NetAmount),
        "VatAmount" => Key(x => x.VatAmount),
        "GrossAmount" => Key(x => x.GrossAmount),
        "Currency" => Key(x => x.Currency),
        "InDocuments" => Key(x => x.DocumentId != null),
        "KsefNumber" => Key(x => x.KsefNumber),
        "HashMatches" => Key(x => x.HashMatches),
        _ => throw new ArgumentException("Nieznana kolumna tabeli KSeF.")
    };
    public static readonly LambdaExpression UniqueKey = Key(x => x.Id);

    public static (IQueryable<KsefInvoice> Rows, LambdaExpression Undated, LambdaExpression Date) InPeriod(IQueryable<KsefInvoice> rows, TablePeriod period)
    {
        if (period.DateKind == TablePeriods.Received)
        {
            var from = KsefSync.Start(null, TablePeriods.First(period.From));
            var to = KsefSync.Start(null, TablePeriods.Next(period.To));
            return (rows.Where(x => x.AcquisitionAtUtc == null || x.AcquisitionAtUtc >= from && x.AcquisitionAtUtc < to),
                Key(x => x.AcquisitionAtUtc == null ? 0 : 1), Key(x => x.AcquisitionAtUtc));
        }
        var (first, next) = (TablePeriods.First(period.From), TablePeriods.Next(period.To));
        return (rows.Where(x => x.IssueDate == null || x.IssueDate >= first && x.IssueDate < next),
            Key(x => x.IssueDate == null ? 0 : 1), Key(x => x.IssueDate));
    }

    // ADR-092 §3.4: faktury w miesiącach — wszystkie i jeszcze niedodane do dokumentów. Miesiąc wpływu według czasu polskiego, jak lista.
    public static async Task<DocumentMonthCount[]?> Months(CompanyDbContext db, KsefInvoiceSearchRequest value, CancellationToken ct)
    {
        if (Search(db, new(value.Role, value.Period, Limit: 1), null) is not { } table) return null;
        var received = value.Period.DateKind == TablePeriods.Received;
        var rows = await table.Rows.Select(x => new { x.IssueDate, x.AcquisitionAtUtc, Missing = x.DocumentId == null }).ToListAsync(ct);
        return [.. rows.GroupBy(x => (received ? x.AcquisitionAtUtc is { } at ? PolishTime.Date(at) : null : x.IssueDate) is { } date ? TablePeriods.Of(date) : (int?)null)
            .OrderBy(x => x.Key).Select(x => new DocumentMonthCount(x.Key, x.Count(), x.Count(y => y.Missing)))];
    }

    private static LambdaExpression Key<TKey>(Expression<Func<KsefInvoice, TKey>> key) => key;
}
