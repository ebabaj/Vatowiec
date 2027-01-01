using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Domain;
using Vatowiec.Core.Infrastructure.Persistence;
using Vatowiec.SharedContracts;

namespace Vatowiec.Core.Infrastructure.Documents;

// ADR-112: numery kontrahentów zachowane na dokumentach po naprawie karty. Każdy odczyt numeru strony zapisanego dokumentu idzie tędy —
// bez tego dokument sprzed naprawy pokazałby numer, którego na nim nie było.
internal sealed class KeptPartyNumbers
{
    private readonly Dictionary<(int Document, int Contractor), DocumentPartyNumber> _rows = [];

    public static async Task<KeptPartyNumbers> Read(CompanyDbContext db, IEnumerable<int> documents, CancellationToken ct)
    {
        var result = new KeptPartyNumbers();
        foreach (var part in documents.Distinct().Chunk(1000))
            foreach (var x in await db.DocumentPartyNumbers.AsNoTracking().Where(x => part.Contains(x.DocumentId)).ToListAsync(ct)) result._rows[(x.DocumentId, x.ContractorId)] = x;
        return result;
    }

    public DocumentPartyNumber? Of(int document, int contractor) => _rows.GetValueOrDefault((document, contractor));

    public DocumentPartyView Apply(int document, DocumentPartyView view) => Of(document, view.ContractorId) is { } x ? view with { TaxId = x.TaxId, VatEuId = x.VatEuId } : view;
}
