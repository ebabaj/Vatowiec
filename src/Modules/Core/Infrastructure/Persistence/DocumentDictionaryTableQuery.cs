using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

// ADR-057 krok 6: słownik dokumentów (także kartoteka towarów) na wspólnej tabeli. Klucze kolumn
// wynikają z definicji słownika (DocumentDictionaries): zwykła kolumna — właściwość encji, „choice” —
// polska etykieta kodu (CASE w SQL), „ref” — symbol i nazwa wskazanego wpisu (podzapytanie), tak jak
// pokazuje je tabela. Nieznana kolumna nie dochodzi do SQL; wartości filtrów są parametrami.
public static class DocumentDictionaryTableQuery
{
    public static readonly IReadOnlyDictionary<string, Type> Types = new Dictionary<string, Type>(StringComparer.Ordinal)
    {
        ["DocumentKinds"] = typeof(DocumentKind),
        ["NumberingSeries"] = typeof(NumberingSeries),
        ["DocumentPartyRoles"] = typeof(DocumentPartyRole),
        ["DocumentRelationKinds"] = typeof(DocumentRelationKind),
        ["DocumentDescriptionKinds"] = typeof(DocumentDescriptionKind),
        ["ExchangeRateKinds"] = typeof(ExchangeRateKind),
        ["VatRates"] = typeof(VatRate),
        ["VatCategories"] = typeof(VatCategory),
        ["VatFaMappings"] = typeof(VatFaMapping),
        ["VatRegisters"] = typeof(VatRegister),
        ["GtuCodes"] = typeof(GtuCode),
        ["ProcedureCodes"] = typeof(ProcedureCode),
        ["AccountingCategories"] = typeof(AccountingCategory),
        ["ProductGroups"] = typeof(ProductGroup),
        ["Products"] = typeof(Product),
    };

    // Wiersze z kryteriami (tekst, filtry poza skipFilter) i mapa kluczy kolumn. null — złe kryteria.
    public static (IQueryable<T> Rows, Func<string, LambdaExpression> Key)? Search<T>(CompanyDbContext db, DocumentDictionaryDefinition definition,
        DocumentDictionarySearchRequest value, string? skipFilter, OwnField[]? own = null) where T : class
    {
        var table = OwnColumns.With(TableCatalog.Find(TableCatalog.DictionaryId(definition.Name))!, own);
        var place = OwnColumns.PlaceOf(table.Id);
        if (value.Offset is < 0 or > 1_000_000 || value.Limit is < 1 or > 201 || value.Text?.Length > 256 ||
            !TableSorts.Valid(value.Sort, table.Columns.Select(c => c.Id)) || !TableFilters.Valid(value.Filters, table.Columns))
            return null;
        var keys = definition.Columns.ToDictionary(c => c.Name, c => Key<T>(db, c), StringComparer.Ordinal);
        LambdaExpression Known(string column) => keys.TryGetValue(column, out var key) ? key : throw new ArgumentException("Nieznana kolumna słownika.");
        Expression<Func<T, int>> id = x => EF.Property<int>(x, "Id");
        Func<string, LambdaExpression> Map = place is null ? Known : OwnFieldRecords.Keys(db, place, id, table.Columns, Known);
        IQueryable<T> query = db.Set<T>().AsNoTracking();
        if (value.OnlyActive && typeof(T).GetProperty("IsActive") is not null) query = query.Where(x => EF.Property<bool>(x, "IsActive"));
        if (!string.IsNullOrWhiteSpace(value.Text))
        {
            var text = value.Text.Trim();
            var hasName = typeof(T).GetProperty("Name") is not null;
            var code = typeof(T).GetProperty("Code") is not null ? "Code" : typeof(T).GetProperty("Symbol") is not null ? "Symbol" : null;
            // ADR-089 §12: w kartotece towarów i grup także tekstowe pola własne.
            if (place is not null && hasName && code is not null)
            {
                var matching = OwnFieldRecords.Matching(db, place, OwnFieldRecords.TextNames(own, place), text);
                query = query.Where(x => EF.Property<string>(x, "Name").Contains(text) || EF.Property<string>(x, code).Contains(text) || matching.Contains(EF.Property<int>(x, "Id")));
            }
            else if (hasName && code is not null) query = query.Where(x => EF.Property<string>(x, "Name").Contains(text) || EF.Property<string>(x, code).Contains(text));
            else if (hasName) query = query.Where(x => EF.Property<string>(x, "Name").Contains(text));
        }
        return (TableFiltering.Apply(query, value.Filters?.Where(f => f.Column != skipFilter).ToArray(), Map), Map);
    }

