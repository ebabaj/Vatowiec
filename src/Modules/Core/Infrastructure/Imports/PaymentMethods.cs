using Microsoft.EntityFrameworkCore;
using Vatowiec.Core.Application;
using Vatowiec.Core.Infrastructure.Persistence;

namespace Vatowiec.Core.Infrastructure.Imports;

// Słownik „Sposoby płatności” firmy dla wszystkich importów dokumentów.
internal static class PaymentMethods
{
    public static async Task<PaymentMethodBook> Load(CompanyDbContext db, CancellationToken ct) =>
        new(await db.PaymentMethods.AsNoTracking().OrderBy(x => x.Id).Select(x => new PaymentMethodEntry(x.Code, x.Name, x.FaPaymentForm, x.IsActive)).ToListAsync(ct));
}
