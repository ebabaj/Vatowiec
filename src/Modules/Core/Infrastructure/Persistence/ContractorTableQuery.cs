using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Persistence;

public sealed class ContractorTableRow
{
    public Contractor Contractor { get; init; } = null!;
    public ContractorAddress? Address { get; init; }
    public string? ParentName { get; init; }
    public string? LegalForm { get; init; }
}

public static class ContractorTableQuery
{
    // AddressTypes.Id=1 is the immutable seeded registered-address type, not the first address/type.
    // Within that type: preferred, active, then lowest identity. No correspondence addresses or inheritance.
    public static IQueryable<ContractorTableRow> Rows(CompanyDbContext db) =>
        from c in db.Contractors.AsNoTracking()
        from a in db.ContractorAddresses.AsNoTracking().Where(a => a.ContractorId == c.Id && a.AddressTypeId == 1)
            .OrderByDescending(a => a.IsDefault).ThenByDescending(a => a.IsActive).ThenBy(a => a.Id).Take(1).DefaultIfEmpty()
        select new ContractorTableRow
        {
            Contractor = c,
            Address = a,
            ParentName = db.Contractors.Where(p => p.Id == c.ParentId).Select(p => p.Code + " — " + p.Name).FirstOrDefault(),
            LegalForm = db.LegalForms.Where(f => f.Id == c.LegalFormId).Select(f => f.Name).FirstOrDefault()
        };