    public static LambdaExpression UniqueKey<T>() where T : class
    {
        Expression<Func<T, int>> id = x => EF.Property<int>(x, "Id");
        return id;
    }

    private static LambdaExpression Key<T>(CompanyDbContext db, DocumentDictionaryColumn column) where T : class
    {
        if (column.Type == "ref" && column.Reference is { } reference && Types.TryGetValue(reference, out var target) &&
            DocumentDictionaries.Find(reference) is { } referenced)
            return (LambdaExpression)typeof(DocumentDictionaryTableQuery).GetMethod(nameof(Reference), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
                .MakeGenericMethod(typeof(T), target).Invoke(null, [db, column.Name, DocumentDictionaries.CodeColumn(referenced) ?? "Name"])!;
        var x = Expression.Parameter(typeof(T), "x");
        Expression body = Expression.Property(x, column.Name);
        var type = Nullable.GetUnderlyingType(body.Type) ?? body.Type;
        // Liczby całkowite węższe niż int (np. numer roli FA(3)) — jako int? dla zakresów autofiltru.
        if (type == typeof(byte) || type == typeof(short)) body = Expression.Convert(body, typeof(int?));
        // Etykiety wyboru porównujemy i sortujemy kolacją bazy (kody w bazie mają kolację binarną).
        if (column.Type == "choice" && body.Type == typeof(string)) body = Collate(body);
        if (column.Type == "choice" && body.Type == typeof(string))
            foreach (var choice in (column.Choices ?? []).Reverse())
                body = Expression.Condition(Expression.Equal(Expression.Property(x, column.Name), Expression.Constant(choice)),
                    Expression.Constant(DocumentDictionaries.ChoiceLabel(choice), typeof(string)), body);
        return Expression.Lambda(body, x);
    }

    private const string DatabaseDefault = "DATABASE_DEFAULT";

    private static Expression Collate(Expression text) => Expression.Call(typeof(RelationalDbFunctionsExtensions).GetMethod(nameof(RelationalDbFunctionsExtensions.Collate))!
        .MakeGenericMethod(typeof(string)), Expression.Constant(EF.Functions), text, Expression.Constant(DatabaseDefault));

    // „ref”: symbol/kod i nazwa wskazanego wpisu jak DocumentDictionaries.ReferenceLabel.
    private static Expression<Func<T, string?>> Reference<T, TTarget>(CompanyDbContext db, string property, string code)
        where T : class where TTarget : class
    {
        // Kody mają kolację binarną (BIN2) — w etykiecie sprowadzamy je do kolacji bazy, jak nazwy.
        var set = db.Set<TTarget>();
        return x => set.Where(r => EF.Property<int>(r, "Id") == EF.Property<int?>(x, property))
            .Select(r => EF.Property<string?>(r, "Name") == null || EF.Property<string?>(r, "Name") == ""
                ? EF.Functions.Collate(EF.Property<string?>(r, code), DatabaseDefault)
                : EF.Property<string?>(r, code) == null || EF.Property<string?>(r, code) == ""
                    ? EF.Property<string?>(r, "Name")
                    : EF.Functions.Collate(EF.Property<string?>(r, code), DatabaseDefault) + " · " + EF.Property<string?>(r, "Name"))
            .FirstOrDefault();
    }
}
