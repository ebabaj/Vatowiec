using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-089 §12: jedyne powiązanie miejsca pól własnych z kolumną rekordu w core.OwnFieldValues. Z niego korzystają zapis, odczyt, sortowanie,
// autofiltr i wyszukiwanie we wszystkich tabelach — nowe miejsce dopisuje się tylko tutaj (i w ograniczeniach bazy).
public static class OwnFieldRecords
{
    public static readonly IReadOnlyDictionary<string, string> Columns = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [OwnFieldPlaces.Kpir] = nameof(OwnFieldValue.KpirEntryId),
        [OwnFieldPlaces.Revenue] = nameof(OwnFieldValue.RevenueEntryId),
        [OwnFieldPlaces.Asset] = nameof(OwnFieldValue.AssetId),
        [OwnFieldPlaces.Contractor] = nameof(OwnFieldValue.ContractorId),
        [OwnFieldPlaces.Address] = nameof(OwnFieldValue.AddressId),
        [OwnFieldPlaces.Contact] = nameof(OwnFieldValue.ContactId),
        [OwnFieldPlaces.BankAccount] = nameof(OwnFieldValue.BankAccountId),
        [OwnFieldPlaces.Product] = nameof(OwnFieldValue.ProductId),
        [OwnFieldPlaces.ProductGroup] = nameof(OwnFieldValue.ProductGroupId),
        [OwnFieldPlaces.Document] = nameof(OwnFieldValue.DocumentId),
        [OwnFieldPlaces.DocumentLine] = nameof(OwnFieldValue.DocumentLineId),
        [OwnFieldPlaces.VatEntry] = nameof(OwnFieldValue.VatEntryId),
        [OwnFieldPlaces.Inventory] = nameof(OwnFieldValue.InventoryId)
    };

    public static string Column(string place) => Columns.TryGetValue(place, out var column) ? column
        : throw new VatEntryException(400, "validation_failed", "Nie ma takiego miejsca pól własnych.");

    // Wartości miejsca: wszystkich rekordów (ids = null) albo podanych.
    public static IQueryable<OwnFieldValue> Of(CompanyDbContext db, string place, IReadOnlyCollection<int>? ids = null)
    {
        var column = Column(place);
        return ids is null ? db.OwnFieldValues.Where(v => EF.Property<int?>(v, column) != null)
            : ids.Count == 1 ? One(db, column, ids.First())
            : db.OwnFieldValues.Where(v => ids.Contains(EF.Property<int?>(v, column)!.Value));
    }

    // Pozycje karty jednego kontrahenta.
    public static async Task<int[]> OfContractor(CompanyDbContext db, string place, int contractorId, CancellationToken ct) => place switch
    {
        OwnFieldPlaces.Address => await db.ContractorAddresses.Where(x => x.ContractorId == contractorId).Select(x => x.Id).ToArrayAsync(ct),
        OwnFieldPlaces.Contact => await db.ContractorContacts.Where(x => x.ContractorId == contractorId).Select(x => x.Id).ToArrayAsync(ct),
        OwnFieldPlaces.BankAccount => await db.ContractorBankAccounts.Where(x => x.ContractorId == contractorId).Select(x => x.Id).ToArrayAsync(ct),
        _ => throw new VatEntryException(400, "validation_failed", "To miejsce pól własnych nie jest pozycją karty kontrahenta.")
    };

    private static IQueryable<OwnFieldValue> One(CompanyDbContext db, string column, int id) => db.OwnFieldValues.Where(v => EF.Property<int?>(v, column) == id);

    // Klucze kolumn tabeli razem z polami własnymi miejsca (columns — kolumny z OwnColumns.With).
    public static Func<string, LambdaExpression> Keys<TRow>(CompanyDbContext db, string place, Expression<Func<TRow, int>> id, IEnumerable<TableColumn> columns, Func<string, LambdaExpression> key) =>
        column => OwnColumns.Is(column) ? Key(db, place, id, columns.First(x => x.Id == column)) : key(column);

    // Klucz sortowania i autofiltru kolumny „Own:<nazwa>” w tabeli, której wiersz wskazuje rekord wyrażeniem id. Typ wartości podaje kolumna.
    public static LambdaExpression Key<TRow>(CompanyDbContext db, string place, Expression<Func<TRow, int>> id, TableColumn column)
    {
        string record = Column(place), name = OwnColumns.Name(column.Id);
        return column.DataType switch
        {
            "Decimal" => On(id, x => db.OwnFieldValues.Where(v => EF.Property<int?>(v, record) == x && v.Name == name).Select(v => v.Amount).FirstOrDefault()),
            "Date" => On(id, x => db.OwnFieldValues.Where(v => EF.Property<int?>(v, record) == x && v.Name == name).Select(v => v.Date).FirstOrDefault()),
            _ => On(id, x => db.OwnFieldValues.Where(v => EF.Property<int?>(v, record) == x && v.Name == name).Select(v => v.Text).FirstOrDefault())
        };
    }

    // Wyszukiwanie w tekstowych polach własnych (tylko podanych — aktywnych, kwoty i daty nie mają tekstu): identyfikatory pasujących rekordów.
    public static string[] TextNames(IEnumerable<OwnField>? fields, string place) =>
        [.. (fields ?? []).Where(x => x.Place == place && (x.Kind is OwnFieldKinds.Text or OwnFieldKinds.Choice)).Select(x => x.Name)];

    public static IQueryable<int> Matching(CompanyDbContext db, string place, string[] names, string search)
    {
        var record = Column(place);
        return db.OwnFieldValues.Where(v => EF.Property<int?>(v, record) != null && names.Contains(v.Name) && v.Text != null && v.Text.Contains(search))
            .Select(v => EF.Property<int?>(v, record)!.Value);
    }

    private static Expression<Func<TRow, TValue>> On<TRow, TValue>(Expression<Func<TRow, int>> id, Expression<Func<int, TValue>> value) =>
        Expression.Lambda<Func<TRow, TValue>>(new Replace(value.Parameters[0], id.Body).Visit(value.Body), id.Parameters);

    private sealed class Replace(ParameterExpression from, Expression to) : ExpressionVisitor
    { protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node); }
}