    public static IQueryable<ContractorTableRow> Search(IQueryable<ContractorTableRow> rows, string[] columns, string? query, CompanyDbContext? db = null)
    {
        var search = query?.Trim();
        if (string.IsNullOrEmpty(search)) return rows;
        // Capture the value so EF extracts a SQL parameter. Expression.Constant(search)
        // would inline identifiers (including PESEL) into logged command text.
        Expression<Func<string>> searchValue = () => search;
        var parameter = Expression.Parameter(typeof(ContractorTableRow), "row");
        Expression body = Expression.Constant(false);
        foreach (var id in columns.Where(x => !OwnColumns.Is(x)))
        {
            Expression<Func<ContractorTableRow, string?>> field = id switch
            {
                "Code" => r => r.Contractor.Code,
                "Name" => r => r.Contractor.Name,
                "TaxId" => r => r.Contractor.TaxId,
                "CountryCode" => r => r.Contractor.CountryCode,
                "VatEuId" => r => r.Contractor.VatEuId,
                "Regon" => r => r.Contractor.Regon,
                "Krs" => r => r.Contractor.Krs,
                "Bdo" => r => r.Contractor.Bdo,
                "Pesel" => r => r.Contractor.Pesel,
                "KsefIdWew" => r => r.Contractor.KsefIdWew,
                "ParentName" => r => r.ParentName,
                "IsActive" => r => r.Contractor.IsActive ? "Aktywny" : "Nieaktywny",
                "IsRelatedParty" => r => r.Contractor.IsRelatedParty ? "Tak" : "Nie",
                "VatByReceipt" => r => r.Contractor.VatByReceipt ? "Tak" : "Nie",
                "LegalForm" => r => r.LegalForm,
                "AddressName" => r => r.Address == null ? null : r.Address.Name,
                "AddressCity" => r => r.Address == null ? null : r.Address.City,
                "AddressStreet" => r => r.Address == null ? null : r.Address.Street,
                "AddressBuildingNo" => r => r.Address == null ? null : r.Address.BuildingNo,
                "AddressApartmentNo" => r => r.Address == null ? null : r.Address.ApartmentNo,
                "AddressPostalCode" => r => r.Address == null ? null : r.Address.PostalCode,
                "AddressRegion" => r => r.Address == null ? null : r.Address.Region,
                "AddressCountryCode" => r => r.Address == null ? null : r.Address.CountryCode,
                "AddressIsActive" => r => r.Address == null ? null : r.Address.IsActive ? "Aktywny" : "Nieaktywny",
                "AddressIsDefault" => r => r.Address == null ? null : r.Address.IsDefault ? "Tak" : "Nie",
                "CreatedAtUtc" => r => (EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Day < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Day.ToString() + "." +
                    (EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Month < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Month.ToString() + "." +
                    EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Year.ToString() + " " +
                    (EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Hour < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Hour.ToString() + ":" +
                    (EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Minute < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.CreatedAtUtc, PolishTime.WindowsId).Minute.ToString(),
                "UpdatedAtUtc" => r => (EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Day < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Day.ToString() + "." +
                    (EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Month < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Month.ToString() + "." +
                    EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Year.ToString() + " " +
                    (EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Hour < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Hour.ToString() + ":" +
                    (EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Minute < 10 ? "0" : "") + EF.Functions.AtTimeZone(r.Contractor.UpdatedAtUtc, PolishTime.WindowsId).Minute.ToString(),
                _ => throw new ArgumentException("Nieznana kolumna wyszukiwania.")
            };
            var expression = new ReplaceParameter(field.Parameters[0], parameter).Visit(field.Body)!;
            var contains = Expression.Call(expression, nameof(string.Contains), Type.EmptyTypes, searchValue.Body);
            body = Expression.OrElse(body, Expression.AndAlso(Expression.NotEqual(expression, Expression.Constant(null, typeof(string))), contains));
        }
        // ADR-089: wyszukiwanie obejmuje tekstowe pola własne (kwoty i daty nie mają tekstu).
        if (db is not null && columns.Where(OwnColumns.Is).Select(OwnColumns.Name).ToArray() is { Length: > 0 } own)
        {
            var matching = OwnFieldRecords.Matching(db, OwnFieldPlaces.Contractor, own, search);
            Expression<Func<ContractorTableRow, bool>> contains = r => matching.Contains(r.Contractor.Id);
            body = Expression.OrElse(body, new ReplaceParameter(contains.Parameters[0], parameter).Visit(contains.Body)!);
        }
        return rows.Where(Expression.Lambda<Func<ContractorTableRow, bool>>(body, parameter));
    }
    // ADR-057 krok 2: klucze sortowania kolumn katalogu (typy zgodne z danymi, nie z tekstem wyświetlanym).
    public static LambdaExpression SortKey(string id) => id switch
    {
        "Code" => Key(r => r.Contractor.Code),
        "Name" => Key(r => r.Contractor.Name),
        "TaxId" => Key(r => r.Contractor.TaxId),
        "CountryCode" => Key(r => r.Contractor.CountryCode),
        "VatEuId" => Key(r => r.Contractor.VatEuId),
        "Regon" => Key(r => r.Contractor.Regon),
        "Krs" => Key(r => r.Contractor.Krs),
        "Bdo" => Key(r => r.Contractor.Bdo),
        "Pesel" => Key(r => r.Contractor.Pesel),
        "KsefIdWew" => Key(r => r.Contractor.KsefIdWew),
        "ParentName" => Key(r => r.ParentName),
        "IsActive" => Key(r => r.Contractor.IsActive),
        "IsRelatedParty" => Key(r => r.Contractor.IsRelatedParty),
        "VatByReceipt" => Key(r => r.Contractor.VatByReceipt),
        "LegalForm" => Key(r => r.LegalForm),
        "AddressName" => Key(r => r.Address == null ? null : r.Address.Name),
        "AddressCity" => Key(r => r.Address == null ? null : r.Address.City),
        "AddressStreet" => Key(r => r.Address == null ? null : r.Address.Street),
        "AddressBuildingNo" => Key(r => r.Address == null ? null : r.Address.BuildingNo),
        "AddressApartmentNo" => Key(r => r.Address == null ? null : r.Address.ApartmentNo),
        "AddressPostalCode" => Key(r => r.Address == null ? null : r.Address.PostalCode),
        "AddressRegion" => Key(r => r.Address == null ? null : r.Address.Region),
        "AddressCountryCode" => Key(r => r.Address == null ? null : r.Address.CountryCode),
        "AddressIsActive" => Key(r => r.Address == null ? (bool?)null : r.Address.IsActive),
        "AddressIsDefault" => Key(r => r.Address == null ? (bool?)null : r.Address.IsDefault),
        "CreatedAtUtc" => Key(r => r.Contractor.CreatedAtUtc),
        "UpdatedAtUtc" => Key(r => r.Contractor.UpdatedAtUtc),
        _ => throw new ArgumentException("Nieznana kolumna sortowania.")
    };
    // ADR-089: klucze kolumn razem z polami własnymi — ich typ zna kolumna, a wartość jest w osobnej tabeli.
    public static Func<string, LambdaExpression> Keys(CompanyDbContext db, TableColumn[] columns) =>
        OwnFieldRecords.Keys<ContractorTableRow>(db, OwnFieldPlaces.Contractor, r => r.Contractor.Id, columns, SortKey);
    public static readonly LambdaExpression UniqueKey = Key(r => r.Contractor.Id);
    private static LambdaExpression Key<TKey>(Expression<Func<ContractorTableRow, TKey>> key) => key;

    private sealed class ReplaceParameter(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    { protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node); }
}
