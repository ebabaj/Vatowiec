using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Contractors;

// ADR-062: blokada zmiany numerów tożsamości kontrahenta, który występuje na dokumentach
// (strona albo autor). Reguły pól i komunikat — ContractorIdentity w SharedContracts.
public static class ContractorIdentityLock
{
    public static async Task<bool> HasDocuments(CompanyDbContext db, int contractorId, CancellationToken ct) =>
        await db.Documents.AnyAsync(x => x.AuthorContractorId == contractorId, ct) ||
        await db.DocumentParties.AnyAsync(x => x.ContractorId == contractorId, ct);

    // Zmienione pola tożsamości (nazwy jak w ContractorFields), porównanie w postaci kanonicznej.
    public static string[] Changed(Contractor current, string? taxId, string? vatEuId, string? ksefIdWew)
    {
        var changed = new List<string>();
        if (TableFilters.Canonical(current.TaxId) != TableFilters.Canonical(taxId)) changed.Add("TaxId");
        if (ContractorIdentity.IsIdentityField("VatEuId", current.CountryCode) &&
            TableFilters.Canonical(current.VatEuId) != TableFilters.Canonical(vatEuId)) changed.Add("VatEuId");
        if (TableFilters.Canonical(current.KsefIdWew) != TableFilters.Canonical(ksefIdWew)) changed.Add("KsefIdWew");
        return [.. changed];
    }
}
