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
}

// ADR-057 krok 5: tabela dokumentów — klucze kolumn TableCatalog.Documents i podział na miesiące.
public static class DocumentTableQuery
{
    // Kontrahent na liście: nabywca dla sprzedaży, sprzedawca dla zakupu; nazwa na dzień wystawienia (ADR-050).
    public static IQueryable<DocumentTableRow> Rows(CompanyDbContext db) =>
        from d in db.Documents.AsNoTracking()
        join k in db.DocumentKinds.AsNoTracking() on d.DocumentKindId equals k.Id
        let party = k.Direction == "Internal" ? null : (from p in db.DocumentParties
                                                        join r in db.DocumentPartyRoles on p.PartyRoleId equals r.Id
                                                        where p.DocumentId == d.Id && r.Code == (k.Direction == "Purchase" ? "Seller" : "Buyer")
                                                        orderby p.Id
                                                        select (int?)p.ContractorId).FirstOrDefault()
        select new DocumentTableRow
        {
            Document = d,
            Symbol = k.Symbol,
            Direction = k.Direction,
            CounterpartyId = party,
            CounterpartyName = party == null ? null : CompanyDbContext.ContractorNameOn(party.Value, d.IssueDate)
        };

    // Kryteria listy i autofiltru: wiersze oraz klucze porządku przed sortowaniem użytkownika.
    // skipFilter — kolumna, dla której liczymy listę wartości (bez jej własnego filtra). null — złe kryteria.
    public static (IQueryable<DocumentTableRow> Rows, LambdaExpression[] Leading)? Search(CompanyDbContext db,
        DocumentSearchRequest value, string? skipFilter)
    {
        var columns = TableCatalog.Documents.Columns;
        if (value.Offset is < 0 or > 1_000_000 || value.Limit is < 1 or > 201 || value.Text?.Length > 256 ||
            value.Direction is not null && !DocumentValidation.Directions.Contains(value.Direction) ||
            !TablePeriods.Valid(value.Period) || !TableSorts.Valid(value.Sort, columns.Select(c => c.Id)) || !TableFilters.Valid(value.Filters, columns))
            return null;
        var query = Rows(db);
        if (value.DocumentKindId is { } kind) query = query.Where(x => x.Document.DocumentKindId == kind);
        if (value.Direction is { } direction) query = query.Where(x => x.Direction == direction);
        if (value.IssueDateFrom is { } from) query = query.Where(x => x.Document.IssueDate >= from);
        if (value.IssueDateTo is { } to) query = query.Where(x => x.Document.IssueDate <= to);
        if (!string.IsNullOrWhiteSpace(value.Text))
        {
            var text = value.Text.Trim();
            query = query.Where(x => x.Document.Number!.Contains(text) || x.Document.InternalNumber!.Contains(text) ||
                x.Document.KsefNumber!.Contains(text) || x.Document.Description!.Contains(text));
        }
        query = TableFiltering.Apply(query, value.Filters?.Where(f => f.Column != skipFilter).ToArray(), SortKey);
        if (value.Period is not { } period) return (query, []);
        var (rows, undated, date) = InPeriod(query, period);
        // Bez sortowania użytkownika: po dacie podziału rosnąco (jak w rejestrze); bez daty — zawsze na górze.
        return (rows, (value.Sort ?? []).Length == 0 ? [undated, date] : [undated]);
    }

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
        _ => throw new ArgumentException("Nieznana kolumna tabeli dokumentów.")
    };
    public static readonly LambdaExpression UniqueKey = Key(x => x.Document.Id);

    // Data podziału: wystawienia, operacji (brak → wystawienia) albo wpływu.
    public static Expression<Func<DocumentTableRow, DateOnly?>> PeriodDate(string kind) => kind switch
    {
        TablePeriods.Issue => x => x.Document.IssueDate,
        TablePeriods.Operation => x => x.Document.SaleDate ?? x.Document.IssueDate,
        TablePeriods.Received => x => x.Document.ReceivedDate,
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

    private static LambdaExpression Key<TKey>(Expression<Func<KsefInvoice, TKey>> key) => key;
}
